using static Native;
using System.Text.RegularExpressions;

sealed partial class Browser
{
    static readonly Dictionary<Keys,string> KeysMap=new(){
        [Keys.Control|Keys.Oemcomma]="settings",[Keys.Control|Keys.K]="palette",[Keys.Control|Keys.Shift|Keys.R]="reader",
        [Keys.Control|Keys.T]="new",[Keys.Control|Keys.W]="close",[Keys.Control|Keys.Shift|Keys.T]="reopen",
        [Keys.Control|Keys.H]="history",[Keys.Control|Keys.J]="downloads",[Keys.Control|Keys.D]="favorite",
        [Keys.Control|Keys.Shift|Keys.Delete]="clear",[Keys.Control|Keys.Shift|Keys.B]="bookmarks",
        [Keys.Control|Keys.L]="focus",[Keys.Alt|Keys.P]="pip",[Keys.F11]="fullscreen",
        [Keys.Control|Keys.Shift|Keys.P]="privateTab",[Keys.Control|Keys.N]="window",[Keys.Control|Keys.Shift|Keys.N]="private",
        [Keys.Control|Keys.R]="reload",[Keys.F5]="reload",[Keys.Alt|Keys.Left]="back",[Keys.Alt|Keys.Right]="forward"
    };
    Dictionary<Keys,string> bindings=new(KeysMap);
    static Dictionary<Keys,string> Shortcuts(string value)
    {
        var map=new Dictionary<Keys,string>(KeysMap);
        foreach(var line in value.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)){
            var pair=line.Split('=',2,StringSplitOptions.TrimEntries);
            if(pair.Length!=2 || !KeysMap.ContainsValue(pair[1]))throw new InvalidDataException("Use Ctrl+G=history or another supported action.");
            var key=(Keys)new KeysConverter().ConvertFromInvariantString(pair[0]);
            if((key&(Keys.Control|Keys.Alt))==0 && (key<Keys.F1 || key>Keys.F12))
                throw new InvalidDataException("Choose a function key or include Ctrl or Alt.");
            foreach(var old in map.Where(x=>x.Value==pair[1]).Select(x=>x.Key).ToArray())map.Remove(old);
            map[key]=pair[1];
        }
        return map;
    }
    bool Shortcut(Keys key)
    {
        if(!ready||Locked||closing)return false;
        // Escape is never taken from the page. Pages and HTML5 players handle it; Project-X panels handle it in the shell.
        if(!bindings.TryGetValue(key,out var action))return false;
        if(action=="fullscreen"){
            // Defer resizing until WebView2 returns from its keyboard callback.
            if(!fullscreenQueued){
                fullscreenQueued=true;
                BeginInvoke(()=>{
                    fullscreenQueued=false;
                    if(!closing&&!Locked)ToggleFullscreen();
                });
            }
            return true;
        }
        Send(new{kind="action",action});return true;
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys key)=>Shortcut(key)||base.ProcessCmdKey(ref msg,key);

    void ApplyAppearance()
    {
        bindings=Shortcuts(Opt("shortcuts"));
        if(!full)FormBorderStyle=Opt("frame")=="Classic"?FormBorderStyle.Sizable:FormBorderStyle.None;
        foreach(var p in pages)if(p.Core!=null)PagePolicy(p,p.Url);
    }
    int slide;
    string wallSent;
    List<string> wallpapers=new();
    void LoadWallpaper(bool rotate=false)
    {
        if(!rotate){
            wallpapers=Directory.GetFiles(root,"background-*.pximage").OrderBy(s=>s).ToList();
            slide=On("random") && wallpapers.Count>0?Random.Shared.Next(wallpapers.Count):0;
        }
        if(wallpapers.Count==0){wallSent=null;Send(new{kind="wall",data=""});return;}
        if(rotate)slide=(slide+1)%wallpapers.Count;
        // Skip resending an unchanged image (up to 24 MB of base64).
        var info=new FileInfo(wallpapers[slide]);
        string key=info.FullName+"|"+info.Length+"|"+info.LastWriteTimeUtc.Ticks;
        if(rotate && key==wallSent)return;
        var bytes=File.ReadAllBytes(wallpapers[slide]);
        if(bytes.Length>18_000_000)return;
        string mime=bytes[0]==0x47?"gif":bytes[0]==137?"png":"jpeg";
        wallSent=key;
        Send(new{kind="wall",data="data:image/"+mime+";base64,"+Convert.ToBase64String(bytes)});
    }
    void Wallpaper(bool remove)
    {
        List<byte[]> files=new();
        if(!remove){
            using var d=new OpenFileDialog{Multiselect=true,Filter="Images|*.jpg;*.jpeg;*.png;*.gif"};
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            foreach(string path in d.FileNames.Take(12)){
                if(new FileInfo(path).Length>18_000_000)throw new InvalidDataException("Use images under 18 MB each.");
                var bytes=File.ReadAllBytes(path);
                using var image=Image.FromStream(new MemoryStream(bytes),false,true);
                if((long)image.Width*image.Height>36_000_000 || bytes[0] is not (0x47 or 137 or 255))
                    throw new InvalidDataException("Unsupported image.");
                files.Add(bytes);
            }
        }
        for(int i=0;i<files.Count;i++)Storage.Atomic(Path.Combine(root,$"background-{i}.pximage"),files[i]);
        foreach(string file in Directory.GetFiles(root,"background-*.pximage"))
            if(int.TryParse(Path.GetFileNameWithoutExtension(file)[11..],out int i) && i>=files.Count)File.Delete(file);
        LoadWallpaper();
    }
    // Reorderable toolbar buttons (Settings > Tabs & toolbar). Tor is pinned far right with its own switch.
    internal static readonly string[] ToolNames="video transcript pip bookmarks extensions vault vpn switch ollama oneTab aiSidebar archive privateTab".Split(' ');
    internal static readonly string[] ToolbarButtons=ToolNames.Append("torWindow").ToArray();
    static JsonObject ThemeValues(JsonObject options)
    {
        var safe=new JsonObject();
        if(options==null)return safe;
        foreach(var key in "accent surface text bg second".Split(' ')){
            string color=options[key]?.ToString()??"";
            if(Regex.IsMatch(color,@"\A#[0-9a-fA-F]{6}\z"))safe[key]=color;
        }
        foreach(var key in "motion compact autoRadius rgb random showQuick showStats showLogo".Split(' ').Concat(ToolbarButtons.Select(x=>"show"+x)))
            if(bool.TryParse(options[key]?.ToString(),out bool flag))safe[key]=flag;
        foreach(var (key,min,max) in new (string,int,int)[]{
            ("speed",0,100),("brightness",0,100),("glow",0,100),("opacity",0,100),("width",0,12),
            ("radius",0,40),("blur",0,30),("dim",0,100),("size",12,20),("slide",10,3600),
            ("tileSize",88,164),("iconSize",15,23),("tileRadius",0,38)})
            if(int.TryParse(options[key]?.ToString(),out int value))safe[key]=Math.Clamp(value,min,max);
        foreach(var (key,choices) in new (string,string)[]{
            ("frame","Frameless|Classic|Modern|Floating|Glass|Neon|RGB|Minimal|Immersive"),
            ("effect","Off|Static|Colorflow|Spectrum|Breathing|Pulse|Wave|Gradient|Comet|Dual flow"),
            ("direction","Clockwise|Counterclockwise|Alternate"),("fit","Cover|Fit|Stretch|Tile|Center"),
            ("tabs","Top|Left|Right|Bottom"),("railSide","Left|Right|Hidden"),
            ("font","Segoe UI|Arial|Verdana|Consolas|Georgia"),("tileStyle","Glass|Solid|Outline"),
            ("shader","Original|Noir|Warm|Vivid|Ice|Dim")}){
            string value=options[key]?.ToString();
            if(choices.Split('|').Contains(value))safe[key]=value;
        }
        // Animation target choices come from project_x_core (fps.rs).
        if(FpsOk(options["fps"]?.ToString()))safe["fps"]=options["fps"].ToString();
        // Lighting targets are validated and migrated from the old single placement by project_x_core.
        if(options.ContainsKey("lightTargets")||options.ContainsKey("placement"))safe["lightTargets"]=LightTargets(options["lightTargets"]?.ToString(),options["placement"]?.ToString());
        var order=(options["order"]?.ToString()??"").Split(',');
        // Older themes list fewer buttons; the toolbar appends the missing ones in their default place.
        if(order.Length>0 && order.Length<=ToolNames.Length && order.Distinct().Count()==order.Length && order.All(ToolNames.Contains))safe["order"]=string.Join(',',order);
        return safe;
    }
    void Theme(string op,string name,JsonObject options)
    {
        if(op=="import"){
            using var d=new OpenFileDialog{Filter="Project-X theme|*.json"};
            if(d.ShowDialog(this)!=DialogResult.OK)return;
            if(new FileInfo(d.FileName).Length>20000)throw new InvalidDataException("Choose a theme under 20 KB.");
            options=JsonNode.Parse(File.ReadAllText(d.FileName)) as JsonObject;
        }
        var safe=ThemeValues(options);
        if(op=="import"&&safe.Count==0)throw new InvalidDataException("No supported theme settings found.");
        name=name.Trim();
        if(op=="save"){
            if(name.Length<1||name.Length>48||name.Any(char.IsControl)||name is "__proto__" or "constructor" or "prototype")
                throw new InvalidDataException("Choose a different theme name (1–48 characters).");
            profile.Themes[name]=safe;
        }
        if(op=="remove")profile.Themes.Remove(name);
        if(op=="export"){
            using var d=new SaveFileDialog{Filter="Project-X theme|*.json",DefaultExt="json"};
            if(d.ShowDialog(this)==DialogResult.OK)Storage.Atomic(d.FileName,JsonSerializer.SerializeToUtf8Bytes(safe));
            return;
        }
        if(op=="save"||op=="remove")Save();
        Send(new{kind="themes",themes=profile.Themes,imported=op=="import"?safe:null,op,name});
    }
    // Saved options keep one validated lightTargets list; the old single placement is migrated and removed.
    static void MigrateLighting(JsonObject options)
    {
        if(options==null)return;
        options["lightTargets"]=LightTargets(options["lightTargets"]?.ToString(),options["placement"]?.ToString());
        options.Remove("placement");
    }
    async Task Options(JsonObject values)
    {
        MigrateLighting(values);
        _=SearchUrl(values,"test");
        _=Shortcuts(values["shortcuts"]?.ToString()??"");
        if(On("hello")!=(values["hello"]?.GetValue<bool>()??false) && !await VerifyWindows())return;
        bool Flag(string key,bool fallback)=>bool.TryParse(values[key]?.ToString(),out bool b)?b:fallback;
        // Require VPN changes WebRTC policy, which WebView2 only reads when the browser environment starts.
        bool reset=Mode!=(values["mode"]?.ToString()??"Standard") ||
            On("extensions")!=Flag("extensions",false) ||
            On("gpu",true)!=Flag("gpu",true) ||
            On("requireVpn")!=Flag("requireVpn",false);
        if(reset && !Confirm("This change closes all pages, including unsaved forms. Apply and restart Project-X?"))return;
        bool previousFilter=On("filter",true);
        profile.Options=values.DeepClone().AsObject();
        SyncBuiltIns();
        foreach(var origin in profile.SidebarIcons.Keys.Where(x=>!PinnedOrigin(x)).ToArray())profile.SidebarIcons.Remove(origin);
        if(!On("restore")){profile.Recovery.Clear();profile.Session.Clear();}
        Save();ConfigureFilters();ApplyAppearance();
        if(!TorEnabled)foreach(var w in TorWindows())w.Close();
        RefreshAllStates(this);
        if(previousFilter!=On("filter",true)){await RefreshAdScripts();core?.Reload();}
        Send(new{kind="init",engines=Engines.Keys,options=profile.Options,themes=profile.Themes});
        if(reset){
            string path=Environment.ProcessPath;
            restartRequested=path!=null && Path.GetFileName(path)=="Project-X.exe";
            // Close from the first window so every window shuts down and the whole app restarts once.
            Browser first=this;
            while(first.Owner is Browser owner)first=owner;
            first.Close();
            return;
        }
        if(!NetworkAllowed)foreach(var page in pages)page.Core?.Stop();
        State();Log("Settings saved");
        await Task.CompletedTask;
    }
    bool fullscreenQueued;
    Rectangle previousBounds;
    FormWindowState previousState;
    // True only while the window is fullscreen because the active page asked for HTML5 fullscreen.
    bool pageFull;
    // F11 and Ctrl+L: always leaves fullscreen, including HTML5 fullscreen the page started.
    void ToggleFullscreen()
    {
        pageFull=false;
        var page=current;
        if(page?.HtmlFull==true&&full){
            page.HtmlFull=false;
            _=ExitHtmlFullscreen(page);
        }
        Fullscreen();
    }
    static async Task ExitHtmlFullscreen(Page page)
    {
        try{if(page.Core!=null)await page.Core.ExecuteScriptAsync("document.fullscreenElement&&document.exitFullscreen()");}
        catch(Exception e) when(e is InvalidOperationException or COMException or ObjectDisposedException){}
    }
    void PageFullscreen(Page page,bool on)
    {
        page.HtmlFull=on;
        if(!closing&&!IsDisposed)BeginInvoke(SyncPageFullscreen);
    }
    // Window fullscreen follows the active tab's HTML5 fullscreen, but F11 fullscreen the user chose is never taken away.
    void SyncPageFullscreen()
    {
        if(closing||!ready||IsDisposed)return;
        bool want=!Locked&&current is {HtmlFull:true}&&pages.Contains(current);
        if(want&&!full){Fullscreen();pageFull=true;}
        else if(!want&&full&&pageFull){Fullscreen();pageFull=false;}
        else if(!full)pageFull=false;
    }
    void Fullscreen()
    {
        var screen=Screen.FromControl(this);
        if(!full){
            previousState=WindowState;
            previousBounds=previousState==FormWindowState.Normal?Bounds:RestoreBounds;
            full=true;
            WindowState=FormWindowState.Normal;
            MaximizedBounds=Rectangle.Empty;
            FormBorderStyle=FormBorderStyle.None;
            Bounds=screen.Bounds;
        }else{
            full=false;
            WindowState=FormWindowState.Normal;
            FormBorderStyle=Opt("frame")=="Classic"?FormBorderStyle.Sizable:FormBorderStyle.None;
            Bounds=previousBounds;
            MaximizedBounds=WorkBounds(Screen.FromControl(this));
            if(previousState==FormWindowState.Maximized)WindowState=previousState;
        }
        State();ShowPage();ApplyCorners();
        if(!overlay&&web?.Visible==true)web.Focus();
    }
    async Task Command(JsonObject m)
    {
        string S(string k)=>m[k]?.ToString()??"";
        int N(string k)=>int.TryParse(S(k),out int value)?value:0;
        string command=S("cmd"),value=S("value"),op=S("op");
        if(command=="exit"){Close();return;}
        if(command=="min"){WindowState=FormWindowState.Minimized;return;}
        if(command=="max"){if(full)return;WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized;return;}
        if(command=="drag"||command=="resize"){
            if(full)return;
            ReleaseCapture();SendMessage(Handle,0xA1,command=="drag"?2:Math.Clamp(N("edge"),10,17),0);return;
        }
        if(command=="unlock" && Locked){await Unlock();return;}
        if(Locked)return;
        if(command=="bounds"){
            double scale=DeviceDpi/96d;
            int Unit(string key)=>(int)Math.Round(N(key)*scale);
            viewport=Rectangle.Intersect(ClientRectangle,new(Unit("x"),Unit("y"),Unit("w"),Unit("h")));
            bool wasOpen=overlay;
            overlay=m["overlay"]?.GetValue<bool>()==true;ShowPage();PlaceOverlay();
            if(wasOpen&&!overlay&&current is {LoginForm:true,Prompted:false})await CheckLogin(current);
            return;
        }
        var p=pages.FirstOrDefault(x=>x.Id==N("id"))??current;
        if(p==null)return;
        if(IsPrivate(current) && command is ("clear" or "book" or "tile" or "settings" or "sidebarApps" or "wall" or "theme" or "permissions" or "never" or "vault" or "video" or "extensions" or "transcript" or "ollama" or "clipboard" or "downloadOption" or "pickPath" or "clearDownloads" or "profileSync" or "saveSubmitted" or "container" or "defaultBrowser" or "builtinExt" or "tor" or "oneTab" or "weather" or "feature")){
            Log("Saving and connected tools are disabled in private tabs.");return;
        }
        switch(command){
            case "speech":if(op=="stop")StopSpeech();else await SpeakArticle(N("rate"));break;
            case "workspace":Workspace(op,value);break;
            case "palette":Palette();break;
            case "switchTab":await SwitchTab(value,N("id"));break;
            case "container":OpenContainer(value);break;
            case "profileSync":await ProfileCommand(op);State();break;
            case "saveSubmitted":await SaveSubmitted();break;
            case "protection":await PrivacyCommand(op,value,m);break;
            case "privateTab":await NewPage("",true);break;
            case "tile":
                if(op=="pinPage"){
                    if(current.Id!=N("id")||current.Url!=value||!Valid(current.Url))break;
                    await TileCommand("add",current.Url,current.Title,0,0,current);
                }else await TileCommand(op,value,S("name"),N("index"),N("at"));
                break;
            case "clearDownloads":
                profile.Downloads.Clear();Save();ReportDownloads();
                if(user!=null)await user.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DownloadHistory);
                Log("Download list cleared. Saved files kept.");break;
            case "downloadOption":
                if(op switch{
                    "downloadPath" or "mediaDownloadPath"=>value==""||LocalDownloadFolder(value),
                    "quality"=>value is "0" or "720" or "1080" or "1440" or "2160" or "4320",
                    "format"=>value is "mp4" or "webm" or "mp3" or "wav" or "m4a" or "aac" or "flac" or "opus" or "vorbis" or "audio",
                    _=>false
                }){
                    profile.Options[op]=value;Save();
                }
                break;
            case "sidebarIcon":await LoadSidebarIcon(value);break;
            case "pickPath":
                bool forMedia=value=="mediaDownloadPath";
                using(var picker=new FolderBrowserDialog{
                    Description=forMedia?"Choose media download folder":"Choose regular download folder",
                    SelectedPath=DownloadPath(forMedia)}){
                    if(picker.ShowDialog(this)==DialogResult.OK)Send(new{kind="downloadPath",key=forMedia?"mediaDownloadPath":"downloadPath",path=picker.SelectedPath});
                }
                break;
            case "open":await Open(value);break;
            case "new":await NewPage(value,value!="" && IsPrivate(current));break;
            case "home":
                if(current==media)ReturnPlayer();
                CloseTranscript();guard.Clear();
                var old=current;
                if(old==null)break;
                await ForgetSite(old,old.Url);
                // The await can outlive the tab, a tab switch or a lock (project_x_core decides what still applies).
                int resume=HomeResume(pages.Contains(old),current==old,Locked);
                if(resume==HomeAbort)break;
                var dashboard=new Page{Id=old.Id,Pin=old.Pin,Group=old.Group,Secret=old.Secret,Private=old.Private};
                pages[pages.IndexOf(old)]=dashboard;
                if(IsPrivate(old))_=DisposePrivate(old);else old.View?.Dispose();
                if(resume==HomeReplaceAndShow){current=null;await ActivatePage(dashboard);}else State();
                break;
            case "select":await ActivatePage(p);break;
            case "close":await ClosePage(p);break;
            case "duplicate":await NewPage(p.Url,IsPrivate(p));break;
            case "reopen":if(closed.TryPop(out var item))await NewPage(item.Url);else Log("No recently closed tabs");break;
            case "group":p.Group=value;break;
            case "pin":p.Pin=!p.Pin;pages.Remove(p);pages.Insert(p.Pin?0:pages.Count,p);break;
            case "mute":if(p.Core!=null)p.Core.IsMuted=!p.Core.IsMuted;break;
            case "move":pages.Remove(p);pages.Insert(Math.Clamp(N("at"),0,pages.Count),p);break;
            case "window":case "private":case "detach":OpenWindow(command=="private"||IsPrivate(p),command=="detach"?p.Url:"");if(command=="detach")await ClosePage(p);break;
            case "back":if(core?.CanGoBack==true)core.GoBack();break;
            case "forward":if(core?.CanGoForward==true)core.GoForward();break;
            case "reload":core?.Reload();break;
            case "fullscreen":ToggleFullscreen();break;
            case "book":Bookmarks(op,m);break;
            case "all":
                var urls=profile.Marks.Where(x=>x.Folder==value).Select(x=>x.Url).ToList();
                if(urls.Count>10 && !Confirm("Open "+urls.Count+" tabs?"))return;
                bool privacy=IsPrivate(current);foreach(var url in urls)await NewPage(url,privacy);break;
            case "sidebarApps":
                if(m["apps"] is not JsonArray items||items.Any(item=>item is not JsonArray pair||pair.Count!=2||
                    string.IsNullOrWhiteSpace(pair[0]?.GetValue<string>())||!Valid(pair[1]?.GetValue<string>())))break;
                profile.Options["apps"]=items.DeepClone();
                foreach(var origin in profile.SidebarIcons.Keys.Where(x=>!PinnedOrigin(x)).ToArray())profile.SidebarIcons.Remove(origin);
                Save();break;
            case "settings":await Options(m["options"].AsObject());break;
            case "wall":Wallpaper(op=="remove");break;
            case "theme":
                if(op=="saveApply"){
                    Theme("save",value,m["options"]?.AsObject());
                    var merged=profile.Options.DeepClone().AsObject();
                    foreach(var setting in profile.Themes[value.Trim()])merged[setting.Key]=setting.Value?.DeepClone();
                    await Options(merged);
                }else Theme(op,value,m["options"]?.AsObject());
                break;
            case "panel":
                panel=value;
                // Settings pages replace any floating sidebar panel.
                if(panel!="")CloseOverlay();
                if(panel=="reader")await ReadArticle();
                else{StopSpeech();article="";}
                if(panel=="vpn")await RefreshVpn();
                if(panel=="extensions" && On("extensions") && !Private)await Extensions("list","");
                if(panel=="vault")VaultList();
                SendPrivacy();if(panel=="security")Send(new{kind="events",events,incidents=monitor?.Recent,permissions=profile.Permissions});
                if(panel=="history")Send(new{kind="history",items=profile.History});
                if(panel is "downloads" or "video")ReportDownloads();
                break;
            case "deleteVisit":profile.History.RemoveAll(v=>v.Url==value);Save();Send(new{kind="history",items=profile.History});break;
            case "clear":await Clear(m);break;
            case "cookies":
                if(Site!="" && Confirm("Delete cookies for "+Host+"?")){
                    var manager=core.CookieManager;
                    foreach(var cookie in await manager.GetCookiesAsync(Site))manager.DeleteCookie(cookie);
                    Log("Site cookies deleted");
                }break;
            case "playback":if(p.Id==N("id"))await Playback(p);break;
            case "transport":
                if(p.Id==N("id"))await Transport(p,op);
                else Log("That player tab has closed.");
                break;
            case "privacy":
                p=current;
                if(IsPrivate(p)){
                    p.PrivateFilter=!Filtering(p,AdHost);
                    State();await RegisterAdScript(p);
                    if(p.Url!="")p.Core?.Reload();
                    break;
                }
                if(AdHost==""||!On("filter",true)){
                    profile.Options["filter"]=!On("filter",true);
                    if(AdHost!="")profile.Exceptions.Remove(AdHost);
                    Send(new{kind="init",engines=Engines.Keys,options=profile.Options,themes=profile.Themes});
                }else if(!profile.Exceptions.Add(AdHost))profile.Exceptions.Remove(AdHost);
                Save();ConfigureFilters();State();await RefreshAdScripts();if(p.Url!="")p.Core?.Reload();break;
            case "permissions":
                if(Site!="" && Regex.IsMatch(value,@"\A[A-Za-z]+\z")){
                    string name=Site+" • "+value;
                    if(op=="reset")profile.Permissions.Remove(name);
                    else profile.Permissions[name]=op=="allow"?"Allow":"Deny";
                    Save();Send(new{kind="events",events,incidents=monitor?.Recent,permissions=profile.Permissions});
                }break;
            case "clearEvents":events.Clear();Send(new{kind="events",events,incidents=monitor?.Recent,permissions=profile.Permissions});break;
            case "test":case "lock":
                if(vault.Exists || Authorize()){
                    if(command=="test")monitor.Alert("Simulated decoy access");
                    else LockSession("Manual lock");
                }break;
            case "clipboard":await ClipboardTool(op,value);break;
            case "vault":await Credentials(op,m);break;
            case "defaultBrowser":MakeDefault();break;
            case "builtinExt":await BuiltInToggle(value,m["on"]?.GetValue<bool>()==true);break;
            case "tor":SetTor(m["on"]?.GetValue<bool>()==true);break;
            case "ai":await AiCommand(op,m);break;
            case "oneTab":await OneTabCommand(op,m);break;
            case "weather":await WeatherCommand(op,value);break;
            case "sidebarPanel":await SidebarPanel(value,S("name"),S("url"));break;
            case "feature":await FeatureSet(S("key"),m["value"]);break;
            case "archive":await ArchiveCommand(op,value);break;
            case "generate":Send(new{kind="generated",password=Vault.Generate(N("length"),value,op=="avoid")});break;
            case "never":if(Site!=""){if(!profile.Never.Add(Site))profile.Never.Remove(Site);Save();Log(profile.Never.Contains(Site)?"Excluded from login prompts":"Login prompts restored");}break;
            case "extensions":await Extensions(op,value);break;
            case "pip":await PopPlayer();break;
            case "transcript":ToggleTranscript();break;
            case "ollama":if(!NetworkAllowed)throw new InvalidDataException("Required VPN unavailable.");Assistant();break;
            case "video":await Video(value,S("format"));break;
            case "job":
                if(op=="stopVideo" && videoJob!=null)videoJob.Kill(true);
                if(op=="stopVideo")direct?.Cancel();
                if(downloads.TryGetValue(N("job"),out var job)){
                    if(op=="pause")job.Pause();
                    if(op=="resume" && job.CanResume && NetworkAllowed)job.Resume();
                    if(op=="cancel"){job.Cancel();downloads.Remove(N("job"));}
                }
                ReportDownloads();break;
            case "vpn":await SwitchVpn(value);break;
            case "vpnSetup":Process.Start(new ProcessStartInfo("ms-settings:network-vpn"){UseShellExecute=true});break;
        }
        State();
    }
    void ReportDownloads()=>Send(new{kind="downloads",items=profile.Downloads,video=videoJob!=null||direct!=null,mediaProgress,
        tasks=downloads.Select(k=>new{id=k.Key,name=Path.GetFileName(k.Value.ResultFilePath),bytes=k.Value.BytesReceived,total=k.Value.TotalBytesToReceive,paused=k.Value.CanResume})});
}
