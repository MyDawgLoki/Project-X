using static Native;

// Wave 4: Performance overlay (RAM cleaner + RAM / CPU / network limiters), left-side floating sidebar overlay,
// GX theme presets, global Force Dark Mode and the Release Calendar.
// The CPU Limiter's Job Object, working-set trimming and process accounting live in project_x_core (src/perf.rs).
static class PerfNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct CpuRateInfo{public uint ControlFlags;public uint CpuRate;}
    internal const uint CpuRateEnable=0x1,CpuRateHardCap=0x4;
    // Hard cap in units of 1/100 of a percent of all processors, as JOBOBJECT_CPU_RATE_CONTROL_INFORMATION expects.
    internal static uint CpuRate(int percent)=>px_cpu_rate(percent);
}

// Owned, borderless panel that floats over the left edge of the page. The page keeps its size and position.
sealed class SidebarOverlay : Form
{
    internal readonly WebView2 View=new(){Dock=DockStyle.Fill,DefaultBackgroundColor=Color.FromArgb(17,20,24)};
    internal string Panel="";
    internal bool Ready;
    // Natural size of the panel content in CSS pixels, reported by the overlay page.
    internal Size Content{get;set;}=new(340,220);
    readonly Browser host;
    internal SidebarOverlay(Browser owner)
    {
        host=owner;
        FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
        BackColor=Color.FromArgb(17,20,24);Text="Project-X sidebar panel";KeyPreview=true;
        Size=new Size(340,220);
        Controls.Add(View);
        HandleCreated+=(_,_)=>Browser.Corner(Handle,true);
    }
    // Tool window: no taskbar button or Alt+Tab entry.
    protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x80;return p;}}
    protected override bool ProcessCmdKey(ref Message msg,Keys key)
    {
        if(key==Keys.Escape){host.CloseOverlay();return true;}
        return base.ProcessCmdKey(ref msg,key);
    }
}

internal record Release(string Title,string Date,string Platform);

sealed partial class Browser
{
    // ----- Theme presets (Settings > Appearance / Mods) -----
    // Background, accent, toolbar, second color.
    internal static readonly Dictionary<string,string[]> ThemePresets=new(){
        ["GX Classic"]=new[]{"#121019","#fa1e4e","#1c1a24","#ff7a90"},
        ["Ultraviolet"]=new[]{"#0e0b1a","#8b5cff","#1a1430","#c58bff"},
        ["Sub Zero"]=new[]{"#081420","#25d4ff","#10202e","#7ff0ff"},
        ["Frutti Di Mare"]=new[]{"#08171a","#ff7d5c","#11272b","#22e0c3"},
        ["Purple Haze"]=new[]{"#140b1c","#d36bff","#22142e","#ff8be0"},
        ["Vaporwave"]=new[]{"#120a1f","#ff4fd8","#1e1233","#33e1ff"}};
    internal int RamCap=>Num("ramTarget",2048,256,65536);
    internal int CpuCap=>Num("cpuCap",80,10,100);
    internal int NetKbps=>Num("netKbps",5120,256,51200);

