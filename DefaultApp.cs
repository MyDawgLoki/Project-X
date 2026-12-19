using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Win32;
using static Native;

// Default-browser registration, single-instance link forwarding, paywall detection and Archive.is lookup.
sealed partial class Browser
{
    // --- Launch arguments and single-instance forwarding ---------------------------------------
    // The first non-flag argument Windows passes when a link is clicked. Plain http links are
    // upgraded to HTTPS. A local .htm, .html, .pdf or .webp file (rooted, non-UNC, existing) becomes its
    // file:/// address. Anything else is ignored.
    internal static string LaunchUrl(IEnumerable<string> args)
    {
        foreach(var raw in args){
            var arg=raw?.Trim().Trim('"')??"";
            if(arg.Length==0 || arg.StartsWith("--",StringComparison.Ordinal))continue;
            if(arg.Length>4096 || arg.Any(char.IsControl))return null;
            if(Http(arg))arg=Upgrade(new Uri(arg).AbsoluteUri);
            if(Valid(arg))return new Uri(arg).AbsoluteUri;
            return LocalFile(arg);
        }
        return null;
    }
    static string OpenPipeName(string suffix="")
    {
        using var identity=WindowsIdentity.GetCurrent();
        return "ProjectX-Open-"+Process.GetCurrentProcess().SessionId+"-"+identity.User?.Value+suffix;
    }
    // Sends a link (or an empty focus request) to the running window. CurrentUserOnly makes Windows
    // check that the pipe belongs to this same user before anything is written.
    internal static bool ForwardUrl(string pipe,string url)
    {
        try{
            using var client=new NamedPipeClientStream(".",pipe,PipeDirection.Out,PipeOptions.CurrentUserOnly);
            client.Connect(3000);
            AllowSetForegroundWindow(-1);
            var bytes=Encoding.UTF8.GetBytes(url??"");
            client.Write(bytes,0,bytes.Length);
            client.Flush();
            return true;
        }catch(Exception ex) when(ex is IOException or TimeoutException or UnauthorizedAccessException or InvalidOperationException){return false;}
    }
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
    string launchTarget;
    CancellationTokenSource openPipe;
    internal readonly List<string> forwarded=new();
    void StartOpenPipe(string name)
    {
        if(openPipe!=null)return;
        var stop=openPipe=new CancellationTokenSource();
        var token=stop.Token;
        _=Task.Run(async ()=>{
            while(!token.IsCancellationRequested){
                try{
                    using var server=new NamedPipeServerStream(name,PipeDirection.In,1,PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
                    limit.CancelAfter(2000);
                    var buffer=new byte[8192];
                    int total=0,read;
                    while(total<buffer.Length&&(read=await server.ReadAsync(buffer.AsMemory(total),limit.Token))>0)total+=read;
                    if(total>=buffer.Length)continue;
                    string text;
                    try{text=new UTF8Encoding(false,true).GetString(buffer,0,total);}catch(DecoderFallbackException){continue;}
                    // Versioned request (project_x_core): private flag plus address. Plain text from an older copy is a regular request.
                    var address=LaunchDecode(text,out bool privateMode);
                    if(address==null)continue;
                    var url=LaunchUrl(new[]{address});
                    if(address.Length>0&&url==null)continue;
                    if(!IsDisposed&&!closing)BeginInvoke(async ()=>{
                        try{await OpenForwarded(url,privateMode);}catch(Exception ex){Fail(ex);}
                    });
                }
                catch(OperationCanceledException){if(token.IsCancellationRequested)break;}
                catch(ObjectDisposedException){break;}
                catch(InvalidOperationException){break;}
                catch(IOException){try{await Task.Delay(500,token);}catch(OperationCanceledException){break;}}
                catch(UnauthorizedAccessException){break;}
            }
        });
    }
    void StopOpenPipe(){try{openPipe?.Cancel();}catch(ObjectDisposedException){}}
    // Tests record forwarded requests unless they ask for the live path.
    internal bool forwardLive;
    internal async Task OpenForwarded(string url,bool privateMode=false)
    {
        if(closing||IsDisposed)return;
        if(test&&!forwardLive){forwarded.Add((privateMode?"private:":"")+(url??""));return;}
        if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Maximized;
        Activate();BringToFront();
        switch(LaunchAction(privateMode,url!=null,Locked,ready)){
            case LaunchPrivateWindow:OpenPrivateLaunch(url);return;
            case LaunchRefusePrivate:
                if(!Locked)Log("A private launch was refused because Project-X is still starting. Nothing was opened in a regular tab.");
                return;
            case LaunchDefer:launchTarget=url;return;
            case LaunchRegularTab:break;
            default:return;
        }
        if(LocalUrl(url)){await OpenLocal(url,true);return;}
        if(!NetworkAllowed){Log("Connect a configured VPN first.");return;}
        await NewPage(url);
    }

    // A private launch opens its own private window. Its pages never reach history, recovery or the shared profile.
    internal Browser OpenPrivateLaunch(string url)
    {
        var child=new Browser(root,true,test,route){container=container,launchTarget=url};
        child.Show(this);
        return child;
    }

    // --- Set as default browser ----------------------------------------------------------------
    // Tests point this at a throwaway HKCU subkey so the real registration is never touched.
    internal RegistryKey defaultHive;
    void MakeDefault()
    {
        string exe=Environment.ProcessPath;
        if(string.IsNullOrEmpty(exe)||!Path.GetFileName(exe).Equals("Project-X.exe",StringComparison.OrdinalIgnoreCase))
            exe=Path.Combine(AppContext.BaseDirectory,"Project-X.exe");
        DefaultBrowser.Register(defaultHive??Registry.CurrentUser,exe);
        if(test)return;
        try{Process.Start(new ProcessStartInfo(DefaultBrowser.SettingsUri){UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception){}
        Log("Project-X is registered. In Windows Settings, select Set default.");
    }

    // --- Paywall detection and Archive.is --------------------------------------------------------
    // ArchiveHost (archive.is, .ph, .today, .li, .md, .vn, .fo) is in project_x_core.
    internal const string PaywallProbe="""
        (()=>{
          if(/^archive\.(is|ph|today|li|md|vn|fo)$/i.test(location.hostname))return false;
          const words=/(subscribe|subscription) (now )?to (continue|keep) reading|already (a|an existing) (subscriber|member)\b|(you('|\u2019)ve|you have) reached your (free |monthly )?(article|story|stories|articles|page|read)s? limit|create a free account to (continue|keep) reading|(register|sign up) (for free )?to (continue|keep) reading|this (article|story|content) is (only )?(for|available to|exclusive to|reserved for) (paid |our )?(subscribers|members)|to continue reading,? (please )?(subscribe|sign in|log in|register)|unlock (this|the full) (article|story)|become a subscriber to (read|continue)|subscribe for full access/i;
          const visible=el=>{const r=el.getBoundingClientRect(),s=getComputedStyle(el);return r.width>=200&&r.height>=60&&s.display!=='none'&&s.visibility!=='hidden'&&Number(s.opacity)>.05};
          const text=el=>(el.innerText||'').slice(0,4000);
          const gate='[class*=paywall i],[id*=paywall i],[class*=piano-offer i],[id*=piano i][class*=offer i],.tp-modal,.tp-container-inner,[class*=regwall i],[id*=regwall i],[class*=metered-paywall i],[class*=meteredContent i],[class*=subscribe-wall i],[class*=subscription-wall i],[class*=subscriber-wall i],[class*=gateway-content i],[id*=gateway-content i],[data-testid*=paywall i],[class*=premium-wall i],[class*=article-gate i],[class*=reg-gate i],[class*=registration-wall i]';
          const gates=[...document.querySelectorAll(gate)].filter(visible);
          if(gates.some(el=>words.test(text(el))))return true;
          const locked=[document.documentElement,document.body].some(el=>{if(!el)return false;const s=getComputedStyle(el);return s.overflow==='hidden'||s.overflowY==='hidden'||s.position==='fixed'});
          if(gates.length&&locked)return true;
          const modal='dialog[open],[role=dialog],[aria-modal=true],[class*=modal i],[class*=overlay i],[class*=offer i],[class*=wall i],[class*=gate i],[class*=meter i],[class*=subscri i],[id*=modal i],[id*=overlay i],[id*=offer i]';
          return [...document.querySelectorAll(modal)].slice(0,300).some(el=>{
            const s=getComputedStyle(el);
            return (s.position==='fixed'||s.position==='sticky'||el.matches('dialog[open],[aria-modal=true]'))&&visible(el)&&words.test(text(el));
          });
        })()
        """;
    // Fills the "search the archive for saved snapshots" box (name=q), never the top archive/save form.
    internal static string ArchiveFill(string target)=>"((target)=>{"+"""
          if(!/^archive\.(is|ph|today|li|md|vn|fo)$/i.test(location.hostname))return false;
          const boxes=[...document.querySelectorAll('#search input[name=q],form[action*=search i] input[name=q],input#q,input[name=q]')];
          const q=boxes.find(x=>x.form&&x.form.id!=='submiturl'&&!x.form.querySelector('input[name=url]'));
          if(!q)return false;
          const setter=Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value').set;
          q.focus();setter.call(q,target);
          q.dispatchEvent(new Event('input',{bubbles:true}));q.dispatchEvent(new Event('change',{bubbles:true}));
          if(q.form.requestSubmit)q.form.requestSubmit();else q.form.submit();
          return true;
        })(
        """+JsonSerializer.Serialize(target)+")";
    readonly HashSet<string> paywallDismissed=new();
    async Task OpenArchive(string target)
    {
        if(current==null||Locked)return;
        if(!Valid(target))throw new InvalidDataException("Open an HTTPS page first.");
        if(Mode=="Lockdown")throw new InvalidDataException("Archive lookup needs page scripts, which Lockdown disables.");
        if(!NetworkAllowed)throw new InvalidDataException("Connect a configured VPN first.");
        var page=Make("https://archive.is/",current.Secret);
        page.ArchiveQuery=new Uri(target).AbsoluteUri;
        pages.Add(page);
        await ActivatePage(page);
    }
    // Runs after each successful navigation: one-shot Archive.is query fill, then paywall detection.
    async Task AfterLoad(Page p,CoreWebView2 c)
    {
        if(!pages.Contains(p)||p.Core!=c||Locked||Mode=="Lockdown"||!Valid(p.Url))return;
        var host=new Uri(p.Url).IdnHost;
        if(p.ArchiveQuery!=null){
            if(!ArchiveHost(host)){p.ArchiveQuery=null;}
            else{
                var target=p.ArchiveQuery;
                try{
                    if(await c.ExecuteScriptAsync(ArchiveFill(target))=="true"||++p.ArchiveTries>=4)p.ArchiveQuery=null;
                }catch(InvalidOperationException){}
                return;
            }
        }
        if(ArchiveHost(host)||!On("paywall",true)||!Ext("extPaywallArchive"))return;
        var epoch=p.DocumentEpoch;
        foreach(var wait in new[]{1200,2600}){
            await Task.Delay(wait);
            if(!pages.Contains(p)||p.Core!=c||p.DocumentEpoch!=epoch||Locked||p.PaywallEpoch==epoch)return;
            if(paywallDismissed.Contains(p.Url))return;
            string found;
            try{found=await c.ExecuteScriptAsync(PaywallProbe);}catch(InvalidOperationException){return;}
            if(found!="true"||!pages.Contains(p)||p.DocumentEpoch!=epoch)continue;
            p.PaywallEpoch=epoch;
            if(p==current)Send(new{kind="paywall",id=p.Id,url=p.Url});
            return;
        }
    }
    async Task ArchiveCommand(string op,string value)
    {
        if(op=="dismiss"){if(Valid(value)&&paywallDismissed.Count<500)paywallDismissed.Add(value);return;}
        await OpenArchive(Valid(value)?value:current?.Url);
    }
}
