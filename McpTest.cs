sealed partial class Browser
{
    bool mcpTestWait;
    async Task TestMcpPipe(){
        using var launcher=new Process{StartInfo=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Project-X-MCP.exe")){
            Arguments="--test-pid="+Environment.ProcessId,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true}};
        launcher.Start();
        try{
            async Task<JsonNode> Request(string method,int id,object parameters){
                await launcher.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new{jsonrpc="2.0",id,method,@params=parameters}));
                var line=await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8));
                if(line==null)throw new Exception(await launcher.StandardError.ReadToEndAsync());
                var response=JsonNode.Parse(line);
                Check(response["id"]?.GetValue<int>()==id,"MCP correlated "+method);
                return response;
            }
            Check((await Request("tools/list",1,new{}))["error"]!=null,"Require initialize");
            Check((await Request("initialize",2,new{protocolVersion="2025-06-18",clientInfo=new{name="test",version="1"},capabilities=new{}}))["result"]["protocolVersion"].ToString()=="2025-06-18","MCP negotiation");
            await launcher.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}");
            Check((await Request("tools/list",3,new{}))["result"]["tools"].AsArray().Count==7,"MCP seven tools over stdio");
            Check((await Request("tools/call",4,new{name="navigate",arguments=new{url="file:///test"}}))["result"]["isError"].GetValue<bool>(),"MCP rejects non-HTTPS");
            var count=pages.Count;
            Check((await Request("tools/call",5,new{name="new_tab"}))["result"]["isError"].GetValue<bool>()&&pages.Count==count,"No browser action without permission");
            mcpTestWait=true;
            await launcher.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"tools/call\",\"id\":6,\"params\":{\"name\":\"new_tab\"}}");
            Check((await Request("ping",7,new{}))["result"]!=null,"Ping during a pending permission");
            await launcher.StandardInput.WriteLineAsync("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/cancelled\",\"params\":{\"requestId\":6}}");
            var cancelled=JsonNode.Parse(await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
            Check(cancelled["id"].GetValue<int>()==6&&cancelled["result"]["isError"].GetValue<bool>()&&pages.Count==count,"Cancelled approval cannot open a tab");
            mcpTestWait=false;
            await Task.Delay(1500);
            var resumed=await Request("tools/list",9,new{});
            Check(resumed["result"]["tools"].AsArray().Count==7&&pages.Count==count,"Idle pipe reconnect restores handshake only");
            Check(resumed["result"]["tools"][0]["annotations"]["readOnlyHint"].GetValue<bool>(),"MCP tool hints");
            using(var user=System.Security.Principal.WindowsIdentity.GetCurrent()){
                string acl=PipeAcl(user);
                Check(acl.StartsWith("D:P(A;;GA;;;"+user.User.Value+")")&&!acl.Contains(";;;WD")&&!acl.Contains(";;;AN"),"Pipe ACL restricted to user and package");
            }
            await launcher.StandardInput.WriteAsync("{\"jsonrpc\":\"2.0\",\"method\":\"ping\",\"id\":8}");
            launcher.StandardInput.Close();
            var last=JsonNode.Parse(await launcher.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(3)));
            Check(last["id"].GetValue<int>()==8,"Final stdin frame without newline");
            await launcher.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Check(launcher.ExitCode==0,"Launcher exits on EOF");
        }finally{if(!launcher.HasExited)launcher.Kill();}
    }
}
sealed partial class Browser
{
    async Task TestMcpControls(){
        static bool Failed(object x)=>JsonSerializer.SerializeToNode(x)["isError"]?.GetValue<bool>()==true;
        Task<bool> Accept()=>Task.FromResult(true);
        var source=current;
        Check(McpAvailable(),"Regular tab available for MCP");
        Check(!Failed(await McpAction("list_tabs",0,"","Fixture",default,Accept)),"Approved list tabs");
        Check(!Failed(await McpAction("read_markdown",0,"","Fixture",default,Accept)),"Approved page read");
        Check(!Failed(await McpAction("screenshot",0,"","Fixture",default,Accept)),"Approved viewport capture");
        Check(CaptureFits(12*1024*1024)&&!CaptureFits(12*1024*1024+1),"Screenshot response size cap");
        var after=await McpAction("list_tabs",0,"","Fixture",default,()=>{source.DocumentEpoch++;return Accept();});
        Check(Failed(after),"Page change invalidates consent");
        source.Pin=true;
        Check(Failed(await McpAction("close_tab",source.Id,"","Fixture",default,Accept))&&pages.Contains(source),"Pinned tab cannot be closed by MCP");
        source.Pin=false;
        Check(Failed(await McpAction("new_tab",0,"","Fixture",new CancellationToken(true),Accept))&&current==source,"Expired request cannot execute");
        var warning=ApprovalText("Fixture","navigate",1,"https://example.org/a","https://xn--bcher-kva.example/?q="+new string('x',100));
        Check(warning.Contains("different origin")&&warning.Contains("internationalized")&&warning.Contains("long query")&&warning.Contains("Fixture"),"MCP navigation disclosure");
        Check(!PublicDestination(new Uri("https://localhost"))&&!PublicDestination(new Uri("https://[::1]"))&&!PublicDestination(new Uri("https://192.0.2.1.1/"))&&!PublicDestination(new Uri("https://router.local/")),"MCP local destination filtering");
        Check(!LocalDownloadFolder(@"\\server\share")&&!LocalDownloadFolder("//server/share")&&!LocalDownloadFolder(@"\\?\UNC\server\share"),"Reject UNC paths before any filesystem query");
        var frames=JsonNode.Parse("""{"frame":{"securityOrigin":"https://example.org"},"childFrames":[{"frame":{"securityOrigin":"https://other.test"}}]}""");
        Check(!SameOriginFrames(frames,"https://example.org"),"Reject screenshot with third-party frame");
    }
}