    // One validated option change from the shell or the overlay. Applies its side effects right away.
    internal async Task FeatureSet(string key,JsonNode value)
    {
        var values=new Dictionary<string,object>();
        string text=value?.ToString()??"";
        // Allowed keys, slider ranges and clamping come from project_x_core.
        int kind=px_feature_kind(key);
        if(kind==1){
            if(!bool.TryParse(text,out bool flag))return;
            values[key]=flag;
        }else if(kind==2){
            if(!FeatureNumber(key,text,out int number))return;
            values[key]=number;
        }else if(key=="themeMode"){
            if(text is not ("Light" or "Auto" or "Dark"))return;
            values[key]=text;
        }else if(key=="themePreset"){
            if(!ThemePresets.TryGetValue(text,out var c))return;
            values["themePreset"]=text;values["bg"]=c[0];values["accent"]=c[1];values["surface"]=c[2];values["second"]=c[3];
            values["text"]="#ffffff";values["rgb"]=false;values["effect"]="Colorflow";
        }else if(key=="darkSite"){
            string site=Site;
            if(site==""||text is not ("on" or "off" or "default"))return;
            var map=(profile.Options["darkSites"] as JsonObject)?.DeepClone().AsObject()??new JsonObject();
            if(text=="default")map.Remove(site);else map[site]=text=="on";
            values["darkSites"]=map;
        }else if(key=="calendarFeed"){
            text=text.Trim();
            if(text!=""&&(text.Length>500||!Valid(text)))throw new InvalidDataException("Use an HTTPS address for the release feed.");
            values[key]=text;
        }else return;
        foreach(var pair in values)profile.Options[pair.Key]=pair.Value switch{
            bool b=>JsonValue.Create(b),int i=>JsonValue.Create(i),string s=>JsonValue.Create(s),JsonNode n=>n.DeepClone(),_=>null};
        Save();
        OptionPatch(values);
        if(values.ContainsKey("limitCpu")||values.ContainsKey("cpuCap"))ApplyCpu();
        if(values.ContainsKey("limitNet")||values.ContainsKey("netKbps"))await ApplyNetAll();
        if(values.ContainsKey("forceDark")||values.ContainsKey("darkSites"))await ApplyDarkAll();
        if(values.ContainsKey("calendarFeed")){calendarFeed=null;calendarSource="Curated list";}
        if(values.ContainsKey("limitRam")&&On("limitRam"))ramMb=MemoryMb();
        if(sidebarOverlay is {Panel:"perf"}&&!On("railPerf",true))CloseOverlay();
        if(sidebarOverlay is {Panel:"calendar"}&&!On("railCalendar",true))CloseOverlay();
        if(key=="forceDark")Log(On("forceDark")?"Force Dark Mode on":"Force Dark Mode off");
        PushOverlay();
    }

    // ----- Live gauges -----
    internal int cpuPercent;
    long cpuLastTotal;
    long cpuLastTick,lastTrim;
    internal string lastClean="";
    HashSet<int> ProcessIds(bool shell)
    {
        var ids=new HashSet<int>();
        if(shell)ids.Add(Environment.ProcessId);
        var envs=new List<CoreWebView2Environment>{engine};
        if(shell)envs.Add(ui.CoreWebView2?.Environment);
        envs.AddRange(pages.Select(p=>p.PrivateEngine));
        foreach(var env in envs.Where(x=>x!=null).Distinct()){
            try{foreach(var item in env.GetProcessInfos())ids.Add(item.ProcessId);}
            catch(Exception e) when(e is InvalidOperationException or COMException){}
        }
        return ids;
    }
    internal void SampleCpu()
    {
        long total=CpuTime(ProcessIds(true)),now=Environment.TickCount64;
        if(cpuLastTick>0&&now>cpuLastTick)cpuPercent=px_cpu_percent(total-cpuLastTotal,now-cpuLastTick,Environment.ProcessorCount);
        cpuLastTotal=total;cpuLastTick=now;
    }
    internal object PerfState()=>new{kind="perf",ramMb,cpu=cpuPercent,ramOn=On("limitRam"),ramTarget=RamCap,cpuOn=On("limitCpu"),cpuCap=CpuCap,cpuMode,
        netOn=On("limitNet"),netKbps=NetKbps,netTabs=pages.Count(p=>p.NetLimited),tabs=pages.Count,sleeping=pages.Count(p=>p.Sleeping),cleaned=lastClean,privateTab=IsPrivate(current)};
    async Task PerfCommand(string op,string key,JsonNode value)
    {
        if(op=="clean"){
            var result=await CleanRam();
            lastClean=(result.Freed>0?"Freed "+result.Freed+" MB":"Already lean")+" · "+result.Slept+" tab"+(result.Slept==1?"":"s")+" asleep · "+result.Trimmed+" processes trimmed";
            Log("RAM Cleaner: "+lastClean);
        }else if(op=="set"){
            if(IsPrivate(current))Log("Saving and connected tools are disabled in private tabs.");
            else await FeatureSet(key,value);
        }
        OverlaySend(PerfState());
    }

