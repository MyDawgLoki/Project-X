using static Native;
record Portable(List<Mark> Marks,List<string> Folders,List<Tile> Tiles,Dictionary<string,JsonObject> Themes,JsonObject Settings,long Revision=0);
static class ProfileCrypto
{
    static ReadOnlySpan<byte> Magic=>"PXPROFILE1"u8;
    public static byte[] Encrypt(Portable data,byte[] key,byte[] salt){
        byte[] plain=JsonSerializer.SerializeToUtf8Bytes(data,Storage.Json);
        try{
            if(plain.Length>32*1024*1024)throw new InvalidDataException("Profile exceeds 32 MB.");
            var output=new byte[54+plain.Length];
            Magic.CopyTo(output);salt.CopyTo(output,10);
            RandomNumberGenerator.Fill(output.AsSpan(26,12));
            using var aes=new AesGcm(key,16);
            aes.Encrypt(output.AsSpan(26,12),plain,output.AsSpan(54),output.AsSpan(38,16),output.AsSpan(0,26));
            return output;
        }finally{CryptographicOperations.ZeroMemory(plain);}
    }
    public static byte[] Salt(byte[] input){
        if(input.Length<54||!input.AsSpan(0,10).SequenceEqual(Magic))throw new InvalidDataException("Choose a Project-X profile backup.");
        return input[10..26];
    }
    public static Portable Decrypt(byte[] input,byte[] key){
        _=Salt(input);
        byte[] plain=new byte[input.Length-54];
        try{
            using var aes=new AesGcm(key,16);
            aes.Decrypt(input.AsSpan(26,12),input.AsSpan(54),input.AsSpan(38,16),plain,input.AsSpan(0,26));
            return JsonSerializer.Deserialize<Portable>(plain,Storage.Json)??throw new InvalidDataException("Empty backup.");
        }finally{CryptographicOperations.ZeroMemory(plain);}
    }
}
sealed partial class Browser
{
    string syncFile;
    byte[] syncKey,syncSalt,syncLast,localLast;
    Task syncTask=Task.CompletedTask;
    long syncRevision;
    bool pendingSync;
    static string SyncId(string path)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
    static void CheckHead(string previous,byte[] salt,long revision,byte[] digest){
        if(revision<0||revision==long.MaxValue)throw new InvalidDataException("Invalid sync revision.");
        if(previous==null)return;
        var fields=previous.Split('|');
        if(fields.Length!=3||fields[0]!=Convert.ToHexString(salt)||!long.TryParse(fields[1],out var last)||
           revision<last||revision==last&&fields[2]!=Convert.ToHexString(digest))
            throw new InvalidDataException("Older or conflicting sync file. Choose a new folder or explicitly restore a backup.");
    }
    void SaveHead(){
        profile.SyncHeads[SyncId(syncFile)]=$"{Convert.ToHexString(syncSalt)}|{syncRevision}|{Convert.ToHexString(syncLast)}";
        Save();
    }
    static JsonObject PortableSettings(JsonObject options){
        var safe=ThemeValues(options);
        foreach(var key in "search customEngines home format quality zoom sleep keepDays shortcuts history restore apps".Split(' '))
            if(options[key]!=null)safe[key]=options[key].DeepClone();
        return safe;
    }
    Portable Snapshot()=>new(profile.Marks,profile.Folders,profile.Tiles,profile.Themes,PortableSettings(profile.Options));
    static byte[] Fingerprint(Portable snapshot)=>SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot,Storage.Json));
    CancellationTokenSource syncWrites=new();
    void StopSync(){
        syncWrites.Cancel();syncWrites.Dispose();syncWrites=new();
        if(syncKey!=null)CryptographicOperations.ZeroMemory(syncKey);
        syncKey=null;syncFile=null;pendingSync=false;syncRevision=0;
    }
    void ApplyPortable(Portable data){
        if(data.Marks==null||data.Tiles==null||data.Folders==null||data.Settings==null||data.Themes==null||
           data.Marks.Any(x=>x==null||!Valid(x.Url)||x.Title==null||string.IsNullOrWhiteSpace(x.Folder))||
           data.Tiles.Any(t=>t==null||!Valid(t.Url)||string.IsNullOrWhiteSpace(t.Name)||t.Image==null||
              t.Image!=""&&!t.Image.StartsWith("data:image/png;base64,"))||
           data.Folders.Any(string.IsNullOrWhiteSpace)||data.Themes.Keys.Any(k=>k is "__proto__" or "constructor" or "prototype"))
           throw new InvalidDataException("Invalid profile contents.");
        var options=profile.Options.DeepClone().AsObject();
        foreach(var pair in PortableSettings(data.Settings))options[pair.Key]=pair.Value?.DeepClone();
        if(options["apps"] is not (null or JsonArray)||options["customEngines"] is not (null or JsonArray)||data.Themes.Values.Any(x=>x==null))
            throw new InvalidDataException("Invalid profile settings.");
        var themes=data.Themes.ToDictionary(x=>x.Key,x=>ThemeValues(x.Value));
        _=SearchUrl(options,"test");_=Shortcuts(options["shortcuts"]?.ToString()??"");
        if(options["apps"] is JsonArray apps&&apps.Any(a=>a is not JsonArray x||x.Count!=2||string.IsNullOrWhiteSpace(x[0]?.GetValue<string>())||!Valid(x[1]?.GetValue<string>())))
            throw new InvalidDataException("Invalid sidebar app.");
        profile.Marks=data.Marks;profile.Folders=data.Folders;profile.Tiles=data.Tiles;
        if(profile.Folders.Count==0)profile.Folders.Add("Favorites");
        profile.Folder=profile.Folders[0];
        profile.Themes=themes;
        profile.Options=options;marksRevision++;Save();ConfigureFilters();
        foreach(var w in Application.OpenForms.OfType<Browser>().Where(w=>w.profile==profile).ToArray()){
            w.ApplyAppearance();w.SendTiles();w.State();
            w.Send(new{kind="init",engines=Engines.Keys,options=profile.Options,themes=profile.Themes});
            _=w.RefreshAdScripts();
        }
    }
    static byte[] ReadPortable(string file){
        if(new FileInfo(file).Length>34*1024*1024)throw new InvalidDataException("Backup too large.");
        return File.ReadAllBytes(file);
    }
    async Task ProfileCommand(string op){
        if(op=="review"){
            var reviewKey=syncKey;
            await syncTask;
            if(reviewKey!=null&&syncKey==reviewKey&&!closingWindow)await SyncTick(true);
            return;
        }
        if(op=="stop"){if(await FinishSync())Log("Folder sync stopped");return;}
        // An import in one window while another window syncs would be published as a local edit (project_x_core decides).
        switch(SyncGuard(op,syncKey!=null,Windows().Any(w=>w!=this&&w.syncKey!=null&&(op=="sync"||w.profile==profile)))){
            case SyncGuardSelf:throw new InvalidDataException("Stop the active sync first.");
            case SyncGuardOther:throw new InvalidDataException("Stop sync in your other window first.");
        }
        string file;
        if(op=="sync"){
            using var folder=new FolderBrowserDialog{Description="Choose a local or OneDrive sync folder"};
            if(folder.ShowDialog(this)!=DialogResult.OK)return;
            file=Path.Combine(folder.SelectedPath,"Project-X.pxprofile");
        }else{
            using FileDialog picker=op=="export"?new SaveFileDialog{FileName="Project-X.pxprofile"}:new OpenFileDialog();
            picker.Filter="Encrypted profile|*.pxprofile";picker.DefaultExt="pxprofile";
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            file=picker.FileName;
        }
        bool read=op=="import"||(op=="sync"&&File.Exists(file));
        var phrase=Ask(read?"Profile backup passphrase":"New backup passphrase (12+ characters)");
        if(phrase==null)return;
        if(phrase.Length<12||(!read&&phrase!=Ask("Confirm backup passphrase")))throw new InvalidDataException("Use matching passphrases of at least 12 characters.");
        var raw=read?await Task.Run(()=>ReadPortable(file)):null;
        if(Locked||closingWindow)return;
        long revision=0;
        var salt=read?ProfileCrypto.Salt(raw):RandomNumberGenerator.GetBytes(16);
        var key=Derive(phrase,salt);
        try{
            if(Locked)return;
            if(read){
                var backup=ProfileCrypto.Decrypt(raw,key);
                revision=backup.Revision;
                if(op=="sync")CheckHead(profile.SyncHeads.GetValueOrDefault(SyncId(file)),salt,revision,SHA256.HashData(raw));
                if(!Confirm("Replace bookmarks, tiles, themes and portable settings with this backup? Your vault is separate.")||Locked)return;
                ApplyPortable(backup);
            }else{
                raw=ProfileCrypto.Encrypt(Snapshot(),key,salt);
                if(op=="sync"){
                    if(profile.SyncHeads.ContainsKey(SyncId(file)))throw new InvalidDataException("Missing previous sync file. Choose a new folder.");
                    using var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                    output.Write(raw);
                }else Storage.Atomic(file,raw);
            }
            if(op=="sync"||read)StopSync();
            if(op=="sync"){
                syncFile=file;syncKey=key;syncSalt=salt;syncLast=SHA256.HashData(raw);localLast=Fingerprint(Snapshot());
                syncRevision=revision;SaveHead();Log("Encrypted folder sync active for this window.");
            }else Log(read?"Profile restored":"Encrypted profile saved");
        }finally{if(syncKey!=key)CryptographicOperations.ZeroMemory(key);}
    }
    Task SyncTick(bool review=false){
        if(syncKey==null||Locked||!syncTask.IsCompleted||pendingSync&&!review)return syncTask;
        return syncTask=RunSync(review);
    }
    async Task<bool> FinishSync(int timeoutMs=3000){
        var key=syncKey;
        try{
            await FlushSync().WaitAsync(TimeSpan.FromMilliseconds(timeoutMs));
            return syncKey!=null;
        }catch(TimeoutException){
            if(!closingWindow)Log("Sync timed out. Recent edits may only be available locally.");
            return false;
        }finally{
            if(syncKey==key){StopSync();syncTask=Task.CompletedTask;}
        }
    }
    async Task FlushSync(){
        var key=syncKey;
        await syncTask;
        if(key!=null&&syncKey==key&&!pendingSync)await SyncTick();
    }
    // Guarded write: a lock file beside the sync file serializes writers (other windows, processes and devices that
    // share the folder). Under the lock the digest is re-checked and the file is swapped with an atomic File.Replace
    // that keeps the replaced copy. If that copy is not the revision we expected, another writer slipped in and its
    // revision is kept as a conflict file instead of being lost. Outcome rules are in project_x_core (src/persist.rs).
    internal static async Task<int> WriteSync(string path,byte[] encrypted,byte[] expected,CancellationToken token){
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            await File.WriteAllBytesAsync(temp,encrypted,token).ConfigureAwait(false);
            using var gate=await SyncLock(path+".lock",token).ConfigureAwait(false);
            if(gate==null)return SyncWriteOutcome(false,false,false);
            if(!SHA256.HashData(ReadPortable(path)).SequenceEqual(expected)){
                // Another writer published first. Keep this writer's revision beside the sync file so no edit is lost.
                KeepConflict(temp,path);
                return SyncWriteOutcome(true,false,false);
            }
            token.ThrowIfCancellationRequested();
            string previous=path+"."+Guid.NewGuid().ToString("N")+".prev";
            File.Replace(temp,path,previous,true);
            bool same=SHA256.HashData(File.ReadAllBytes(previous)).SequenceEqual(expected);
            int outcome=SyncWriteOutcome(true,true,same);
            if(outcome==WriteOk)File.Delete(previous);
            else File.Move(previous,Path.Combine(Path.GetDirectoryName(path)??".",SyncConflictName(DateTime.UtcNow)));
            return outcome;
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void KeepConflict(string temp,string path){
        try{File.Move(temp,Path.Combine(Path.GetDirectoryName(path)??".",SyncConflictName(DateTime.UtcNow)),false);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // Exclusive lock file, removed on close. A lock left over from a crash is cleared once it is stale.
    internal static async Task<FileStream> SyncLock(string lockPath,CancellationToken token){
        for(int i=0;i<30;i++){
            try{return new FileStream(lockPath,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);}
            catch(IOException) when(File.Exists(lockPath)){
                try{if(SyncLockStale(DateTime.UtcNow-File.GetLastWriteTimeUtc(lockPath)))File.Delete(lockPath);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            await Task.Delay(100,token).ConfigureAwait(false);
        }
        return null;
    }
    async Task RunSync(bool review){
        var file=syncFile;
        var key=syncKey;
        try{
            var raw=await Task.Run(()=>ReadPortable(file));
            if(Locked||syncKey!=key)return;
            var digest=SHA256.HashData(raw);
            bool remote=!digest.SequenceEqual(syncLast);
            var local=Fingerprint(Snapshot());
            bool changed=!local.SequenceEqual(localLast);
            int step=SyncStep(remote,changed,pendingSync,!remote||ProfileCrypto.Salt(raw).SequenceEqual(syncSalt));
            if(step==SyncConflict){StopSync();Log("Sync conflict. Both copies kept. Export locally before reconnecting.");return;}
            if(step==SyncIncoming){
                var data=ProfileCrypto.Decrypt(raw,key);
                CheckHead(profile.SyncHeads.GetValueOrDefault(SyncId(file)),syncSalt,data.Revision,digest);
                if(!SyncRevisionOk(data.Revision,syncRevision))throw new InvalidDataException("Sync stopped. Stale revision.");
                pendingSync=true;
                State();
                if(!review||closingWindow){
                    if(!closingWindow)Log("Sync paused. Review incoming changes in Profiles.");return;
                }
                var question=changed
                    ?"Replace your unsynced local edits with the incoming profile? Choose No to keep both copies and export your local edits first."
                    :"Apply the incoming profile changes? Choose No to leave sync paused for later review.";
                if(!Confirm(question)){Log("Sync paused. Review again or stop sync to keep your local profile.");return;}
                if(Locked||closingWindow||syncKey!=key||!Fingerprint(Snapshot()).SequenceEqual(local))return;
                ApplyPortable(data);
                syncRevision=data.Revision;local=Fingerprint(Snapshot());
            }else if(step==SyncPublish){
                var revision=SyncNextRevision(syncRevision);
                var next=ProfileCrypto.Encrypt(Snapshot() with{Revision=revision},key,syncSalt);
                var expected=syncLast;
                var token=syncWrites.Token;
                var outcome=await Task.Run(()=>WriteSync(file,next,expected,token));
                if(Locked||syncKey!=key)return;
                if(outcome==WriteRemoteChanged){StopSync();Log("Remote file changed. Sync paused before writing.");return;}
                if(outcome==WriteBusy){Log("The sync folder is busy. Project-X will try again.");return;}
                if(outcome==WriteConflictKept){StopSync();Log("Another copy wrote the sync file at the same time. Its revision was kept as a conflict file beside it. Sync paused.");return;}
                digest=SHA256.HashData(next);syncRevision=revision;
            }else{pendingSync=false;return;}
            pendingSync=false;localLast=local;syncLast=digest;SaveHead();
        }catch(Exception ex){if(syncKey==key){StopSync();if(!closingWindow)Fail(ex);}}
    }
}
