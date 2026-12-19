using System.Text.Json.Nodes;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        int vpn=Array.IndexOf(args,"--require-vpn");
        if(vpn>=0)Models.RequiredVpn=vpn+1<args.Length?args[vpn+1]:"";
        if(args.Contains("--test"))return Test();
        if(args.Contains("--offline"))return Models.Installed().Length>0?0:8;
        Application.Run(new ConsoleWindow());
        return 0;
    }
    static int Test()
    {
        using var ui=new ConsoleWindow();
        if(!ui.CheckDiscovery())return 12;
        var names=Models.Names(JsonNode.Parse("""{"models":[{"name":"one"},{"name":"two:cloud"},{"name":"remote","remote_host":"x"}]}"""));
        if(names.Length!=1 || names[0]!="one")return 1;
        if(ConsoleWindow.Valid("file:///bad") || ConsoleWindow.Valid("https://localhost/path") ||
            !ConsoleWindow.Valid("https://example.org/"))return 2;
        foreach(var provider in Models.Options){
            using var req=Models.Request(provider,"example","fake-key",new(){new("user","test")});
            var body=req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if(body.Contains("fake-key") || !body.Contains("test"))return 3;
            if(provider==Models.Local && req.Headers.Authorization!=null)return 4;
            var reply=JsonNode.Parse("""{"message":{"content":"hello"},"choices":[{"message":{"content":"hello"}}],"content":[{"text":"hello"}]}""");
            if(provider!=Models.Cursor && Models.Read(provider,reply)!="hello")return 5;
        }
        string previous=Models.RequiredVpn;
        try {
            Models.RequiredVpn=null;
            if(!Models.NetworkAllowed())return 9;
            Models.RequiredVpn="Project-X missing adapter "+Guid.NewGuid();
            try {Models.EnsureNetwork();return 10;} catch(InvalidDataException){}
            Models.RequiredVpn="";
            if(Models.NetworkAllowed(true))return 11;
        } finally {Models.RequiredVpn=previous;}
        string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".txt");
        ConsoleWindow.WriteNew(file,"first");
        try {
            try {ConsoleWindow.WriteNew(file,"second");return 6;} catch(IOException){}
            return File.ReadAllText(file)=="first"?0:7;
        } finally {File.Delete(file);}
    }
}