    // ----- RAM Cleaner and RAM Limiter -----
    internal record CleanResult(long Before,long After,int Slept,int Trimmed){public long Freed=>Math.Max(0,Before-After);}
    internal async Task<CleanResult> CleanRam()
    {
        long before=MemoryMb();
        int slept=0;
        foreach(var p in pages.OrderBy(x=>x.Last).ToArray()){
            if(p.Sleeping||Protected(p))continue;
            var target=p.Core;
            try{
                if(await target.ExecuteScriptAsync("[...document.querySelectorAll('video,audio')].some(v=>!v.paused&&!v.ended)")!="false"||Protected(p))continue;
                LowMemory(target,true);
                if(await target.TrySuspendAsync()&&pages.Contains(p)){
                    if(Protected(p)){target.Resume();LowMemory(target,false);}
                    else{p.Sleeping=true;slept++;}
                }
            }catch(Exception e) when(e is InvalidOperationException or COMException or ObjectDisposedException){}
        }
        GC.Collect();GC.WaitForPendingFinalizers();
        int trimmed=TrimWorkingSets();
        await Task.Delay(test?60:450);
        long after=MemoryMb();
        ramMb=after;lastTrim=Environment.TickCount64;
        State();
        return new CleanResult(before,after,slept,trimmed);
    }
    static void LowMemory(CoreWebView2 c,bool low)
    {
        // Older runtimes lack the memory target. Suspension alone still applies there.
        try{if(c!=null)c.MemoryUsageTargetLevel=low?CoreWebView2MemoryUsageTargetLevel.Low:CoreWebView2MemoryUsageTargetLevel.Normal;}
        catch(Exception e) when(e is InvalidOperationException or COMException or NotImplementedException or InvalidCastException or ObjectDisposedException){}
    }
    void NormalMemory(Page p){if(p?.Core!=null)LowMemory(p.Core,false);}
    // EmptyWorkingSet on Project-X and every WebView2 process. Pages fault back in on demand.
    internal int TrimWorkingSets()=>TrimProcesses(ProcessIds(true));
    // Called after SleepTabs: above the RAM cap, trim working sets at most once a minute.
    void RamPressureTrim(bool pressure)
    {
        if(!pressure||Environment.TickCount64-lastTrim<60000)return;
        lastTrim=Environment.TickCount64;
        TrimWorkingSets();
    }

    // ----- CPU Limiter: a Job Object hard cap on the web content processes -----
    internal IntPtr cpuJob;
    internal readonly HashSet<int> cpuJobbed=new(),cpuLowered=new();
    internal string cpuMode="";
    internal void ApplyCpu()
    {
        if(!On("limitCpu")){ResetCpu();return;}
        if(cpuJob==IntPtr.Zero)cpuJob=px_job_create();
        bool jobReady=cpuJob!=IntPtr.Zero&&px_job_cap(cpuJob,CpuCap)!=0;
        // The Project-X window and the trusted interface are never capped, only web content processes.
        var ids=ProcessIds(false);
        ids.Remove(Environment.ProcessId);
        cpuJobbed.IntersectWith(ids);cpuLowered.IntersectWith(ids);
        foreach(var id in ids){
            if(cpuJobbed.Contains(id)||cpuLowered.Contains(id))continue;
            // 1 = in the job, 2 = below-normal priority fallback.
            int placed=px_job_assign(cpuJob,id,jobReady?1:0);
            if(placed==1)cpuJobbed.Add(id);else if(placed==2)cpuLowered.Add(id);
        }
        cpuMode=cpuJobbed.Count>0?"job":cpuLowered.Count>0?"priority":jobReady?"waiting":"unavailable";
    }
    // Turning the limiter off lifts the cap on the job and restores normal priority. Fully reversible.
    internal void ResetCpu()
    {
        if(cpuJob!=IntPtr.Zero)px_job_cap(cpuJob,0);
        foreach(var id in cpuLowered)px_priority_normal(id);
        cpuLowered.Clear();cpuMode="";
    }
    internal PerfNative.CpuRateInfo CpuJobInfo()
    {
        if(cpuJob==IntPtr.Zero||px_job_query(cpuJob,out uint flags,out uint rate)==0)return default;
        return new PerfNative.CpuRateInfo{ControlFlags=flags,CpuRate=rate};
    }

    // ----- Network Limiter: DevTools network emulation on every tab -----
    internal static string NetConditions(bool on,int kbps)=>NetConditionsJson(on,kbps);
    internal async Task ApplyNet(Page p)
    {
        var c=p?.Core;
        if(c==null)return;
        bool on=On("limitNet");
        if(!on&&!p.NetLimited)return;
        try{
            if(on)await c.CallDevToolsProtocolMethodAsync("Network.enable","{}");
            await c.CallDevToolsProtocolMethodAsync("Network.emulateNetworkConditions",NetConditions(on,NetKbps));
            if(!on)await c.CallDevToolsProtocolMethodAsync("Network.disable","{}");
            if(p.Core==c)p.NetLimited=on;
        }catch(Exception e) when(e is InvalidOperationException or COMException or ArgumentException or ObjectDisposedException){}
    }
    async Task ApplyNetAll(){foreach(var p in pages.ToArray())await ApplyNet(p);}

