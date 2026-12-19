global using System.Text.Json.Nodes;
global using System.Runtime.InteropServices;
global using Microsoft.Web.WebView2.WinForms;

record Mark(string Url,string Title,string Folder);
record Visit(string Url,string Title,DateTime When);
record Login(string Site,string User,string Password)
{
    // Stable identifier used by vault actions. Backfilled for older vaults. Not part of equality.
    public string Id {get;init;}
    public string Otp {get;init;}
    public virtual bool Equals(Login other)=>other is not null && Site==other.Site && User==other.User && Password==other.Password;
    public override int GetHashCode()=>HashCode.Combine(Site,User,Password);
    public static string NewId()=>Guid.NewGuid().ToString("N");
}
record Tile(string Url,string Name,string Image="",bool Custom=false);
class Profile
{
    public Dictionary<string,string> SyncHeads {get;set;}=new();
    public Dictionary<string,SitePolicy> Sites {get;set;}=new();
    public List<string> Lists {get;set;}=new();
    public List<Tile> Tiles {get;set;}=new();
    public Dictionary<string,string> SidebarIcons {get;set;}=new();
    public List<Mark> Marks {get;set;}=new();
    public List<Visit> History {get;set;}=new();
    public List<Visit> Downloads {get;set;}=new();
    public List<string> Folders {get;set;}=new(){"Favorites"};
    public List<SavedWindow> Recovery {get;set;}=new();
    public Dictionary<string,List<SavedWindow>> Workspaces {get;set;}=new();
    public List<string> Session {get;set;}=new();
    public HashSet<string> Exceptions {get;set;}=new();
    public HashSet<string> Never {get;set;}=new();
    public Dictionary<string,string> Permissions {get;set;}=new();
    public Dictionary<string,JsonObject> Themes {get;set;}=new();
    public JsonObject Options {get;set;}=new();
    public List<OneTabGroup> OneTab {get;set;}=new();
    // Wave 9: containers whose clear-on-exit did not finish (locked or failed exit). "" is the main profile.
    public List<string> PendingCleanup {get;set;}=new();
    // Toolbar popup page of each unpacked extension, read from its manifest at install.
    public Dictionary<string,string> ExtensionPopups {get;set;}=new();
    public string Folder {get;set;}="Favorites";
    public string Get(string key,string fallback="")=>Options[key]?.ToString()??fallback;
    public bool Flag(string key,bool fallback=false)=>bool.TryParse(Get(key),out var b)?b:fallback;
    public int Number(string key,int fallback,int min,int max)=>
        int.TryParse(Get(key),out var n)?Math.Clamp(n,min,max):fallback;
}

static class Storage
{
    public static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
    // Serializes profile and vault writes across windows and processes for this Windows user.
    public static T Exclusive<T>(Func<T> action)
    {
        using var mutex=new Mutex(false,"Local\\ProjectX.Storage."+Environment.UserName);
        bool owned=false;
        try{
            try{owned=mutex.WaitOne(TimeSpan.FromSeconds(10));}
            catch(AbandonedMutexException){owned=true;}
            if(!owned)throw new IOException("Another Project-X window is saving. Try again.");
            return action();
        }finally{if(owned)mutex.ReleaseMutex();}
    }
    public static void Atomic(string path,byte[] bytes)
    {
        string temp=path+"."+Guid.NewGuid().ToString("N");
        try { File.WriteAllBytes(temp,bytes); File.Move(temp,path,true); }
        finally { if(File.Exists(temp))File.Delete(temp); }
    }
    public static void Write<T>(string path,T value)
    {
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Json);
        try { Exclusive(()=>{Atomic(path,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));return 0;}); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    public static T Read<T>(string path) where T:new()
    {
        if(!File.Exists(path))return new T();
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        try {return JsonSerializer.Deserialize<T>(bytes,Json)??throw new InvalidDataException();}
        finally {CryptographicOperations.ZeroMemory(bytes);}
    }
}

