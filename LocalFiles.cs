using static Native;

// Local .htm, .html, .pdf and .webp documents and the Tor switch.
// Local files only open from user actions Project-X itself trusts: a Windows launch argument, a link
// forwarded over the single-instance pipe, a drop on the Project-X window (tab strip, toolbar or new
// tab page) and the address bar. Web pages can never send a tab to file://. Local tabs get no
// privileged channel: ad scripts, the skip channel, vault autofill, paywall detection, MCP and history
// all require an HTTPS address.
sealed partial class Browser
{
    internal const int MaxDroppedFiles=10;
    // Whether a navigation to a file:/// address may proceed in a tab whose committed address is current.
    // expected is the one-shot target Project-X set for a user action. Redirects never qualify.
    internal static bool LocalNavigation(string current,string expected,string target,bool userInitiated,bool redirected,bool history)=>
        LocalNavigationAllowed(current,expected,target,userInitiated,redirected,history);
    internal static bool FileScheme(string url)=>url!=null&&url.StartsWith("file:",StringComparison.OrdinalIgnoreCase);
    internal static string LocalTitle(string url)=>LocalFileTitle(url)??"Local file";
    // Text typed into the address bar that names a local file (drive path, UNC path or file: URL).
    internal static bool LooksLocal(string text)=>LooksLocalText(text);
    internal const string LocalHelp="Open a .htm, .html, .pdf or .webp file stored on this PC. Network (UNC) paths and other file types are not allowed.";

    // Opens a validated local document in the current tab, or in a new tab.
    async Task OpenLocal(string input,bool newTab)
    {
        string url=LocalFile(input);
        if(url==null){Log(LocalHelp);return;}
        if(Locked)return;
        if(!NetworkAllowed){Log("Connect a configured VPN first.");return;}
        Page p=current;
        if(newTab||p==null){
            p=Make("");
            pages.Add(p);
            await ActivatePage(p);
            if(!pages.Contains(p)||Locked)return;
        }
        p.LocalTarget=url;
        p.HttpWarning=null;p.Fallback=null;p.UpgradeTarget=null;
        if(p.View==null){await EnsureView(p);if(p.Core!=null&&pages.Contains(p)&&!Locked)p.Core.Navigate(url);}
        else if(p.Core!=null)p.Core.Navigate(url);
        else Log("Page is starting. Try again in a moment.");
        State();ShowPage();
    }
    // Files dropped on the Project-X window. Each allowed file opens in its own tab.
    internal async Task<int> OpenDropped(IEnumerable<string> paths)
    {
        if(Locked)return 0;
        int opened=0,refused=0;
        foreach(var path in (paths??Enumerable.Empty<string>()).Take(MaxDroppedFiles)){
            if(LocalFile(path)==null){refused++;continue;}
            await OpenLocal(path,true);opened++;
        }
        if(refused>0)Log(LocalHelp);
        return opened;
    }

    // ----- Tor -----
    internal const string TorEndpoint="socks5://127.0.0.1:9050";
    // Settings > Privacy & security "Tor" switch. Off closes every Tor window and keeps new ones from opening.
    bool TorEnabled=>On("tor",true);
    internal static Browser[] TorWindows(Browser except=null)=>Application.OpenForms.OfType<Browser>()
        .Where(w=>w!=except&&!w.IsDisposed&&!w.closing&&w.route==TorEndpoint).ToArray();
    object TorState()=>new{enabled=TorEnabled,open=TorWindows().Length>0};
    static void RefreshAllStates(Browser except=null)
    {
        foreach(var w in Application.OpenForms.OfType<Browser>().ToArray())
            if(w!=except&&!w.IsDisposed&&w.ready&&!w.closing)w.State();
    }
    // The toolbar onion: opens a Tor window when none is open, otherwise closes the Tor windows.
    internal bool ToggleTor()
    {
        var open=TorWindows();
        if(open.Length>0){
            foreach(var w in open)w.Close();
            Log("Tor is off. The Tor window was closed.");
            RefreshAllStates();
            return false;
        }
        if(!TorEnabled){Log("Tor is turned off. Turn it on in Settings > Privacy & security.");return false;}
        OpenRouted(TorEndpoint);
        return true;
    }
    void OpenRouted(string proxy)
    {
        var child=new Browser(root,true,test,proxy);
        child.FormClosed+=(_,_)=>RefreshAllStates(child);
        child.Show(this);
        RefreshAllStates();
    }
    // Persists the Tor switch. Turning it off closes any open Tor window right away.
    internal void SetTor(bool on)
    {
        profile.Options["tor"]=on;
        Save();
        OptionPatch(new(){["tor"]=on});
        if(!on)foreach(var w in TorWindows())w.Close();
        Log(on?"Tor is on. Use the onion button to open a Tor window.":"Tor is off.");
        RefreshAllStates();
    }
}