    // ----- Global Force Dark Mode with per-site overrides -----
    internal bool WantDark(Page p)
    {
        string site=Origin(p?.Url??"");
        if(site!=""&&profile.Options["darkSites"] is JsonObject map&&map[site] is JsonValue v&&v.TryGetValue<bool>(out bool chosen))return chosen;
        return On("forceDark");
    }
    internal async Task ApplyDark(Page p,bool refresh=false)
    {
        if(p?.Core==null||!pages.Contains(p))return;
        bool want=WantDark(p);
        if(want==p.Dark&&!(refresh&&want))return;
        try{await SetDark(p,want);}
        catch(Exception e) when(e is InvalidOperationException or COMException or ArgumentException or ObjectDisposedException){}
    }
    async Task ApplyDarkAll(){foreach(var p in pages.ToArray())await ApplyDark(p);}

    // ----- Release Calendar -----
    // Curated upcoming releases. Dates come from publisher announcements and can change.
    internal static readonly Release[] CuratedReleases={
        new("Metro 2039","2027-02-04","PC · PS5 · Xbox Series X|S"),
        new("Tomb Raider: Legacy of Atlantis","2027-02-12","PC · PS5 · Xbox Series X|S"),
        new("Fable","2027-02-23","Xbox Series X|S · PC · PS5"),
        new("State of Decay 3 (Early Access)","2027-03-02","Xbox Series X|S · PC"),
        new("Kirby and the World Beyond","2027-03-04","Nintendo Switch 2"),
        new("Spyro: A Realm Beyond","2027-04-02","Multi-platform"),
        new("Final Fantasy VII Revelation","2027-04-08","Multi-platform"),
        new("God of War Laufey","2027-05-20","PS5"),
        new("Back 4 Blood 2","2027-05-27","Multi-platform"),
        new("Corpse Party II","2027-07-22","Multi-platform"),
        new("The Elder Scrolls VI","TBA","Xbox Series X|S · PC")};
    static readonly HttpClient calendarClient=new(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(10),MaxResponseContentBufferSize=1024*1024};
    internal List<Release> calendarFeed;
    DateTime calendarFetched;
    internal string calendarSource="Curated list";
    internal int CalendarFetches;
    internal bool CalendarAllowed=>On("railCalendar",true)&&!Locked&&!Private&&!IsPrivate(current)&&route==""&&Mode=="Standard";
    // A feed is a JSON array (or {"items":[...]}) of {title,date,platform}. Anything else is ignored.
    internal static List<Release> ParseReleases(string json)
    {
        var root=JsonNode.Parse(json);
        var list=root as JsonArray??(root as JsonObject)?["items"] as JsonArray??throw new InvalidDataException("Unsupported release feed.");
        var items=new List<Release>();
        foreach(var entry in list.Take(120)){
            if(entry is not JsonObject o)continue;
            string Field(string k,int max){var s=o[k] is JsonValue jv&&jv.TryGetValue<string>(out var t)?t.Trim():"";return TextOk(s,max)?s:"";}
            string title=Field("title",120),date=Field("date",40),platform=Field("platform",80);
            if(title=="")continue;
            items.Add(new(title,date==""?"TBA":date,platform==""?"TBA":platform));
            if(items.Count==60)break;
        }
        return items;
    }
    internal static List<Release> UpcomingReleases(IEnumerable<Release> source,DateTime today)
    {
        // Date parsing and the one-week window are in project_x_core. Undated (TBA) entries sort last.
        return source.Where(r=>ReleaseVisible(r.Date,today)).OrderBy(r=>ReleaseDay(r.Date) is long d&&d>=0?d:long.MaxValue).ThenBy(r=>r.Title,StringComparer.OrdinalIgnoreCase).ToList();
    }
    void PushCalendar()
    {
        if(!CalendarAllowed){OverlaySend(new{kind="calendar",state="off",items=Array.Empty<object>()});return;}
        var list=UpcomingReleases(calendarFeed is {Count:>0}?calendarFeed:(IEnumerable<Release>)CuratedReleases,DateTime.Now);
        OverlaySend(new{kind="calendar",state="ok",source=calendarSource,items=list.Select(r=>new{title=r.Title,date=r.Date,platform=r.Platform})});
    }
    internal async Task CalendarRefresh(bool force)
    {
        PushCalendar();
        if(!CalendarAllowed)return;
        string feed=Opt("calendarFeed").Trim();
        if(feed==""||test||!Valid(feed)||!DirectAllowed||On("requireVpn")||blocked(new Uri(feed).IdnHost,"")!=0)return;
        if(!force&&calendarFeed!=null&&DateTime.UtcNow-calendarFetched<TimeSpan.FromHours(6))return;
        CalendarFetches++;
        try{
            using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var json=await calendarClient.GetStringAsync(feed,cts.Token);
            calendarFeed=ParseReleases(json);calendarFetched=DateTime.UtcNow;calendarSource=new Uri(feed).IdnHost;
        }catch(Exception e) when(e is HttpRequestException or TaskCanceledException or OperationCanceledException or JsonException or InvalidDataException or InvalidOperationException){
            calendarSource="Offline · curated list";
        }
        if(sidebarOverlay is {Panel:"calendar"})PushCalendar();
    }

