using System.Diagnostics.Eventing.Reader;
using System.Xml.Linq;

// Shared by the UI thread of all windows using the same profile.
sealed class DecoyMonitor : IDisposable
{
    public sealed class Journal
    {
        public string Digest {get;set;}="";
        public string Pending {get;set;}="";
        public DateTime Issued {get;set;}
        public List<string> Incidents {get;set;}=new();
    }
    readonly string file,history;
    readonly Action<string> contain;
    readonly SynchronizationContext ui;
    readonly bool test;
    Journal journal;
    FileSystemWatcher changes;
    EventLogWatcher reads;
    public bool Listening=>reads!=null;
    public bool Tripped {get;private set;}
    public string[] Recent=>journal?.Incidents?.TakeLast(10).Reverse().ToArray()??[];
    public DecoyMonitor(string path,bool testing,Action<string> alert)
    {
        file=path;history=Path.Combine(Path.GetDirectoryName(path),"incidents.px");
        contain=alert;test=testing;ui=SynchronizationContext.Current;
    }
    static string Token()=> "invalid-"+Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
    static byte[] Generate()=>JsonSerializer.SerializeToUtf8Bytes(Enumerable.Range(0,4).Select(_=>new{
        user=Token()+"@example.invalid",password=Token(),apiKey=Token(),token=Token(),cookie=Token(),wallet=Token()
    }));
    static string Digest(byte[] data)=>Convert.ToHexString(SHA256.HashData(data));
    byte[] ReadDecoy()
    {
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(input.Length is <1 or >8192)throw new InvalidDataException();
        byte[] data=new byte[input.Length];input.ReadExactly(data);
        return data;
    }
    string historyHash;
    string HistoryHash()
    {
        using var stream=new FileStream(history,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length is <1 or >65536)throw new InvalidDataException();
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    void Save()
    {
        Storage.Write(history,journal);
        historyHash=HistoryHash();
    }
    void Record(string reason)
    {
        journal.Incidents.Add($"{DateTime.UtcNow:u}  {reason}");
        if(journal.Incidents.Count>100)journal.Incidents.RemoveRange(0,journal.Incidents.Count-100);
        Save();
    }
    void Issue()
    {
        var data=Generate();
        // Accept either side of an interrupted atomic replacement on restart.
        journal.Pending=Digest(data);Save();
        Storage.Atomic(file,data);
        journal.Digest=journal.Pending;journal.Pending="";
        journal.Issued=DateTime.UtcNow;Save();
    }
    public void Start(string legacy)
    {
        if(changes!=null)return;
        try{
            journal=null;
            historyHash=File.Exists(history)?HistoryHash():null;
            var saved=Storage.Read<Journal>(history);
            if(saved.Incidents==null||saved.Incidents.Count>100)throw new InvalidDataException();
            journal=saved;
            if(!File.Exists(file)){
                if(saved.Digest!="")Record("Missing decoy regenerated on startup");
                Issue();
            }else{
                byte[] data=ReadDecoy();
                string hash=Digest(data);
                if(hash==saved.Pending){
                    saved.Digest=hash;saved.Pending="";saved.Issued=DateTime.UtcNow;Save();
                }else if(saved.Digest==""&&Encoding.UTF8.GetString(data)==legacy)Issue();
                else if(saved.Digest!=hash)throw new InvalidDataException();
                else if(saved.Pending!=""){saved.Pending="";Save();}
            }
            Arm();
            Tripped=false;
            if(!test)Subscribe();
        }catch{Dispose();throw;}
    }
    void Arm()
    {
        var w=changes=new FileSystemWatcher(Path.GetDirectoryName(file),Path.GetFileName(file)){
            NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size
        };
        void Signal(string reason)=>ui.Post(_=>{if(w==changes)Alert(reason);},null);
        w.Changed+=(_,_)=>Signal("Decoy modified");
        w.Deleted+=(_,_)=>Signal("Decoy deleted");
        w.Created+=(_,_)=>Signal("Decoy replaced");
        w.Renamed+=(_,_)=>Signal("Decoy renamed");
        w.Error+=(_,_)=>Signal("Decoy file monitor failed");
        w.EnableRaisingEvents=true;
        if(Digest(ReadDecoy())!=journal.Digest)throw new InvalidDataException();
    }
    public void Rotate(DateTime now)
    {
        if(changes==null)return;
        try{
            if(historyHash!=HistoryHash())throw new InvalidDataException();
        }catch{
            journal=null; // Keep the suspect journal untouched for review.
            Alert("Incident history missing or modified");return;
        }
        if(now-journal.Issued<TimeSpan.FromHours(24))return;
        try{
            if(Digest(ReadDecoy())!=journal.Digest)throw new InvalidDataException();
            changes.Dispose();changes=null;
            Issue();Arm();
        }catch{Alert("Decoy rotation or integrity check failed");}
    }
    public void Alert(string reason)
    {
        if(Tripped)return;
        Tripped=true;
        try{Dispose();}finally{contain(reason);}
        if(journal==null)return;
        try{
            if(historyHash==null||historyHash==HistoryHash())Record(reason);
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(CryptographicException){}
    }
    internal static bool ExternalRead(string xml,string path)
    {
        var fields=XDocument.Parse(xml).Descendants().Where(x=>x.Name.LocalName=="Data"&&x.Attribute("Name")!=null)
            .ToDictionary(x=>x.Attribute("Name").Value,x=>x.Value);
        static bool Number(string value,out long n)=>value?.StartsWith("0x",StringComparison.OrdinalIgnoreCase)==true?
            long.TryParse(value.AsSpan(2),NumberStyles.HexNumber,CultureInfo.InvariantCulture,out n):long.TryParse(value,out n);
        return string.Equals(fields.GetValueOrDefault("ObjectName"),path,StringComparison.OrdinalIgnoreCase)
            &&Number(fields.GetValueOrDefault("AccessMask"),out var mask)&&(mask&1)!=0
            &&Number(fields.GetValueOrDefault("ProcessId"),out var pid)&&pid>0&&pid!=Environment.ProcessId;
    }
    void Subscribe()
    {
        // No elevation or audit policy changes. Subscribe only to this file's events.
        if(file.Contains('\''))return;
        try{
            var query=new EventLogQuery("Security",PathType.LogName,
                $"*[System[EventID=4663] and EventData[Data[@Name='ObjectName']='{file}']]");
            var listener=reads=new EventLogWatcher(query);
            listener.EventRecordWritten+=(_,e)=>{
                using var record=e.EventRecord;
                try{
                    if(record==null||e.EventException!=null)throw new InvalidDataException();
                    if(ExternalRead(record.ToXml(),file))ui.Post(_=>{if(listener==reads)Alert("Windows reported an external decoy read");},null);
                }catch{ui.Post(_=>{if(listener==reads)StopReads();},null);}
            };
            listener.Enabled=true;
        }catch{StopReads();}
    }
    void StopReads(){var old=reads;reads=null;old?.Dispose();}
    public void Dispose()
    {
        var old=changes;changes=null;
        try{old?.Dispose();}finally{StopReads();}
    }
}