sealed class Vault(string path) : IDisposable
{
    record Envelope(string Kdf,byte[] Salt,byte[] Nonce,byte[] Tag,byte[] Data);
    Envelope file;
    byte[] key;
    // Hash of vault.px as last read or written by this instance. Detects writes from other windows.
    byte[] seen;
    public bool Open=>key!=null;
    public bool Exists=>File.Exists(path);
    public DateTime Used=DateTime.UtcNow;
    public List<Login> Items {get;private set;}=new();
    public void Dispose()
    {
        if(key!=null) CryptographicOperations.ZeroMemory(key);
        key=null;
        file=null;
        seen=null;
        Items=new();
    }
    static byte[] Derive(string phrase,Envelope envelope)
    {
        if(envelope.Kdf=="PBKDF2-SHA256")return Rfc2898DeriveBytes.Pbkdf2(phrase,envelope.Salt,600000,HashAlgorithmName.SHA256,32);
#if RUST
        if(envelope.Kdf=="Argon2id")return Native.Derive(phrase,envelope.Salt);
#endif
        throw new InvalidDataException("This vault requires the matching Project-X build.");
    }
    static Envelope Fresh()
    {
#if RUST
        const string kdf="Argon2id";
#else
        const string kdf="PBKDF2-SHA256";
#endif
        return new(kdf,RandomNumberGenerator.GetBytes(16),null,null,null);
    }
    static List<Login> Decode(Envelope data,byte[] k)
    {
        using var aes=new AesGcm(k,16);
        var plain=new byte[data.Data.Length];
        try {
            aes.Decrypt(data.Nonce,data.Data,data.Tag,plain,"Project-X/1"u8);
            return Normalize(JsonSerializer.Deserialize<List<Login>>(plain)??throw new InvalidDataException());
        } finally {CryptographicOperations.ZeroMemory(plain);}
    }
    static List<Login> Normalize(List<Login> items)=>
        items.Where(x=>x!=null).Select(x=>string.IsNullOrEmpty(x.Id)?x with{Id=Login.NewId()}:x).ToList();
    static Envelope Seal(Envelope file,byte[] key,List<Login> items)
    {
        var plain=JsonSerializer.SerializeToUtf8Bytes(items);
        var nonce=RandomNumberGenerator.GetBytes(12);
        var tag=new byte[16];
        var data=new byte[plain.Length];
        using var aes=new AesGcm(key,16);
        try {
            aes.Encrypt(nonce,plain,data,tag,"Project-X/1"u8);
            return file with {Nonce=nonce,Tag=tag,Data=data};
        } finally {CryptographicOperations.ZeroMemory(plain);}
    }
    public void Unlock(string phrase)
    {
        if(phrase.Length<12)throw new InvalidDataException("Use at least 12 characters.");
        bool existing=Exists;
        var raw=existing?File.ReadAllBytes(path):null;
        var envelope=existing?JsonSerializer.Deserialize<Envelope>(
            ProtectedData.Unprotect(raw,null,DataProtectionScope.CurrentUser)):Fresh();
        var candidate=Derive(phrase,envelope);
        try {
            var records=existing?Decode(envelope,candidate):new List<Login>();
            bool backfilled=existing && Decoded(raw,envelope,candidate);
            Dispose();
            file=envelope; key=candidate; Items=records; Used=DateTime.UtcNow;
            seen=raw==null?null:SHA256.HashData(raw);
            if(!existing || backfilled) Commit(records);
        } catch {
            CryptographicOperations.ZeroMemory(candidate);
            Dispose();
            throw;
        }
    }
    // True when the stored records lacked IDs, so the backfilled IDs should be saved.
    static bool Decoded(byte[] raw,Envelope envelope,byte[] k)
    {
        using var aes=new AesGcm(k,16);
        var plain=new byte[envelope.Data.Length];
        try {
            aes.Decrypt(envelope.Nonce,envelope.Data,envelope.Tag,plain,"Project-X/1"u8);
            var list=JsonSerializer.Deserialize<List<Login>>(plain);
            return list!=null && list.Any(x=>x!=null && string.IsNullOrEmpty(x.Id));
        } finally {CryptographicOperations.ZeroMemory(plain);}
    }
    public void Commit(List<Login> items)
    {
        if(key==null)throw new InvalidDataException("Unlock the vault first.");
        items=Normalize(items);
        Storage.Exclusive(()=>{
            if(File.Exists(path)){
                var current=File.ReadAllBytes(path);
                var hash=SHA256.HashData(current);
                if(seen==null || !CryptographicOperations.FixedTimeEquals(hash,seen)){
                    Reload(current,hash);
                    throw new InvalidDataException("The vault changed in another window. Review the updated list and try again.");
                }
            }else if(seen!=null){
                Dispose();
                throw new InvalidDataException("The vault was deleted in another window.");
            }
            var next=Seal(file,key,items);
            var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(next),null,DataProtectionScope.CurrentUser);
            Storage.Atomic(path,bytes);
            seen=SHA256.HashData(bytes);
            file=next;Items=items;Used=DateTime.UtcNow;
            return 0;
        });
    }
    void Reload(byte[] raw,byte[] hash)
    {
        try {
            var envelope=JsonSerializer.Deserialize<Envelope>(ProtectedData.Unprotect(raw,null,DataProtectionScope.CurrentUser));
            var records=Decode(envelope,key);
            file=envelope;Items=records;seen=hash;Used=DateTime.UtcNow;
        } catch(CryptographicException) {
            Dispose();
            throw new InvalidDataException("The vault was replaced in another window. Unlock it again.");
        }
    }
    public void Backup(string target)=>Storage.Atomic(target,JsonSerializer.SerializeToUtf8Bytes(file));
    public void Restore(string target,string pass)
    {
        var data=JsonSerializer.Deserialize<Envelope>(File.ReadAllBytes(target));
        var k=Derive(pass,data);
        try {Commit(Decode(data,k));}
        finally {CryptographicOperations.ZeroMemory(k);}
    }
    public void Erase(){Storage.Exclusive(()=>{File.Delete(path);return 0;});Dispose();}
    public static string Generate(int length,string groups,bool avoid)
    {
        string[] pools={"ABCDEFGHIJKLMNOPQRSTUVWXYZ","abcdefghijklmnopqrstuvwxyz","0123456789","!@#$%^&*_-+=?"};
        var sets=pools.Where((_,i)=>groups.Contains(i.ToString())).Select(x=>avoid?
            string.Concat(x.Where(c=>!"Il1O0".Contains(c))):x).ToArray();
        if(sets.Length==0)throw new InvalidDataException("Select at least one character group.");
        var result=new char[Math.Clamp(length,8,128)];
        string all=string.Concat(sets);
        for(int i=0;i<result.Length;i++){
            var set=i<sets.Length?sets[i]:all;
            result[i]=set[RandomNumberGenerator.GetInt32(set.Length)];
        }
        for(int i=result.Length-1;i>0;i--){
            int j=RandomNumberGenerator.GetInt32(i+1);
            (result[j],result[i])=(result[i],result[j]);
        }
        return new string(result);
    }
}