    // ----- Floating left-side sidebar overlay -----
    internal SidebarOverlay sidebarOverlay;
    static readonly string[] OverlayPanels={"perf","player","calendar"};
    string playerName="",playerUrl="";
    internal int playerSource;
    string outsideClosed="";
    long outsideClosedAt,overlayGuardUntil;
    readonly System.Windows.Forms.Timer playerTimer=new(){Interval=400};
    bool playerTimerHooked;
    internal async Task SidebarPanel(string name,string app="",string url="")
    {
        if(name==""){CloseOverlay();return;}
        if(!OverlayPanels.Contains(name)||Locked||closing)return;
        // The click on the rail that dismissed the panel also toggles it off.
        if(name==outsideClosed&&Environment.TickCount64-outsideClosedAt<400){outsideClosed="";return;}
        if(name!="player"&&sidebarOverlay is {Visible:true}&&sidebarOverlay.Panel==name){CloseOverlay();return;}
        if(name=="perf"&&!On("railPerf",true)){Log("The Performance panel is off. Turn it on in Settings > Sidebar.");return;}
        if(name=="calendar"&&!On("railCalendar",true)){Log("The Release Calendar is off. Turn it on in Settings > Sidebar.");return;}
        overlayGuardUntil=Environment.TickCount64+800;
        if(name=="player"){
            playerName=app.Length>60?app[..60]:app;playerUrl=Valid(url)?url:"";playerSource=0;
            if(playerUrl!="")await LaunchPlayerApp(false);
        }
        if(name=="perf"){ramMb=MemoryMb();SampleCpu();}
        var o=await EnsureOverlay();
        if(o==null||Locked||closing)return;
        o.Panel=name;
        if(!playerTimerHooked){playerTimerHooked=true;playerTimer.Tick+=async (_,_)=>{try{await PushPlayer();}catch(Exception ex){Fail(ex);}};}
        if(name=="player")playerTimer.Start();else playerTimer.Stop();
        PushOverlay();
        if(name=="calendar")_=CalendarRefresh(false);
        overlayGuardUntil=Environment.TickCount64+800;
        PlaceOverlay();
        if(o.Visible&&!test)o.Activate();
    }
    async Task<SidebarOverlay> EnsureOverlay()
    {
        var o=sidebarOverlay;
        if(o==null||o.IsDisposed){
            o=new SidebarOverlay(this){Opacity=Opacity};
            sidebarOverlay=o;
            o.FormClosed+=(_,_)=>{if(sidebarOverlay==o)sidebarOverlay=null;};
            o.Deactivate+=(_,_)=>{if(!test&&o.Visible&&Environment.TickCount64>overlayGuardUntil&&!closing&&!IsDisposed)BeginInvoke(OverlayOutsideClick);};
            o.Bounds=OverlayBounds(RectangleToScreen(viewport.Width>0?viewport:ClientRectangle),o.Content,DeviceDpi/96d);
            o.Show(this);o.Hide();
            var env=ui.CoreWebView2.Environment;
            var config=env.CreateCoreWebView2ControllerOptions();
            config.IsInPrivateModeEnabled=true;
            await o.View.EnsureCoreWebView2Async(env,config);
            var c=o.View.CoreWebView2;
            c.Settings.AreHostObjectsAllowed=false;c.Settings.AreDevToolsEnabled=false;c.Settings.AreDefaultContextMenusEnabled=false;
            c.Settings.IsGeneralAutofillEnabled=false;c.Settings.IsPasswordAutosaveEnabled=false;c.Settings.IsZoomControlEnabled=false;
            c.Settings.AreBrowserAcceleratorKeysEnabled=false;c.Settings.IsStatusBarEnabled=false;
            c.NavigationStarting+=(_,e)=>e.Cancel=o.Ready||(e.Uri!="about:blank"&&!e.Uri.StartsWith("data:text/html",StringComparison.Ordinal));
            c.NewWindowRequested+=(_,e)=>e.Handled=true;
            c.DownloadStarting+=(_,e)=>e.Cancel=true;
            c.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            c.WebMessageReceived+=async (_,e)=>{
                if(e.Source!="about:blank"||closing||o.IsDisposed)return;
                try{await OverlayMessage(o,JsonNode.Parse(e.WebMessageAsJson) as JsonObject);}catch(Exception ex){Fail(ex);}
            };
            c.NavigateToString(TextAsset("overlay.html").Replace("/*HINTS*/",ShellData()+TextAsset("hints.js")));
        }
        for(int i=0;i<120&&!o.Ready&&!o.IsDisposed;i++)await Task.Delay(50);
        return o.Ready&&!o.IsDisposed?o:null;
    }
    async Task OverlayMessage(SidebarOverlay o,JsonObject m)
    {
        if(m==null)return;
        string S(string k)=>m[k]?.ToString()??"";
        string command=S("cmd");
        if(command=="ready"){o.Ready=true;return;}
        if(o!=sidebarOverlay)return;
        if(command=="fit"){
            if(!OverlayContent(S("w"),S("h"),out var content))return;
            o.Content=content;
            PlaceOverlay();return;
        }
        if(command=="close"){CloseOverlay();return;}
        if(Locked||closing||o.Panel=="")return;
        switch(command){
            case "perf":if(o.Panel=="perf")await PerfCommand(S("op"),S("key"),m["value"]);break;
            case "transport":{
                if(o.Panel!="player")break;
                var page=pages.FirstOrDefault(x=>x.Id.ToString(CultureInfo.InvariantCulture)==S("id"));
                if(page==null){Log("That player tab has closed.");break;}
                await Transport(page,S("op"));
                await Task.Delay(80);await PushPlayer();break;
            }
            case "source":if(int.TryParse(S("id"),out int id)){playerSource=id;await PushPlayer();}break;
            case "launch":if(playerUrl!=""){overlayGuardUntil=Environment.TickCount64+800;await LaunchPlayerApp(true);await PushPlayer();}break;
            case "calendar":if(o.Panel=="calendar")await CalendarRefresh(S("op")=="refresh");break;
        }
    }
    void OverlaySend(object payload)
    {
        var o=sidebarOverlay;
        if(o==null||o.IsDisposed||!o.Ready||o.View.CoreWebView2==null)return;
        try{o.View.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload,Storage.Json));}
        catch(Exception e) when(e is InvalidOperationException or COMException or ObjectDisposedException){}
    }
    internal void PushOverlay()
    {
        var o=sidebarOverlay;
        if(o==null||o.Panel=="")return;
        OverlaySend(new{kind="open",panel=o.Panel,theme=new{accent=Opt("accent","#2cf91d"),second=Opt("second","#00f9ca"),bg=Opt("bg","#050505"),surface=Opt("surface","#171d1a")}});
        if(o.Panel=="perf")OverlaySend(PerfState());
        if(o.Panel=="calendar")PushCalendar();
        if(o.Panel=="player")_=PushPlayer();
    }
    // Opens the chosen media app, reusing a matching tab of the same privacy.
    async Task LaunchPlayerApp(bool fresh)
    {
        if(!Valid(playerUrl))return;
        bool privacy=IsPrivate(current);
        var dest=new Uri(playerUrl);
        var existing=fresh?null:pages.FirstOrDefault(p=>IsPrivate(p)==privacy&&p.Url!=""&&(p.Url==playerUrl||dest.AbsolutePath=="/"&&SameOrigin(p.Url,playerUrl)));
        if(existing!=null){await ActivatePage(existing);playerSource=existing.Id;return;}
        await NewPage(playerUrl,privacy);
        playerSource=current?.Id??0;
    }
    static bool SameOrigin(string a,string b)=>Uri.TryCreate(a,UriKind.Absolute,out var x)&&Uri.TryCreate(b,UriKind.Absolute,out var y)&&
        x.Scheme==y.Scheme&&x.Port==y.Port&&x.IdnHost.Equals(y.IdnHost,StringComparison.OrdinalIgnoreCase);
    bool pushingPlayer;
    async Task PushPlayer()
    {
        var o=sidebarOverlay;
        if(o is not {Ready:true,Panel:"player"}||pushingPlayer||Locked||closing)return;
        pushingPlayer=true;
        try{
            var list=pages.Where(p=>p.Url!=""&&!p.Sleeping).ToList();
            var selected=list.FirstOrDefault(p=>p.Id==playerSource);
            if(selected==null&&playerUrl!="")selected=list.FirstOrDefault(p=>IsPrivate(p)==IsPrivate(current)&&SameOrigin(p.Url,playerUrl));
            selected??=list.FirstOrDefault(p=>p.Core?.IsDocumentPlayingAudio==true)??list.FirstOrDefault(p=>p==current)??list.FirstOrDefault();
            playerSource=selected?.Id??0;
            bool playing=false;
            var c=selected?.Core;
            if(c!=null&&Mode!="Lockdown"){
                try{
                    var result=await c.ExecuteScriptAsync("(()=>{"+FindMedia+"return v?!v.paused&&!v.ended:null})()");
                    playing=result=="true"||(result=="null"&&c.IsDocumentPlayingAudio);
                }catch(Exception e) when(e is InvalidOperationException or COMException or ObjectDisposedException){}
            }
            if(sidebarOverlay==o&&o.Panel=="player")
                OverlaySend(new{kind="player",name=playerName==""?"Media player":playerName,launch=playerUrl!="",selected=playerSource,playing,
                    tabs=list.Select(p=>new{id=p.Id,title=p.Title})});
        }finally{pushingPlayer=false;}
    }
    // Clamped to the page viewport with padding. Grows with the content but never fills the viewport.
    internal static Rectangle OverlayBounds(Rectangle area,Size css,double scale)=>OverlayRect(area,css,scale);
    internal void PlaceOverlay()
    {
        var o=sidebarOverlay;
        if(o==null||o.IsDisposed)return;
        bool show=o.Ready&&o.Panel!=""&&!full&&!Locked&&!closing&&Visible&&WindowState!=FormWindowState.Minimized&&viewport.Width>0&&viewport.Height>0;
        if(!show){if(o.Visible)o.Hide();return;}
        var target=OverlayBounds(RectangleToScreen(viewport),o.Content,DeviceDpi/96d);
        if(o.Bounds!=target)o.Bounds=target;
        if(!o.Visible){overlayGuardUntil=Environment.TickCount64+600;o.Show(this);}
    }
    internal void OverlayOutsideClick()
    {
        var o=sidebarOverlay;
        if(o==null||!o.Visible)return;
        outsideClosed=o.Panel;outsideClosedAt=Environment.TickCount64;
        CloseOverlay();
    }
    internal void CloseOverlay()
    {
        playerTimer.Stop();
        var o=sidebarOverlay;
        if(o==null||o.IsDisposed)return;
        o.Panel="";
        OverlaySend(new{kind="close"});
        if(o.Visible)o.Hide();
    }
    async Task Wave4Tick()
    {
        bool perfOpen=sidebarOverlay is {Visible:true,Panel:"perf"};
        if(perfOpen||On("limitCpu"))SampleCpu();
        if(perfOpen&&seconds%2==0)ramMb=MemoryMb();
        if(On("limitCpu")&&seconds%5==0)ApplyCpu();
        if(perfOpen)OverlaySend(PerfState());
        await Task.CompletedTask;
    }
    void DisposeWave4()
    {
        playerTimer.Dispose();
        if(cpuJob!=IntPtr.Zero){ResetCpu();px_handle_close(cpuJob);cpuJob=IntPtr.Zero;}
        if(sidebarOverlay is {IsDisposed:false} o){sidebarOverlay=null;o.Dispose();}
    }
}
