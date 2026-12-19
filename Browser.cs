using Microsoft.Win32;
using static Native;

sealed class Page
{
    public int Id;
    public string Title="New tab", Url="", Group="";
    public WebView2 View;
    public int Blocks;
    public bool Dark,HtmlFull;
    public bool? PrivateFilter;
    public long Last=Environment.TickCount64;
    public bool Pin, Sleeping, Busy, Secret;
    // Network Limiter emulation is active on this tab's DevTools session.
    public bool NetLimited;
    // Fixed when the tab is created so a later mode change never reclassifies it.
    public bool Private,Prompted,LoginForm,SavedPrompt;
    public string SaveOrigin;
    // Navigation that has started but not committed. Never shown as the address.
    public string Pending,PolicyScript,HttpScope,AllowOnce,HttpWarning,Fallback,UpgradeTarget;
    public ulong UpgradeId,DocumentEpoch;
    public int? ReaderContext;
    public string ReaderLoader;
    public readonly List<(string Site,string Description)> BlockLog=new();
    public readonly Dictionary<string,int> Counts=new();
    public string PrivatePath, AdScript;
    public long SkipClick;
    public int SkipClicks;
    // One-shot Archive.is search for this URL, filled on the next archive.is load.
    public string ArchiveQuery;
    // One-shot local document the user asked Project-X to open in this tab.
    public string LocalTarget;
    public int ArchiveTries, LoginChecks;
    public ulong PaywallEpoch=ulong.MaxValue;
    public CoreWebView2Environment PrivateEngine;
    public CoreWebView2 Core=>View?.CoreWebView2;
}
sealed partial class Browser : Form
{
    readonly string root;
    readonly bool test,incognito;
    // Mode the window started in. Mode changes always restart, so this stays authoritative.
    readonly string mode;
    string Mode=>mode;
    Guard guard=new(false);
    readonly Vault vault;
    readonly WebView2 ui=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.Black};
    readonly List<Page> pages=new();
    readonly Stack<Visit> closed=new();
    readonly List<string> events=new();
    readonly System.Windows.Forms.Timer timer=new(){Interval=1000};
    Profile profile;
    Page current;
    WebView2 web=>current?.View;
    CoreWebView2 core=>current?.Core;
    CoreWebView2Environment engine;
    CoreWebView2Profile user;
    Rectangle viewport {get;set;}
    bool overlay,ready,closing,full;
    int serial,seconds;
    nuint rules;
    string panel="",profileFile,home;
    string Opt(string name,string fallback="")=>profile.Get(name,fallback);
    bool On(string name,bool fallback=false)=>profile.Flag(name,fallback);
    int Num(string name,int fallback,int min,int max)=>profile.Number(name,fallback,min,max);
    new string Site=>Valid(current?.Url)?new Uri(current.Url).GetLeftPart(UriPartial.Authority):"";
    string Host=>Site==""?"":new Uri(Site).IdnHost;
    bool Private=>incognito || Mode=="Lockdown" || Mode=="Hardened";
    bool IsPrivate(Page p)=>p==null?Private:p.Private;
    Page Make(string url,bool secret=false)=>new(){Id=++serial,Url=url,Secret=secret,Private=secret||Private};
    static bool restartRequested;
    bool dirty;
    void SaveSoon()=>dirty=true;
    bool Locked=>guard.Locked;
    string TextAsset(string name)
    {
        using var reader=new StreamReader(typeof(Browser).Assembly.GetManifestResourceStream(name));
        return reader.ReadToEnd();
    }
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        bool testing=args.Contains("--test");
        // A clicked link (Project-X as the default browser) arrives as the first non-flag argument.
        string launch=testing?null:LaunchUrl(args);
        using var mutex=new Mutex(true,"Local\\ProjectX."+Environment.UserName+(testing?Guid.NewGuid().ToString():""),out bool primary);
        if(!primary){
            if(args.Contains("--wake-mcp"))return 23;
            // Hand the request to the running window instead of starting a second browser. The versioned request
            // carries --private, so the receiver opens a private window or refuses; it never becomes a regular tab.
            var request=LaunchRequest(launch??"",args.Contains("--private"));
            if(request!=null&&ForwardUrl(OpenPipeName(),request))return 0;
            MessageBox.Show("Project-X is already running.");return 0;
        }
        try {
            if(testing)return SelfTest();
            var initial=new Browser(null,args.Contains("--private")){launchTarget=launch};
            if(initial.Private&&args.Contains("--wake-mcp")){initial.Dispose();return 24;}
            Application.Run(initial);
            if(restartRequested){
                mutex.ReleaseMutex();
                Process.Start(new ProcessStartInfo(Environment.ProcessPath){UseShellExecute=false});
            }
            return 0;
        } catch(Exception ex){MessageBox.Show(ex.Message,"Project-X");return 1;}
    }
    static void PreparePrivateProfile(Profile data,bool routed){
        data.History.Clear();data.Downloads.Clear();data.Session.Clear();data.Recovery.Clear();data.Workspaces.Clear();
        if(!routed)return;
        data.Marks.Clear();data.Tiles.Clear();data.Folders=new(){"Favorites"};data.Folder="Favorites";
    }
    void OpenWindow(bool privacy,string address)
    {
        // Secondary windows are normal user windows. Only the self-test runs in test mode.
        var child=new Browser(root,privacy||Private,test,route){container=container};
        if(!child.incognito)child.profile=profile;
        if(Valid(address))child.pages.Add(child.Make(address));
        child.Show(this);
    }
    public Browser(string testPath=null,bool privateWindow=false)
        :this(testPath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Project-X"),privateWindow,testPath!=null){}
    Browser(string path,bool privateWindow,bool testing,string proxy="")
    {
        test=testing;
        route=proxy;
        incognito=privateWindow||route!="";
        root=path;
        Directory.CreateDirectory(root);
        profileFile=Path.Combine(root,"profile.px");
        profile=Storage.Read<Profile>(profileFile);
        profile.Recovery??=new();profile.Session??=new();profile.PendingCleanup??=new();
        if(incognito)PreparePrivateProfile(profile,route!="");
        mode=profile.Get("mode","Standard");
        vault=new Vault(Path.Combine(root,"vault.px"));
        guard.Start();
        _=guard.ProbeAsync();
        Text="Project-X";
        Icon=new Icon(typeof(Browser).Assembly.GetManifestResourceStream("project.ico"));
        BackColor=Color.Black;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        MinimumSize=new Size(Math.Min(860,area.Width),Math.Min(520,area.Height));
        Size=new Size(1360,870);
        StartPosition=FormStartPosition.CenterScreen;
        FormBorderStyle=Opt("frame")=="Classic"?FormBorderStyle.Sizable:FormBorderStyle.None;
        if(!test){
            StartPosition=FormStartPosition.Manual;
            Bounds=new Rectangle(area.Left+(area.Width-Math.Min(1360,area.Width))/2,area.Top+(area.Height-Math.Min(870,area.Height))/2,Math.Min(1360,area.Width),Math.Min(870,area.Height));
            MaximizedBounds=WorkBounds(Screen.FromPoint(Cursor.Position));
            WindowState=FormWindowState.Maximized;
        }
        Resize+=(_,_)=>{if(full&&ready&&!closing)ShowPage();if(ready && !closing)Send(new{kind="fit",square=WindowState==FormWindowState.Maximized});ApplyCorners();PlaceOverlay();};
        HandleCreated+=(_,_)=>ApplyCorners();
        LocationChanged+=(_,_)=>{
            if(!full && WindowState==FormWindowState.Normal)MaximizedBounds=WorkBounds(Screen.FromControl(this));
            PlaceOverlay();
        };
        Controls.Add(ui);
        ui.CreationProperties=new(){UserDataFolder=Path.Combine(root,"Surface"),IsInPrivateModeEnabled=true};
        Shown+=async (_,_)=>{
            try {await Initialize();}
            catch(Exception e){Fail(e);}
        };
        timer.Tick+=async (_,_)=>{
            try {await Tick();} catch(Exception e){Fail(e);}
        };
        SystemEvents.SessionSwitch+=SessionChanged;
        System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged+=NetworkChanged;
        FormClosing+=OnClose;
        FormClosed+=(_,_)=>{
            SystemEvents.SessionSwitch-=SessionChanged;
            System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged-=NetworkChanged;
            StopSpeech();StopSync();StopOpenPipe();ClearCopied();timer.Dispose();guard.Dispose();vault.Dispose();
            if(Owner==null)monitor?.Dispose();
            CloseAssistant();CloseTranscript();StopJobs();DisposeWave4();
        };
    }
    static Rectangle WorkBounds(Screen screen)
    {
        var area=screen.WorkingArea;
        return new Rectangle(area.Left-screen.Bounds.Left,area.Top-screen.Bounds.Top,area.Width,area.Height);
    }
    void SessionChanged(object sender,SessionSwitchEventArgs e)
    {
        if(e.Reason==SessionSwitchReason.SessionLock && !IsDisposed)
            BeginInvoke(()=>LockSession("Windows locked"));
    }
    void NetworkChanged(object sender,EventArgs e)
    {
        // Re-check the VPN as soon as Windows reports an adapter change instead of waiting for the timer.
        if(test || closing || IsDisposed || !IsHandleCreated)return;
        try{BeginInvoke(async ()=>{try{if(ready && !closing)await RefreshVpn();}catch(Exception ex){Fail(ex);}});}
        catch(InvalidOperationException){}
    }
    async Task CloseChildren()
    {
        var children=OwnedForms.OfType<Browser>().Where(b=>!b.IsDisposed).ToArray();
        foreach(var child in children){child.Close();}
        for(int i=0;i<200 && children.Any(b=>!b.IsDisposed);i++)await Task.Delay(50);
    }
    async void OnClose(object sender,FormClosingEventArgs e)
    {
        if(closing)return;
        e.Cancel=true;
        if(!Enabled)return;
        Enabled=false;closingWindow=true;
        ReturnPlayer();
        timer.Stop();
        try {
            SaveRecovery();
            // Changes that cannot be written are never dropped silently: the user decides whether to close anyway.
            if(!Locked && dirty && !SaveBeforeClose()){Enabled=true;closingWindow=false;timer.Start();return;}
            if(syncKey!=null)await FinishSync();
            await CloseChildren();
            foreach(var t in pages.ToArray()){await ForgetSite(t,t.Url);}
            if(!Locked && dirty)Save();
            await Task.WhenAll(pages.Where(IsPrivate).ToArray().Select(DisposePrivate));
            if(ExitCleanup(On("clearExit"),Owner==null,Private)){
                // A locked exit cannot clear site data and a container can fail. Both stay pending in the profile and
                // are retried at the next start before any page loads (decisions in project_x_core, src/persist.rs).
                var all=Containers.Prepend("").ToList();
                var failed=Locked?all:await ClearProfiles(ExitKinds,DateTime.UnixEpoch,DateTime.UtcNow);
                profile.PendingCleanup=CleanupPending(profile.PendingCleanup,Locked?new List<string>():all,failed);
                profile.History.Clear();profile.Session.Clear();profile.Recovery.Clear();Save();
            }
        } catch(Exception ex){Fail(ex);}
        closing=true;
        BeginInvoke(Close);
    }
    const CoreWebView2BrowsingDataKinds ExitKinds=CoreWebView2BrowsingDataKinds.AllSite|CoreWebView2BrowsingDataKinds.DiskCache|CoreWebView2BrowsingDataKinds.BrowsingHistory;
    bool SaveBeforeClose(){
        try{Save();return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            return Confirm("Project-X could not save your latest changes ("+ex.Message+"). Close anyway and lose them?");
        }
    }
    // Clear-on-exit work left over from a locked or failed exit runs before this profile loads any page.
    internal async Task<List<string>> RetryCleanup(){
        var pending=(profile.PendingCleanup??new()).ToList();
        if(pending.Count==0||Locked)return pending;
        var failed=await ClearProfiles(ExitKinds,DateTime.UnixEpoch,DateTime.UtcNow,pending);
        profile.PendingCleanup=CleanupPending(pending,pending,failed);
        dirty=true;
        if(profile.PendingCleanup.Count>0)Log("Site data from an earlier exit could not be cleared in "+string.Join(", ",profile.PendingCleanup.Select(n=>n==""?"Main":n))+". Project-X will try again next start.");
        return profile.PendingCleanup;
    }
    async Task Initialize()
    {
        await ui.EnsureCoreWebView2Async();
        var shell=ui.CoreWebView2;
        shell.Settings.AreHostObjectsAllowed=false;
        shell.Settings.AreDefaultContextMenusEnabled=true;
        shell.ContextMenuRequested+=(_,e)=>{
            if(!e.ContextMenuTarget.IsEditable){e.Handled=true;return;}
            // Keep the native text editor commands without browser actions in the trusted shell.
            for(int i=e.MenuItems.Count-1;i>=0;i--)
                if(e.MenuItems[i].Name is not ("undo" or "redo" or "cut" or "copy" or "paste" or "pasteAndMatchStyle" or "selectAll" or "delete"))
                    e.MenuItems.RemoveAt(i);
            if(e.MenuItems.Count==0)e.Handled=true;
        };
        shell.Settings.AreDevToolsEnabled=false;
        shell.Settings.IsGeneralAutofillEnabled=false;
        shell.Settings.IsPasswordAutosaveEnabled=false;
        shell.Settings.IsZoomControlEnabled=false;
        shell.Settings.AreBrowserAcceleratorKeysEnabled=false;
        ui.KeyDown+=(_,e)=>{
            if(bindings.TryGetValue(e.KeyData,out var action)&&action=="fullscreen"&&Shortcut(e.KeyData))e.Handled=true;
        };
        shell.NavigationStarting+=(_,e)=>{
            if(test)Console.WriteLine("Surface navigation "+e.Uri[..Math.Min(60,e.Uri.Length)]);
            e.Cancel=ready || (e.Uri!="about:blank" && !e.Uri.StartsWith("data:text/html"));
        };
        if(test)shell.NavigationCompleted+=async (_,e)=>{
            Console.WriteLine("Surface status "+e.WebErrorStatus+" "+await shell.ExecuteScriptAsync("JSON.stringify([document.URL.slice(0,40),typeof sync,typeof window.chrome.webview,document.body?.innerText.slice(0,60),window.uiError])"));
        };
        shell.NewWindowRequested+=(_,e)=>e.Handled=true;
        shell.DownloadStarting+=(_,e)=>e.Cancel=true;
        shell.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
        shell.WebMessageReceived+=async (_,e)=>{
            if(test && !ready)Console.WriteLine("Message from "+e.Source[..Math.Min(55,e.Source.Length)]);
            if(e.Source!="about:blank" || closing)return;
            try {
                var msg=JsonNode.Parse(e.WebMessageAsJson).AsObject();
                if(msg["cmd"]?.ToString()=="ready"){
                    if(ready)return;
                    ready=true;await Startup();return;
                }
                // Files dropped on the Project-X window arrive with their paths as WebView2 file objects.
                if(ready&&msg["cmd"]?.ToString()=="dropFiles"){
                    await OpenDropped((e.AdditionalObjects?.OfType<CoreWebView2File>()??Enumerable.Empty<CoreWebView2File>()).Select(f=>f.Path).ToArray());
                    return;
                }
                if(ready)await Command(msg);
            } catch(Exception ex){Fail(ex);}
        };
        home=TextAsset("shell.html").Replace("/*HINTS*/",ShellData()+TextAsset("hints.js")).Replace("/*FEATURES*/",TextAsset("features.js")).Replace("/*SIDEBAR*/",TextAsset("sidebar.js"));
        shell.NavigateToString(home);
    }
    async Task Startup()
    {
        var keep=Num("keepDays",0,0,3650);
        // Pruned visits must reach the disk even if nothing else changes this session.
        if(keep>0&&profile.History.RemoveAll(x=>x.When<DateTime.UtcNow.AddDays(-keep))>0)dirty=true;
        CleanTransient();
        foreach(var name in profile.Themes.Keys.ToArray())profile.Themes[name]=ThemeValues(profile.Themes[name]);
        MigrateLighting(profile.Options);
        foreach(var key in profile.Permissions.Keys.ToArray()){
            string fixedKey=NormalizePermissionKey(key);
            if(fixedKey!=key){profile.Permissions.TryAdd(fixedKey,profile.Permissions[key]);profile.Permissions.Remove(key);dirty=true;}
        }
        LoadLists();ConfigureFilters();
        ApplyAppearance();
        Send(new {kind="init",engines=Engines.Keys,options=profile.Options,themes=profile.Themes});
        SendTiles();LoadWallpaper();
        if(pendingRestore!=null){var window=pendingRestore;pendingRestore=null;await LoadTabsAsync(window);}
        if(Locked){State();return;}
        try {Watch();} catch {monitor.Alert("Decoy or incident history integrity check failed");return;}
        if(Locked)return;
        timer.Start();
        if(Owner==null&&!incognito&&profile.PendingCleanup is {Count:>0})await RetryCleanup();
        if(Owner==null&&CanRecover(incognito,Mode)&&On("restore")&&profile.Recovery.Count>0){
            var restored=SafeWindows(profile.Recovery);
            var main=MainWindow(restored);
            if(main!=null)await LoadTabsAsync(main);
            foreach(var w in restored)SpawnWindow(w);
        }else if(Owner==null && profile.Session.Count>0 && On("restore") && !Private){
            int added=0,batch=Math.Max(1,RestoreBatch);
            foreach(string url in profile.Session.Where(Valid)){
                var restored=Make(url);restored.Title=new Uri(url).Host;pages.Add(restored);
                if(++added%batch==0)await Task.Yield();
            }
        }
        if(Valid(launchTarget)&&NetworkAllowed){var linked=Make(launchTarget);pages.Add(linked);restoreActive=linked;}
        string localLaunch=LocalUrl(launchTarget)?launchTarget:null;
        launchTarget=null;
        if(pages.Count==0)pages.Add(Make(Valid(Opt("home"))?Opt("home"):""));
        await ActivatePage(restoreActive??pages[0]);restoreActive=null;
        if(localLaunch!=null)await OpenLocal(localLaunch,true);
        if(Owner==null&&!test)StartOpenPipe(OpenPipeName());
        if(!test){_=RefreshVpn();_=RefreshLists();}
        if(Owner==null&&!Private&&Path.GetFileName(Environment.ProcessPath).Equals("Project-X.exe",StringComparison.OrdinalIgnoreCase))StartMcp();
        events.Add(DateTime.Now.ToString("T")+"   Project-X started");
    }
    void ConfigureFilters(){
        var source=Windows().FirstOrDefault(w=>!w.incognito&&w.Owner==null)??this;
        var count=configure(source.Opt("domains")+"\n"+string.Join('\n',filterCache.Lists.Values),string.Join('\n',source.profile.Exceptions));
        rules=count;
        foreach(var w in Windows().ToArray()){w.rules=count;if(w!=this){w.State();w.SendPrivacy();}}
    }
    // The profile stays dirty until the write succeeds. A failed write is retried with backoff (project_x_core).
    internal int saveFailures;
    long saveRetryAt;
    void Save(){
        if(incognito){dirty=false;return;}
        try{Storage.Write(profileFile,profile);}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            dirty=true;saveFailures++;saveRetryAt=Environment.TickCount64+SaveBackoffMs(saveFailures);
            throw;
        }
        dirty=false;saveFailures=0;saveRetryAt=0;
    }
    // Timer save. Returns true when the profile was written.
    internal bool SaveTick(long seconds){
        if(!SaveDue(dirty,Locked,saveFailures,Environment.TickCount64,saveRetryAt,seconds))return false;
        try{Save();return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){
            if(saveFailures==1)Log("Your profile could not be saved ("+ex.Message+"). Project-X will keep retrying.");
            return false;
        }
    }
    // Bookmarks are only resent to the interface after they change.
    static int marksRevision=1;
    int marksSent;
    // Legacy MidiSystemExclusive decisions migrate to the current name (project_x_core).
    static string NormalizePermissionKey(string key)=>PermissionKey(key);
    void Send(object payload)
    {
        if(ready && !ui.IsDisposed && !closing)
            ui.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload,Storage.Json));
    }
    void Log(string text)
    {
        events.Insert(0,DateTime.Now.ToString("T")+"   "+text);
        if(events.Count>100)events.RemoveAt(events.Count-1);
        Send(new{kind="notice",text});
    }
    string error;
    void Fail(Exception ex)
    {
        error=ex.ToString();
        if(test){Console.Error.WriteLine(error);return;}
        string text=ex is InvalidDataException?ex.Message:ex is CryptographicException?"Unable to unlock or verify protected data.":"Action unavailable. Check the selected item or runtime.";
        if(ready)Log(text);else MessageBox.Show(ex.Message,"Project-X startup");
    }
    void State()
    {
        bool marks=marksSent!=marksRevision;
        if(ready && !closing)marksSent=marksRevision;
        Send(new{kind="state",tabs=pages.Select(p=>new {p.Id,p.Title,p.Url,p.Group,p.Pin,secret=IsPrivate(p),p.Sleeping,p.Blocks,
            mute=p.Core?.IsMuted??false,audio=p.Core?.IsDocumentPlayingAudio??false}),
            active=current?.Id,route,tor=TorState(),container,syncing=syncKey!=null,pendingSync,back=core?.CanGoBack??false,forward=core?.CanGoForward??false,
            locked=Locked,readListener=monitor?.Listening==true,privateMode=IsPrivate(current),systemRadius=OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)?8:0,square=WindowState==FormWindowState.Maximized,blocked=pages.Sum(p=>p.Blocks),rules=(int)rules,site=Site,
            ramMb,filter=current?.PrivateFilter??On("filter",true),except=current?.PrivateFilter==null&&profile.Exceptions.Contains(AdHost),adHost=AdHost,vpn=vpnName,hardware=guard.Hardware,
            vaultOpen=vault.Open,hasVault=vault.Exists,
            marks=marks?profile.Marks:null,folder=profile.Folder,folders=marks?profile.Folders:null,full});
    }
    void ShowPage()
    {
        foreach(var page in pages){
            if(page.View==null || page==media)continue;
            bool visible=!Locked && !overlay && current==page && page.Url!="" && viewport.Width>0;
            if(visible){page.View.Bounds=full?ClientRectangle:viewport;page.View.BringToFront();RoundView(page.View,!full);}
            page.View.Visible=visible;
        }
    }
    async Task NewPage(string url="",bool secret=false)
    {
        if(url!="" && !Valid(url))return;
        var page=Make(url,secret);
        pages.Add(page);
        await ActivatePage(page);
    }
    async Task ActivatePage(Page page)
    {
        if(!pages.Contains(page) || Locked)return;
        if(page==media)ReturnPlayer();
        if(page!=current){
            if(current!=null)current.Last=Environment.TickCount64;
            CloseTranscript();guard.Clear();current=page;
        }
        if(page.Sleeping){page.Core?.Resume();page.Sleeping=false;}
        NormalMemory(page);
        State();ShowPage();SyncPageFullscreen();
        if(page.View==null && page.Url!="")await EnsureView(page);
        if(current==page && !overlay && page.Url!=""){web?.Focus();if(!page.Prompted)await CheckLogin(page);}
    }
    async Task ClosePage(Page p)
    {
        if(p==null || !pages.Contains(p))return;
        if(p==media)ReturnPlayer();
        int index=pages.IndexOf(p);
        if(p==current)CloseTranscript();
        if(!IsPrivate(p) && Valid(p.Url))closed.Push(new(p.Url,p.Title,DateTime.UtcNow));
        if(sourceViewer?.Tag==p)sourceViewer.Close();
        pages.Remove(p);await ForgetSite(p,p.Url);if(IsPrivate(p))_ = DisposePrivate(p);else p.View?.Dispose();
        if(p==current){
            current=null;
            if(pages.Count==0)await NewPage();
            else await ActivatePage(pages[Math.Min(index,pages.Count-1)]);
        }
        State();SyncPageFullscreen();
    }
    Task<CoreWebView2Environment> creating;
    async Task EnsureView(Page p)
    {
        if(p.View!=null)return;
        var view=new WebView2 {Visible=false,DefaultBackgroundColor=Color.FromArgb(15,17,17)};
        p.View=view;
        Controls.Add(view);
        try {
            var settings=WebOptions(IsPrivate(p));
            CoreWebView2Environment env;
            if(IsPrivate(p)){
                p.PrivatePath=Path.Combine(root,"Transient",Guid.NewGuid().ToString("N"));
                env=p.PrivateEngine=await CoreWebView2Environment.CreateAsync(null,p.PrivatePath,settings);
                string path=p.PrivatePath;
                env.BrowserProcessExited+=(_,_)=>RemoveTransient(path);
            }else{
                creating??=CoreWebView2Environment.CreateAsync(null,ContainerPath(root,container),settings);
                env=engine=await creating;
            }
            if(view.IsDisposed || Locked)return;
            var config=env.CreateCoreWebView2ControllerOptions();
            config.IsInPrivateModeEnabled=IsPrivate(p);
            await view.EnsureCoreWebView2Async(env,config);
            if(view.IsDisposed || Locked)return;
            if(IsPrivate(p))await PreparePrivate(p.Core);
            else user=p.Core.Profile;
            if(view.IsDisposed || Locked)return;
            await RegisterAdScript(p);
            if(view.IsDisposed||Locked)return;
            await MediaPolicy(p);Setup(p);
            if(p.Dark)await SetDark(p,true);
            else await ApplyDark(p,true);
            await ApplyNet(p);
            if(Valid(p.Url))p.Core.Navigate(p.Url);
            ShowPage();
        } catch {
            view.Dispose();p.View=null;
            if(creating?.IsFaulted==true)creating=null;
            if(!Locked && pages.Contains(p))throw;
        }
    }
    static readonly Dictionary<string,string> Engines=new(StringComparer.OrdinalIgnoreCase){
        ["DuckDuckGo"]="https://duckduckgo.com/?q=%s",
        ["Bing"]="https://www.bing.com/search?q=%s",
        ["Google"]="https://www.google.com/search?q=%s",
        ["Brave Search"]="https://search.brave.com/search?q=%s",
        ["Startpage"]="https://www.startpage.com/sp/search?query=%s",
        ["Ecosia"]="https://www.ecosia.org/search?q=%s",
        ["Yahoo"]="https://search.yahoo.com/search?p=%s",
        ["Qwant"]="https://www.qwant.com/?q=%s",
        ["Mojeek"]="https://www.mojeek.com/search?q=%s"
    };
    static string SearchUrl(JsonObject options,string query)
    {
        var name=options["search"]?.ToString()??"DuckDuckGo";
        var templates=new Dictionary<string,string>(Engines,StringComparer.OrdinalIgnoreCase);
        if(options["customEngines"] is JsonArray list)foreach(var entry in list){
            string label=entry?["name"]?.ToString()?.Trim()??"", url=entry?["url"]?.ToString()??"";
            if(label.Length==0 || !TextOk(label,60) || !templates.TryAdd(label,url))
                throw new InvalidDataException("Choose a unique search engine name.");
            // Template rules (HTTPS, one %s after the host) are in project_x_core; the URI parser has the last word.
            if(!SearchTemplateOk(url) || !Valid(url.Replace("%s","test")))
                throw new InvalidDataException("Use an HTTPS search URL with one %s after the domain.");
        }
        if(!templates.TryGetValue(name,out var template))throw new InvalidDataException("Choose a search engine.");
        return SearchAddress(template,query);
    }
    async Task Open(string value)
    {
        if(current==null || Locked)return;
        string url=value.Trim();
        if(url.Length==0){await NewPage();return;}
        // A path or file:/// address typed or pasted by the user opens a local document.
        if(LooksLocal(url)){
            if(LocalFile(url)==null)throw new InvalidDataException(LocalHelp);
            await OpenLocal(url,false);return;
        }
        if(!url.Contains("://")){
            if(url.Contains('.') && !url.Any(char.IsWhiteSpace))url="http://"+url;
            else url=SearchUrl(profile.Options,url);
        }
        string insecure=Http(url)?new Uri(url).AbsoluteUri:null;
        if(insecure!=null)url=Upgrade(insecure);
        if(!Valid(url))throw new InvalidDataException("Use an HTTPS site or a search term.");
        if(!NetworkAllowed)throw new InvalidDataException("Connect a configured VPN first.");
        if(On("clean",true)){
            url=Clean(url);
            if(insecure!=null){
                var original=new UriBuilder(insecure);
                var cleaned=new Uri(url);
                original.Query=cleaned.Query.TrimStart('?');insecure=original.Uri.AbsoluteUri;
            }
        }
        var p=current;
        p.HttpWarning=null;p.Fallback=insecure;p.UpgradeTarget=insecure==null?null:new Uri(url).AbsoluteUri;
        if(p.View==null){await EnsureView(p);if(p.Core!=null&&pages.Contains(p)&&!Locked)p.Core.Navigate(url);}
        else if(p.Core!=null)p.Core.Navigate(url);
        else Log("Page is starting. Try again in a moment.");
        State();ShowPage();
    }
    // Ad-layer host and path rules (YouTube, streaming/audio, social feeds and ad endpoints) are in project_x_core (src/adrules.rs).
    static bool YouTube(string host)=>YouTubeHost(host);
    static bool YouTubeAd(Uri uri)=>YouTubeAdPath(uri.IdnHost,uri.AbsolutePath);
    static bool MediaAdHost(string host)=>MediaAdSite(host);
    static bool SocialAdHost(string host)=>SocialAdSite(host);
    static bool AdSkipHost(string host)=>AdSkipSite(host);
    static bool MediaAd(Uri uri)=>MediaAdRequest(uri.Scheme,uri.IdnHost,uri.AbsolutePath);
    // Some skip buttons ignore script-made clicks. youtube.js and media-ads.js report where the button is and the host
    // replays it as real input. Only an active, ad-blocked YouTube or supported media tab may ask, and only inside its own viewport.
    bool SkipClickAllowed(Page p,string source,double x,double y)
    {
        if(Locked||closing||overlay||Mode=="Lockdown"||p==null||p!=current||!pages.Contains(p)||p.Core==null||p.View==null||!p.View.Visible||p.View.Width<=0||p.View.Height<=0)return false;
        if(!Uri.TryCreate(source,UriKind.Absolute,out var from)||from.Scheme!=Uri.UriSchemeHttps||!SkipHost(from.IdnHost))return false;
        if(!Uri.TryCreate(p.Url,UriKind.Absolute,out var tab)||tab.Scheme!=Uri.UriSchemeHttps||!SkipHost(tab.IdnHost)||!Filtering(p,tab.IdnHost))return false;
        // The message must come from the site the tab is showing.
        if(!from.IdnHost.Equals(tab.IdnHost,StringComparison.OrdinalIgnoreCase))return false;
        if(!double.IsFinite(x)||!double.IsFinite(y)||x<0||y<0)return false;
        // The page measures in CSS pixels; the control is in device pixels.
        double scale=Math.Max(0.1,p.View.DeviceDpi/96.0*p.View.ZoomFactor);
        if(x>p.View.Width/scale||y>p.View.Height/scale)return false;
        return Environment.TickCount64-p.SkipClick>=400;
    }
    async Task TrustedClick(Page p,CoreWebView2 c,double x,double y)
    {
        try{
            foreach(var (type,buttons,count) in new[]{("mouseMoved",0,0),("mousePressed",1,1),("mouseReleased",0,1)}){
                if(Locked||closing||current!=p||!pages.Contains(p)||p.Core!=c)return;
                await c.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent",
                    JsonSerializer.Serialize(new{type,x,y,button=type=="mouseMoved"?"none":"left",buttons,clickCount=count}));
            }
            p.SkipClicks++;
        }catch(Exception ex) when(ex is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException){}
    }
    void PageMessage(Page p,CoreWebView2 c,CoreWebView2WebMessageReceivedEventArgs e)
    {
        try{
            if(p.Core!=c)return;
            using var doc=JsonDocument.Parse(e.WebMessageAsJson);
            var r=doc.RootElement;
            if(r.ValueKind!=JsonValueKind.Object||!r.TryGetProperty("type",out var type)||type.ValueKind!=JsonValueKind.String||type.GetString() is not ("px-yt-skip" or "px-ad-skip")||
               !r.TryGetProperty("x",out var xe)||xe.ValueKind!=JsonValueKind.Number||!r.TryGetProperty("y",out var ye)||ye.ValueKind!=JsonValueKind.Number)return;
            double x=xe.GetDouble(),y=ye.GetDouble();
            if(!SkipClickAllowed(p,e.Source,x,y))return;
            p.SkipClick=Environment.TickCount64;
            _=TrustedClick(p,c,x,y);
        }catch(Exception ex) when(ex is JsonException or InvalidOperationException or ArgumentException){}
    }
    string AdHost=>Http(current?.Url??"")?new Uri(current.Url).IdnHost:Host;
    bool Filtering(Page p,string site)=>p.PrivateFilter??(On("filter",true)&&!profile.Exceptions.Contains(site));
    async Task RegisterAdScript(Page p)
    {
        if(p.Core==null)return;
        if(p.AdScript!=null){p.Core.RemoveScriptToExecuteOnDocumentCreated(p.AdScript);p.AdScript=null;}
        // Each ad layer also has its own switch in Settings > Extensions.
        if((p.PrivateFilter??On("filter",true))&&Mode!="Lockdown"&&AdScriptSource(p) is string script)
            p.AdScript=await p.Core.AddScriptToExecuteOnDocumentCreatedAsync(script);
    }
    async Task RefreshAdScripts()
    {
        foreach(var page in pages.ToArray()){
            if(!pages.Contains(page)||page.Core==null)continue;
            try{await RegisterAdScript(page);}catch(InvalidOperationException) when(!pages.Contains(page)){}
        }
    }
    static async Task SetDark(Page p,bool enabled)
    {
        var c=p.Core;
        await c.CallDevToolsProtocolMethodAsync("Emulation.setAutoDarkModeOverride",JsonSerializer.Serialize(new{enabled}));
        if(p.Core==c)p.Dark=enabled;
    }
    static async Task<string> ReadSource(CoreWebView2 c)
    {
        await c.CallDevToolsProtocolMethodAsync("Page.enable","{}");
        var tree=JsonNode.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getResourceTree","{}"));
        var frame=tree["frameTree"]["frame"];
        string args=JsonSerializer.Serialize(new{frameId=frame["id"].ToString(),url=frame["url"].ToString()});
        JsonNode resource;
        try{resource=JsonNode.Parse(await c.CallDevToolsProtocolMethodAsync("Page.getResourceContent",args));}
        catch(ArgumentException){
            // Chromium can discard the response body, especially for synthetic documents.
            var doc=JsonNode.Parse(await c.CallDevToolsProtocolMethodAsync("DOM.getDocument","{\"depth\":0}"));
            string request=JsonSerializer.Serialize(new{nodeId=doc["root"]["nodeId"].GetValue<int>()});
            var html=JsonNode.Parse(await c.CallDevToolsProtocolMethodAsync("DOM.getOuterHTML",request));
            return "<!-- Original response unavailable. Showing current document markup. -->\r\n"+html["outerHTML"];
        }
        if(resource["base64Encoded"]?.GetValue<bool>()==true)throw new InvalidDataException("This document has no text source.");
        return resource["content"].ToString();
    }
    Form sourceViewer;
    async Task ShowSource(Page p)
    {
        var epoch=p.DocumentEpoch;
        var c=p.Core;
        string text=await ReadSource(c);
        if(Locked||closing||current!=p||!pages.Contains(p)||p.Core!=c||p.DocumentEpoch!=epoch)return;
        sourceViewer?.Close();
        var viewer=new Form{Tag=p,Text="Page source - "+p.Url,Size=new Size(950,680),StartPosition=FormStartPosition.CenterParent};
        viewer.Controls.Add(new TextBox{Multiline=true,ReadOnly=true,WordWrap=false,ScrollBars=ScrollBars.Both,
            Dock=DockStyle.Fill,Font=new Font(FontFamily.GenericMonospace,10),BackColor=Color.FromArgb(18,22,22),ForeColor=Color.White,Text=text});
        viewer.FormClosed+=(_,_)=>sourceViewer=null;
        sourceViewer=viewer;
        viewer.Show(this);
    }
    void PageMenu(Page p,CoreWebView2ContextMenuRequestedEventArgs e)
    {
        var c=p.Core;
        var epoch=p.DocumentEpoch;
        void Add(string label,Func<Task> run)
        {
            var item=c.Environment.CreateContextMenuItem(label,null,CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected+=(_,_)=>BeginInvoke(async ()=>{
                if(Locked||closing||current!=p||!pages.Contains(p)||p.Core!=c||p.DocumentEpoch!=epoch)return;
                try{await run();}catch(Exception ex){Fail(ex);}
            });
            e.MenuItems.Add(item);
        }
        // Keep Chromium's native selection and editable-field commands.
        e.MenuItems.Add(c.Environment.CreateContextMenuItem("",null,CoreWebView2ContextMenuItemKind.Separator));
        Add("View Page Source",()=>ShowSource(p));
        if(Valid(p.Url)&&Mode!="Lockdown")Add("Open in Archive.is",()=>OpenArchive(p.Url));
        Add(p.Dark?"Disable Dark Mode":"Enable Dark Mode",()=>SetDark(p,!p.Dark));
    }
    void Setup(Page p)
    {
        var c=p.Core;
        c.Settings.AreDefaultContextMenusEnabled=true;
        c.ContextMenuRequested+=(_,e)=>PageMenu(p,e);
        c.Settings.AreHostObjectsAllowed=false;
        // Pages get no host channel. Only an ad-blocked YouTube or supported media navigation turns it on (see NavigationStarting).
        c.Settings.IsWebMessageEnabled=false;
        c.WebMessageReceived+=(_,e)=>PageMessage(p,c,e);
        c.Settings.AreDevToolsEnabled=false;
        c.Settings.IsPasswordAutosaveEnabled=false;
        c.Settings.IsGeneralAutofillEnabled=false;
        c.Settings.AreBrowserAcceleratorKeysEnabled=false;
        c.Settings.IsScriptEnabled=Mode!="Lockdown";
        c.Profile.PreferredTrackingPreventionLevel=CoreWebView2TrackingPreventionLevel.Strict;
        p.View.ZoomFactor=Num("zoom",100,50,250)/100.0;
        c.LaunchingExternalUriScheme+=(_,e)=>e.Cancel=true;
        c.ServerCertificateErrorDetected+=(_,e)=>e.Action=CoreWebView2ServerCertificateErrorAction.Cancel;
        c.NewWindowRequested+=(_,e)=>{
            e.Handled=true;
            if(e.IsUserInitiated&&Http(e.Uri))BeginInvoke(async ()=>{try{await NewPage("",IsPrivate(p));await Open(e.Uri);}catch(Exception ex){Fail(ex);}});
            else if(e.IsUserInitiated && Valid(e.Uri))BeginInvoke(async ()=>{try{await NewPage(e.Uri,IsPrivate(p));}catch(Exception ex){Fail(ex);}});
        };
        c.PermissionRequested+=(_,e)=>{
            string key=Valid(e.Uri)?NormalizePermissionKey(new Uri(e.Uri).GetLeftPart(UriPartial.Authority)+" • "+e.PermissionKind):"";
            var policy=permissions(Mode switch{"Lockdown"=>2u,"Hardened"=>1u,_=>0u},0,On("requireVpn")?1u:0u,NetworkAllowed?1u:0u);
            // Hardened tabs use a private profile but may still use decisions saved in Standard mode.
            bool eligible=!IsPrivate(p) || (Mode=="Hardened" && !p.Secret && !incognito);
            e.SavesInProfile=false;
            e.State=CoreWebView2PermissionState.Deny;
            if(!eligible || key=="" || p!=current || overlay || policy<2 || !e.IsUserInitiated)return;
            if(profile.Permissions.TryGetValue(key,out var action)){
                e.State=action=="Allow"?CoreWebView2PermissionState.Allow:CoreWebView2PermissionState.Deny;
                return;
            }
            if(policy!=3)return;
            var deferral=e.GetDeferral();
            BeginInvoke(()=>{
                try{
                    bool allow=!closing && !Locked && p==current && pages.Contains(p) && Confirm("Allow once?\n"+key);
                    e.State=allow?CoreWebView2PermissionState.Allow:CoreWebView2PermissionState.Deny;
                }catch(Exception ex){Fail(ex);}
                finally{deferral.Complete();}
            });
        };
        // All request sources, including service and shared workers, pass the VPN check and the blocklist.
        c.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All,CoreWebView2WebResourceRequestSourceKinds.All);
        c.WebResourceRequested+=(_,e)=>{
            if(!Uri.TryCreate(e.Request.Uri,UriKind.Absolute,out var u))return;
            if(IsPrivate(p)){
                e.Request.Headers.RemoveHeader("Cookie");
                e.Request.Headers.SetHeader("Cache-Control","no-store");
            }
            string site=(Valid(p.Url)||Http(p.Url))?new Uri(p.Url).IdnHost:"";
            // A new top-level document is judged as its own site, not as the page that is still displayed.
            if(e.ResourceContext==CoreWebView2WebResourceContext.Document && p.Pending!=null && e.Request.Uri==p.Pending)site=u.IdnHost;
            bool deny=!NetworkAllowed || (Filtering(p,site) &&
                (blocked(u.IdnHost,p.PrivateFilter==true?"":site)!=0 || AdRequest(u)));
            if(deny){
                e.Response=c.Environment.CreateWebResourceResponse(null,403,"Blocked","Content-Length: 0");
                p.Blocks++;RecordBlock(p,site,u,!NetworkAllowed?"VPN":e.ResourceContext.ToString());
            }
        };
        c.NavigationStarting+=(_,e)=>{
            if(!NetworkAllowed || Locked){p.AllowOnce=null;p.LocalTarget=null;e.Cancel=true;return;}
            // file:// only for documents the user opened through Project-X. Links, scripts and redirects
            // from web pages are refused. Local tabs get no web message channel.
            if(FileScheme(e.Uri)){
                string expected=p.LocalTarget;p.LocalTarget=null;
                bool history=e.NavigationKind is CoreWebView2NavigationKind.BackOrForward or CoreWebView2NavigationKind.Reload;
                if(Mode=="Lockdown"||!LocalNavigation(p.Url,expected,e.Uri,e.IsUserInitiated,e.IsRedirected,history)){
                    e.Cancel=true;
                    if(Valid(p.Url)||Http(p.Url))Log("Blocked a web page from opening a local file. Drop the file on the tab strip or paste its path into the address bar.");
                    return;
                }
                c.Settings.IsWebMessageEnabled=false;
                p.AllowOnce=null;p.HttpWarning=null;p.HttpScope=null;p.Fallback=null;p.UpgradeTarget=null;
                PagePolicy(p,e.Uri);
                p.Prompted=false;p.LoginForm=false;p.SavedPrompt=false;p.LoginChecks=0;
                if(p==media)ReturnPlayer();
                if(p==current){CloseTranscript();guard.Clear();}
                p.Busy=true;p.DocumentEpoch++;p.Pending=e.Uri;
                State();return;
            }
            p.LocalTarget=null;
            if(!Http(e.Uri)||Mode=="Lockdown")p.HttpScope=null;
            if(Http(e.Uri)&&p.AllowOnce==e.Uri&&!e.IsRedirected&&Mode!="Lockdown")p.HttpScope=HttpOrigin(e.Uri);
            bool once=ContinueHttp(p.HttpScope,e.Uri);
            if(!once)p.HttpScope=null;
            p.AllowOnce=null;p.HttpWarning=null;
            if(Http(e.Uri)&&!once){
                e.Cancel=true;
                if(e.IsRedirected||e.RequestHeaders.Contains("Content-Type")){Log("Blocked insecure redirect or form submission.");return;}
                p.Fallback=e.Uri;p.UpgradeTarget=Upgrade(e.Uri);
                if(On("clean",true)){
                    p.UpgradeTarget=Clean(p.UpgradeTarget);
                    p.Fallback=new UriBuilder(e.Uri){Query=new Uri(p.UpgradeTarget).Query.TrimStart('?')}.Uri.AbsoluteUri;
                }
                var target=p.UpgradeTarget;
                BeginInvoke(()=>{if(pages.Contains(p)&&!Locked&&p.UpgradeTarget==target)p.Core?.Navigate(target);});return;
            }
            if(!Valid(e.Uri)&&!once){e.Cancel=true;return;}
            if(e.Uri==p.UpgradeTarget&&!e.IsRedirected)p.UpgradeId=e.NavigationId;
            else p.Fallback=null;
            PagePolicy(p,e.Uri);
            // Strip tracking parameters from clicked links too. Skip redirects, history, reloads and form posts.
            if(p.Fallback==null && On("clean",true) && !e.IsRedirected && e.NavigationKind==CoreWebView2NavigationKind.NewDocument &&
               !e.RequestHeaders.Contains("Content-Type")){
                string cleaned=Clean(e.Uri);
                if(cleaned!=e.Uri && Valid(cleaned)){
                    e.Cancel=true;
                    BeginInvoke(()=>{if(pages.Contains(p) && p.Core!=null && !Locked)p.Core.Navigate(cleaned);});
                    return;
                }
            }
            c.Settings.IsWebMessageEnabled=Mode!="Lockdown"&&Uri.TryCreate(e.Uri,UriKind.Absolute,out var nav)&&nav.Scheme==Uri.UriSchemeHttps&&SkipHost(nav.IdnHost)&&Filtering(p,nav.IdnHost);
            if(Valid(e.Uri)&&UserSubmission(p.LoginForm,e.IsUserInitiated,e.IsRedirected,e.RequestHeaders.Contains("Content-Type")))OfferSave(p,Origin(p.Url));
            p.Prompted=false;p.LoginForm=false;p.SavedPrompt=false;p.LoginChecks=0;
            if(p==media)ReturnPlayer();
            if(p==current){CloseTranscript();guard.Clear();}
            // The address bar, title, ad-block site and Site only change when the navigation commits.
            p.Busy=true;
            p.DocumentEpoch++;
            p.Pending=e.Uri;
            State();
        };
        c.SourceChanged+=(_,_)=>{
            if(Valid(c.Source)||Http(c.Source)){
                var previous=p.Url;
                bool moved=!Valid(p.Url) || new Uri(p.Url).IdnHost!=new Uri(c.Source).IdnHost;
                p.Url=c.Source;
                if(Origin(previous)!=Origin(p.Url))_=ForgetSite(p,previous,p.Url);
                if(moved)p.Title=c.DocumentTitle.Length>0?c.DocumentTitle[..Math.Min(120,c.DocumentTitle.Length)]:new Uri(c.Source).IdnHost;
                if(moved)_=ApplyDark(p,true);
            }else if(LocalUrl(c.Source)){
                var previous=p.Url;
                p.Url=c.Source;
                if(Origin(previous)!="")_=ForgetSite(p,previous,p.Url);
                if(!SameLocal(previous,p.Url))p.Title=LocalTitle(c.Source);
            }
            State();ShowPage();
        };
        c.DocumentTitleChanged+=(_,_)=>{if(c.DocumentTitle.Length>0)p.Title=c.DocumentTitle[..Math.Min(120,c.DocumentTitle.Length)];State();};
        c.NavigationCompleted+=async (_,e)=>{
            p.Busy=false;
            p.Pending=null;
            if(!pages.Contains(p))return;
            if(p.UpgradeId==e.NavigationId&&p.Fallback!=null){
                if(!e.IsSuccess&&p==current&&Mode!="Lockdown"&&NetworkAllowed&&!Locked&&
                   e.WebErrorStatus is CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.Timeout){
                    p.HttpWarning=p.Fallback;Send(new{kind="insecure",value=p.HttpWarning,id=p.Id});
                }
                p.Fallback=null;p.UpgradeTarget=null;
            }
            // Failed, cancelled, 204 and download navigations keep the last committed address.
            if((Valid(c.Source)||LocalUrl(c.Source)) && c.Source!=p.Url)p.Url=c.Source;
            if(!e.IsSuccess||e.HttpStatusCode==204)PagePolicy(p,p.Url);
            if(e.IsSuccess && e.HttpStatusCode!=204 && Valid(c.Source)){
                if(!IsPrivate(p) && On("history",true)){
                    profile.History.Insert(0,new(p.Url,p.Title,DateTime.UtcNow));
                    if(profile.History.Count>2500)profile.History.RemoveAt(2500);
                    SaveSoon();
                }
                try {
                    if(Filtering(p,new Uri(p.Url).IdnHost))
                        await c.ExecuteScriptAsync("document.querySelectorAll('ins.adsbygoogle,[id^=google_ads_iframe],.ad-banner,[data-ad-slot]').forEach(x=>x.style.display='none')");
                    await CheckLogin(p);
                } catch(InvalidOperationException){}
                _=AfterLoad(p,c);
            }
            State();
        };
        if(!IsPrivate(p))c.FaviconChanged+=async (_,_)=>await CaptureIcon(p);
        c.DownloadStarting+=(_,e)=>Download(p,e);
        c.IsDocumentPlayingAudioChanged+=(_,_)=>State();
        c.ContainsFullScreenElementChanged+=(_,_)=>{if(pages.Contains(p))PageFullscreen(p,c.ContainsFullScreenElement);};
        if(On("requireVpn"))_=KillSwitch(p,!NetworkAllowed);
        p.View.KeyDown+=(_,e)=>{if(Shortcut(e.KeyData))e.Handled=true;};
    }
    async Task Tick()
    {
        if(!ready || closing||Locked)return;
        if(seconds%60==0)monitor?.Rotate(DateTime.UtcNow);
        if(Locked)return;
        seconds++;if(seconds%30==0)_=SyncTick();SendBlocks();if(seconds%3600==0&&Owner==null)_=RefreshLists();
        if(panel is "downloads" or "video")ReportDownloads();
        // Only rotate wallpaper while the dashboard or a panel is visible.
        if(wallpapers.Count>1 && seconds%Num("slide",60,10,3600)==0 && WindowState!=FormWindowState.Minimized &&
           (overlay || current==null || current.Url==""))LoadWallpaper(true);
        if(clearSequence!=0 && Environment.TickCount64>=clipboardDeadline)ClearCopied();
        if(guard.Expired(Environment.TickCount64))guard.Clear();
        if(vault.Open && DateTime.UtcNow-vault.Used>=TimeSpan.FromMinutes(Num("timeout",5,1,60))){
            vault.Dispose();Send(new{kind="purge"});State();
        }
        if(seconds%2==0)State();
        // Single-page apps often render sign-in forms after load. Recheck for about a minute.
        if(seconds%2==1&&current is {LoginForm:false,Prompted:false,Busy:false,Sleeping:false}&&current.Core!=null&&!overlay&&current.LoginChecks++<30)
            _=CheckLogin(current);
        if(seconds%30==0&&On("restore"))SaveRecovery();
        try{SaveTick(seconds);}catch(Exception ex){Fail(ex);}
        if(seconds%5==0 && !Locked && (On("limitRam") || panel=="ram" || sidebarOverlay is {Panel:"perf"}))ramMb=MemoryMb();
        if(seconds%15==0 && !Locked && !sweeping){
            sweeping=true;
            try{await SleepTabs();}finally{sweeping=false;}
        }
        if(seconds%8==0 && !test && (On("requireVpn")||vpnName!=""))await RefreshVpn();
        await Wave4Tick();
    }
    bool sweeping;
    long ramMb;
    // Working sets of Project-X and every WebView2 process, summed in project_x_core.
    long MemoryMb()=>WorkingSetMb(ProcessIds(true));
    bool Protected(Page p)=>!pages.Contains(p)||Locked||p==current||p==media||p.Pin||p.Busy||p.Core==null||p.Core.IsDocumentPlayingAudio;
    async Task SleepTabs()
    {
        bool pressure=On("limitRam") && ramMb>Num("ramTarget",2048,256,65536);
        foreach(var p in pages.OrderBy(x=>x.Last).ToArray()){
            if(p.Sleeping || Protected(p))continue;
            ulong idle=(ulong)Math.Max(0,(Environment.TickCount64-p.Last)/1000);
            if(!pressure && can_sleep(0,idle,(uint)Num("sleep",5,0,120))==0)continue;
            var target=p.Core;
            try{
                if(await target.ExecuteScriptAsync("[...document.querySelectorAll('video,audio')].some(v=>!v.paused&&!v.ended)")!="false" || Protected(p))continue;
                if(await target.TrySuspendAsync() && pages.Contains(p)){
                    if(Protected(p))target.Resume();
                    else {p.Sleeping=true;if(pressure)break;}
                }
            }catch(InvalidOperationException){}
        }
        RamPressureTrim(pressure&&ramMb>Num("ramTarget",2048,256,65536));
    }
}
