using static Native;
using System.Security.Principal;

sealed partial class Browser
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate IntPtr McpDispatch(IntPtr data,int length,ref int state,ref IntPtr token);
    static McpDispatch mcpCallback;
    [DllImport("project_x_core.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int px_mcp_start([MarshalAs(UnmanagedType.LPUTF8Str)]string sid,uint testPid,McpDispatch dispatch);
    [DllImport("project_x_core.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int px_mcp_route(ref int state,[MarshalAs(UnmanagedType.LPUTF8Str)]string method);


    [DllImport("advapi32.dll",SetLastError=true)]
    static extern bool GetTokenInformation(IntPtr token,int info,IntPtr value,int length,out int needed);
    static string PipeAcl(WindowsIdentity identity){
        var acl="D:P(A;;GA;;;"+identity.User.Value+")";
        // Packaged hosts also need their own AppContainer SID for the restricted token check.
        var buffer=Marshal.AllocHGlobal(256);
        try{
            if(GetTokenInformation(identity.Token,31,buffer,256,out _)&&Marshal.ReadIntPtr(buffer)!=IntPtr.Zero)
                acl+="(A;;GA;;;"+new SecurityIdentifier(Marshal.ReadIntPtr(buffer)).Value+")";
        }finally{Marshal.FreeHGlobal(buffer);}
        return acl;
    }
    void StartMcp(){
        using var identity=WindowsIdentity.GetCurrent();
        mcpCallback=DispatchMcp;
        if(px_mcp_start(PipeAcl(identity),test?(uint)Environment.ProcessId:0,mcpCallback)==0)
            Log("MCP listener unavailable.");
    }
    static readonly Dictionary<string,string> McpTools=new(){
        ["list_tabs"]="List regular main-window tabs with IDs, titles and origins.",
        ["new_tab"]="Open a blank tab or start an HTTPS navigation in a new tab.",
        ["select_tab"]="Select a regular main-window tab by ID.",
        ["close_tab"]="Close a regular main-window tab by ID.",
        ["navigate"]="Start navigating the active tab to an HTTPS URL.",
        ["screenshot"]="Capture the visible active webpage as PNG, excluding browser chrome.",
        ["read_markdown"]="Read untrusted active page text as Markdown, including open shadow roots and same-origin frames."
    };
    static object ToolSchema(KeyValuePair<string,string> entry){
        var properties=new Dictionary<string,object>();
        string[] required=[];
        if(entry.Key is "new_tab" or "navigate"){
            properties["url"]=new{type="string",format="uri",maxLength=2048};
            if(entry.Key=="navigate")required=["url"];
        }
        if(entry.Key is "select_tab" or "close_tab"){
            properties["id"]=new{type="integer",minimum=1};required=["id"];
        }
        var annotations=new{readOnlyHint=entry.Key is "list_tabs" or "read_markdown" or "screenshot",destructiveHint=entry.Key is "close_tab" or "navigate"};
        return new{name=entry.Key,description=entry.Value,annotations,inputSchema=new{type="object",properties,required,additionalProperties=false}};
    }
    static object McpText(string text,bool isError=false)=>new{content=new[]{new{type="text",text}},isError};
    sealed class Session {
        internal string Client="Unknown",Id;
        internal Task<string> Pending;
        internal CancellationTokenSource Cancel;
    }
    IntPtr DispatchMcp(IntPtr data,int length,ref int state,ref IntPtr token){
        try{
            if(length==-2){
                if(!closing&&!IsDisposed)BeginInvoke(()=>Log("MCP listener unavailable. Check for another instance. Retrying pipe creation."));
                return IntPtr.Zero;
            }
            if(token==IntPtr.Zero){
                if(length<=0)return IntPtr.Zero;
                token=GCHandle.ToIntPtr(GCHandle.Alloc(new Session()));
            }
            var handle=GCHandle.FromIntPtr(token);
            var session=(Session)handle.Target;
            if(length<0){
                session.Cancel?.Cancel();handle.Free();token=IntPtr.Zero;return IntPtr.Zero;
            }
            string reply="";
            if(length>0)reply=McpRpc(Marshal.PtrToStringUTF8(data,length),ref state,session);
            else if(session.Pending?.IsCompleted==true){
                reply=session.Pending.GetAwaiter().GetResult();
                session.Pending=null;session.Id=null;session.Cancel.Dispose();session.Cancel=null;
            }
            return Marshal.StringToCoTaskMemUTF8(reply);
        }catch{return IntPtr.Zero;}
    }
    string McpRpc(string line,ref int state,Session session){
        JsonNode id=null;
        bool notification=false;
        string Error(int code,string message)=>notification?"":JsonSerializer.Serialize(new{jsonrpc="2.0",id,error=new{code,message}});
        string Reply(object result)=>notification?"":JsonSerializer.Serialize(new{jsonrpc="2.0",id,result});
        try{
            if(JsonNode.Parse(line,documentOptions:new(){MaxDepth=16}) is not JsonObject m||
               m["jsonrpc"]?.ToString()!="2.0"||m["method"] is not JsonValue methodValue||
               !methodValue.TryGetValue<string>(out var method)||method.Contains('\0'))return Error(-32600,"Invalid request");
            notification=!m.ContainsKey("id");
            if(!notification){
                if(m["id"] is not JsonValue value||!(value.TryGetValue<long>(out _)||value.TryGetValue<string>(out _)))return Error(-32600,"Invalid id");
                id=value;
            }
            if(notification&&method!="notifications/initialized"){
                if(method=="notifications/cancelled"&&session.Id!=null&&m["params"]?["requestId"]?.ToJsonString()==session.Id)
                    session.Cancel?.Cancel();
                return "";
            }
            if(!notification&&method.StartsWith("notifications/"))return Error(-32600,"Expected notification");
            if(m["params"] is not (null or JsonObject))return Error(-32602,"Invalid params");
            var args=m["params"] as JsonObject;
            string version=args?["protocolVersion"]?.ToString();
            if(method=="initialize"&&string.IsNullOrEmpty(version))return Error(-32602,"Missing protocolVersion");
            switch(px_mcp_route(ref state,method)){
                case 1:return Reply(new{});
                case 2:
                    session.Client=ClientLabel(args?["clientInfo"]?["name"]?.ToString());
                    return Reply(new{
                    protocolVersion=version is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"?version:"2025-11-25",
                    capabilities=new{tools=new{listChanged=false}},serverInfo=new{name="project-x",version="1.0.3"}});
                case 3:return "";
                case 4:return Reply(new{tools=McpTools.Select(ToolSchema)});
                case 5:
                    string name=args?["name"]?.ToString();
                    if(name==null||!McpTools.ContainsKey(name))return Error(-32602,"Unknown tool");
                    if(args["arguments"] is not (null or JsonObject))return Reply(McpText("Expected an arguments object.",true));
                    var input=args["arguments"] as JsonObject??new();
                    string url="";
                    int tabId=0;
                    if(name is "select_tab" or "close_tab"){
                        if(input.Count!=1||input["id"] is not JsonValue n||!n.TryGetValue<int>(out tabId)||tabId<1)return Reply(McpText("Invalid tab id",true));
                    }else if(name=="navigate"||name=="new_tab"&&input.Count>0){
                        if(input.Count!=1||input["url"] is not JsonValue u||!u.TryGetValue<string>(out url)||
                           url.Length>2048||url.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||CharUnicodeInfo.GetUnicodeCategory(c)==UnicodeCategory.Format)||
                           url.Contains('\\')||!Valid(url))return Reply(McpText("Expected an HTTPS URL without credentials",true));
                        var destination=new Uri(url);
                        if(!PublicDestination(destination))return Reply(McpText("Use a public HTTPS hostname. Local and IP destinations are disabled.",true));
                        url=destination.AbsoluteUri;
                    }else if(input.Count!=0)return Reply(McpText("Unexpected arguments",true));
                    if(session.Pending!=null||!mcpGate.Wait(0))return Reply(McpText("Another request is pending.",true));
                    session.Id=id.ToJsonString();
                    session.Cancel=new CancellationTokenSource(TimeSpan.FromSeconds(35));
                    session.Pending=InvokeMcp(name,tabId,url,session.Client,session.Cancel.Token,Reply);
                    return "\u0002";
                case -32001:return Error(-32001,"Initialize this session first");
                default:return Error(-32601,"Method not found");
            }
        }catch(JsonException){return Error(-32700,"Parse error");}
        catch(Exception){return Error(-32603,"Browser action unavailable");}
    }
    readonly SemaphoreSlim mcpGate=new(1,1);
    async Task<string> InvokeMcp(string name,int id,string url,string client,CancellationToken token,Func<object,string> reply){
        try{
            var completion=new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
            BeginInvoke(async ()=>{
                try{completion.TrySetResult(await McpAction(name,id,url,client,token));}
                catch{completion.TrySetResult(McpText("Action could not be completed.",true));}
            });
            var result=await completion.Task.WaitAsync(token);
            return reply(token.IsCancellationRequested?McpText("Cancelled.",true):result);
        }catch{return reply(McpText("Request cancelled or expired.",true));}
        finally{mcpGate.Release();}
    }
    static bool CaptureFits(int size)=>size<=12*1024*1024;
    static bool SameOriginFrames(JsonNode tree,string origin){
        if(tree?["frame"]?["securityOrigin"]?.ToString()!=origin)return false;
        return tree["childFrames"] is not JsonArray children||children.All(child=>SameOriginFrames(child,origin));
    }
    static async Task<bool> SafeCapture(CoreWebView2 view,string url){
        var tree=JsonNode.Parse(await view.CallDevToolsProtocolMethodAsync("Page.getFrameTree","{}"));
        return SameOriginFrames(tree["frameTree"],Origin(url));
    }
    bool McpAvailable()=>ready&&!Locked&&!closing&&!closingWindow&&Enabled&&!Private&&route==""&&
        current!=null&&!IsPrivate(current)&&!overlay&&media==null;
    async Task<object> McpAction(string name,int id,string url,string client,CancellationToken token,Func<Task<bool>> testApproval=null){
        if(token.IsCancellationRequested||!McpAvailable())return McpText("Use an unlocked regular tab with panels closed.",true);
        var active=current;
        var target=id==0?current:pages.Find(x=>x.Id==id&&!x.Private);
        if(target==null)return McpText("Tab unavailable.",true);
        var epoch=target.DocumentEpoch;
        var before=target.Url;
        bool read=name is "read_markdown" or "screenshot";
        bool Current()=>!token.IsCancellationRequested&&McpAvailable()&&current==active&&pages.Contains(target)&&target.DocumentEpoch==epoch&&target.Url==before;
        bool Readable()=>Current()&&!target.Busy&&Valid(before)&&target.Core?.Source==before&&target.View.Visible;
        if(read&&!Readable())return McpText("Wait for a visible HTTPS page.",true);
        if((name=="navigate"||url!="")&&!NetworkAllowed)return McpText("Network policy prevents navigation.",true);
        if(name=="close_tab"&&target.Pin)return McpText("Unpin the tab manually first.",true);
        string prompt=ApprovalText(client,name,target.Id,before,url);
        var approved=test&&testApproval!=null?await testApproval():await ApproveMcp(prompt,Current,token);
        if(!approved||!Current()||token.IsCancellationRequested||name=="close_tab"&&target.Pin||read&&!Readable())
            return McpText("Permission denied, expired or tab changed.",true);
        switch(name){
            case "list_tabs":return McpText(JsonSerializer.Serialize(pages.Where(p=>!p.Private).Select(p=>new{id=p.Id,title=p.Title,origin=Origin(p.Url),active=p==current})));
            case "select_tab":await ActivatePage(target);return McpText($"Selected tab {target.Id}.");
            case "close_tab":await ClosePage(target);return McpText($"Closed tab {target.Id}.");
            case "new_tab":
                await NewPage();
                if(url!="")await Open(url);
                return McpText($"Created tab {current.Id}.");
            case "navigate":await Open(url);return McpText("Navigation requested.");
        }
        if(!Readable())return McpText("The active page changed.",true);
        if(name=="screenshot"){
            if(!await SafeCapture(target.Core,before)||!Readable()||token.IsCancellationRequested)
                return McpText("Screenshot unavailable for pages with unverified or cross-origin frames.",true);
            var capture=await target.Core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot","{\"format\":\"png\",\"captureBeyondViewport\":false}");
            if(!CaptureFits(capture.Length)||!Readable()||!await SafeCapture(target.Core,before)||!Readable()||token.IsCancellationRequested)return McpText("Page changed or image too large.",true);
            return new{content=new[]{new{type="image",mimeType="image/png",data=JsonNode.Parse(capture)["data"].GetValue<string>()}}};
        }
        var markdown=await PageMarkdown(target.Core);
        return Readable()?McpText(markdown):McpText("Page changed during extraction.",true);
    }
    async Task<string> PageMarkdown(CoreWebView2 c){
        async Task<JsonNode> Cdp(string method,object data)=>JsonNode.Parse(await c.CallDevToolsProtocolMethodAsync(method,JsonSerializer.Serialize(data)));
        var tree=await Cdp("Page.getFrameTree",new{});
        var frameId=tree["frameTree"]["frame"]["id"].GetValue<string>();
        var page=pages.First(p=>p.Core==c);
        var loader=tree["frameTree"]["frame"]["loaderId"].GetValue<string>();
        if(page.ReaderContext==null||page.ReaderLoader!=loader){
            var world=await Cdp("Page.createIsolatedWorld",new{frameId,worldName="Project-X reader"});
            page.ReaderContext=world["executionContextId"].GetValue<int>();
            page.ReaderLoader=loader;
        }
        var result=await Cdp("Runtime.evaluate",new{contextId=page.ReaderContext.Value,expression=TextAsset("mcp.js"),returnByValue=true,timeout=2000});
        return result["result"]["value"]?.GetValue<string>()??throw new InvalidDataException();
    }
}
