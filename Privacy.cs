using static Native;
using System.Text.RegularExpressions;

record SitePolicy(bool Scripts=true,bool Autoplay=true,int Zoom=0,bool Forget=false);
sealed partial class Browser
{
    string route="";
    static string ProxyEndpoint(string input){
        if(input.Any(char.IsWhiteSpace)||input.Contains('\\')||input.Contains('@')||!Uri.TryCreate(input.Trim(),UriKind.Absolute,out var u)||u.Scheme is not ("socks5" or "http")||
           u.UserInfo!=""||u.AbsolutePath!="/"||u.Query!=""||u.Fragment!=""||u.Port<1||
           u.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
           throw new InvalidDataException("Use socks5://host:port or http://host:port without credentials.");
        string host=u.HostNameType==UriHostNameType.IPv6?"["+u.IdnHost+"]":u.IdnHost;
        if(!Regex.IsMatch(host,@"\A[a-zA-Z0-9.:\[\]-]+\z"))throw new InvalidDataException("Invalid proxy host.");
        return $"{u.Scheme}://{host}:{u.Port}";
    }
    static bool Http(string value)=>Uri.TryCreate(value,UriKind.Absolute,out var u)&&u.Scheme=="http"&&u.UserInfo=="";
    static string Upgrade(string value){
        var u=new Uri(value);
        return new UriBuilder(u){Scheme="https",Port=u.IsDefaultPort?-1:u.Port}.Uri.AbsoluteUri;
    }
    static string Origin(string url)=>Valid(url)?new Uri(url).GetLeftPart(UriPartial.Authority):"";
    SitePolicy Policy(string url)=>profile.Sites.GetValueOrDefault(Origin(url))??new();
    void PagePolicy(Page p,string url){
        var policy=Policy(url);
        p.Core.Settings.IsScriptEnabled=Mode!="Lockdown"&&policy.Scripts;
        p.View.ZoomFactor=(policy.Zoom==0?Num("zoom",100,50,250):Math.Clamp(policy.Zoom,50,250))/100d;
    }
    async Task MediaPolicy(Page p){
        var c=p.Core;
        if(p.PolicyScript!=null){c.RemoveScriptToExecuteOnDocumentCreated(p.PolicyScript);p.PolicyScript=null;}
        var deny=profile.Sites.Where(s=>!s.Value.Autoplay).Select(s=>s.Key).ToArray();
        if(deny.Length==0)return;
        p.PolicyScript=await c.AddScriptToExecuteOnDocumentCreatedAsync($$"""
            (()=>{
              if(!{{JsonSerializer.Serialize(deny)}}.includes(location.ancestorOrigins[location.ancestorOrigins.length-1]||location.origin))return;
              const original=HTMLMediaElement.prototype.play;
              HTMLMediaElement.prototype.play=function(...args){
                if(!navigator.userActivation.hasBeenActive)return Promise.reject(new DOMException('Click to play','NotAllowedError'));
                return original.apply(this,args);
              };
              document.addEventListener('play',e=>{if(!navigator.userActivation.hasBeenActive&&e.target instanceof HTMLMediaElement)e.target.pause()},true);
            })()
            """);
    }
    static string ProxyRules(string endpoint){
        var server=ProxyEndpoint(endpoint);
        var host=new Uri(server).IdnHost;
        return $"--proxy-server={server} --proxy-bypass-list=<-loopback> --disable-quic --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE {host}\"";
    }
    CoreWebView2EnvironmentOptions WebOptions(bool privacy){
        var args=new List<string>();
        if(!On("gpu",true))args.Add("--disable-gpu");
        if(privacy&&route!="")args.Add(ProxyRules(route));
        if((privacy&&route!="")||On("requireVpn"))args.Add("--force-webrtc-ip-handling-policy=disable_non_proxied_udp");
        else if(privacy)args.Add("--force-webrtc-ip-handling-policy=default_public_interface_only");
        return new(){AreBrowserExtensionsEnabled=On("extensions")&&!privacy,EnableTrackingPrevention=true,AdditionalBrowserArguments=string.Join(' ',args)};
    }
    static bool CookieMatches(string host,string domain)=>CookieScope(host,domain);
    async Task ForgetSite(Page p,string old,string destination=null){
        var core=p.Core;
        if(!Valid(old)||IsPrivate(p)||core==null||!Policy(old).Forget)return;
        var origin=Origin(old);
        IEnumerable<string> Others()=>Application.OpenForms.OfType<Browser>()
            .Where(w=>w.root==root&&w.container==container&&!w.closing&&!w.closingWindow)
            .SelectMany(w=>w.pages).Where(t=>t!=p&&!t.Private).Select(t=>t.Url).Where(url=>Valid(url)||Http(url));
        if(Others().Any(url=>Origin(url)==origin))return;
        try{
            var manager=core.CookieManager;
            var host=new Uri(old).IdnHost;
            await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                JsonSerializer.Serialize(new{origin,storageTypes="local_storage,indexeddb,cache_storage,service_workers,websql,file_systems"}));
            var cookies=await manager.GetCookiesAsync("");
            var active=Others().Append(destination).Append(destination==null?null:p.Url)
                .Where(url=>Valid(url)||Http(url)).Select(url=>new Uri(url).IdnHost).ToArray();
            var removed=new HashSet<(string,string,string)>();
            foreach(var cookie in cookies){
                if(!CookieMatches(host,cookie.Domain)||active.Any(h=>CookieMatches(h,cookie.Domain)))continue;
                removed.Add((cookie.Name,cookie.Domain,cookie.Path));
                manager.DeleteCookie(cookie);
            }
            // DeleteCookie queues the change. Confirm completion before the view is disposed.
            for(int i=0;removed.Count>0&&i<6;i++){
                if(!(await manager.GetCookiesAsync("")).Any(c=>removed.Contains((c.Name,c.Domain,c.Path))))return;
                await Task.Delay(25);
            }
            if(removed.Count>0)Log("Some site cookies may still be present.");
        }catch(Exception ex)when(ex is InvalidOperationException or COMException or ArgumentException){if(!closing)Log("Could not clear all site data.");}
    }
    bool closingWindow;
    static string HttpOrigin(string url)=>Http(url)?new Uri(url).GetLeftPart(UriPartial.Authority):"";
    static bool ContinueHttp(string allowed,string url)=>!string.IsNullOrEmpty(allowed)&&allowed==HttpOrigin(url);
    string container="";
    // Adblock (||host^) and hosts-file list parsing is in project_x_core (src/policy.rs).
    static IEnumerable<string> Domains(string data)=>FilterDomains(data);
    static bool refreshingLists;
    string ListCache=>Path.Combine(root,"filter-lists.px");
    class ListCacheData{
        public Dictionary<string,string> Lists{get;set;}=new();
        public DateTime Updated{get;set;}
    }
    static ListCacheData filterCache=new();
    static bool cacheLoaded;
    void LoadLists(){
        if(cacheLoaded)return;
        try{filterCache=Storage.Read<ListCacheData>(ListCache);}catch{Log("Filter cache could not be read. Refresh your lists.");}
        cacheLoaded=true;
    }
    async Task RefreshLists(bool manual=false){
        if(refreshingLists||Private||Locked||test||!DirectAllowed||profile.Lists.Count==0)return;
        if(!manual&&DateTime.UtcNow-filterCache.Updated<TimeSpan.FromDays(1))return;
        refreshingLists=true;
        try{
            using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(25),MaxResponseContentBufferSize=12*1024*1024};
            int failures=0;
            foreach(var url in profile.Lists.ToArray()){
                if(closing||Locked||!NetworkAllowed)return;
                try{
                    var data=await client.GetStringAsync(url);
                    if(!NetworkAllowed||closing||Locked)return;
                    var hosts=Domains(data).Distinct().Take(250000).ToArray();
                    if(hosts.Length==0)failures++;
                    else filterCache.Lists[url]=string.Join('\n',hosts);
                }catch(Exception ex)when(ex is HttpRequestException or TaskCanceledException){failures++;}
            }
            if(failures==0)filterCache.Updated=DateTime.UtcNow;
            Storage.Write(ListCache,filterCache);
            ConfigureFilters();
            Log(failures==0?"Blocklists updated.":$"{failures} lists unavailable. Kept previous rules.");
            State();SendPrivacy();
        }catch(Exception ex){Fail(ex);}finally{refreshingLists=false;}
    }
    void SendPrivacy(){
        if(panel!="security"||current==null)return;
        Send(new{kind="protection",site=Site,policy=Policy(Site),lists=profile.Lists,route,
            updated=filterCache.Updated.Year>1?filterCache.Updated.ToString("g"):"Not yet updated",rules=(int)rules});
        SendBlocks();
    }
    void SendBlocks(){
        if(panel!="security"||current==null)return;
        string host=Uri.TryCreate(current.Url,UriKind.Absolute,out var u)?u.IdnHost:"";
        Send(new{kind="blocked",host,items=current.BlockLog.Where(x=>x.Site==host).Select(x=>x.Description),count=current.Counts.GetValueOrDefault(host)});
    }
    static void RecordBlock(Page p,string site,Uri target,string type){
        if(p.Counts.Count>=256&&!p.Counts.ContainsKey(site))p.Counts.Remove(p.Counts.Keys.First());
        p.Counts[site]=p.Counts.GetValueOrDefault(site)+1;
        p.BlockLog.Insert(0,(site,$"{DateTime.Now:T}   {type}   {target.IdnHost}"));
        if(p.BlockLog.Count>200)p.BlockLog.RemoveAt(200);
    }
    async Task PrivacyCommand(string op,string value,JsonObject m){
        if(op=="route"){
            var proxy=ProxyEndpoint(value);
            if(proxy==TorEndpoint){
                // The toolbar onion is an on/off switch for the Tor window.
                if(m["tor"]?.GetValue<bool>()==true){ToggleTor();return;}
                if(!TorEnabled){Log("Tor is turned off. Turn it on in Settings > Privacy & security.");return;}
            }
            OpenRouted(proxy);return;
        }
        if(op=="once"){
            var p=current;
            if(m["id"]?.GetValue<int>()!=p.Id||p.HttpWarning==null||p.HttpWarning!=value||!NetworkAllowed||Mode=="Lockdown"||p.Core==null)return;
            p.AllowOnce=p.HttpWarning;p.HttpWarning=null;p.Core.Navigate(value);return;
        }
        if(IsPrivate(current))return;
        if(op=="site"&&Site!=""&&Site==value){
            profile.Sites[Site]=new(m["scripts"].GetValue<bool>(),m["autoplay"].GetValue<bool>(),m["zoom"].GetValue<int>()==0?0:Math.Clamp(m["zoom"].GetValue<int>(),50,250),m["forget"].GetValue<bool>());
            Save();
            foreach(var w in Application.OpenForms.OfType<Browser>().Where(w=>w.profile==profile).ToArray())
                foreach(var t in w.pages.Where(t=>t.Core!=null).ToArray()){
                    await w.MediaPolicy(t);
                    if(t.Core!=null&&Origin(t.Url)==value){w.PagePolicy(t,t.Url);t.Core.Reload();}
                }
            Log("Site settings saved.");return;
        }
        if(op=="lists"){
            if(refreshingLists){Log("Wait for the current list refresh to finish.");return;}
            var urls=value.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries).Distinct().ToList();
            if(urls.Count>10||urls.Any(u=>!Valid(u)||u.Length>2048))throw new InvalidDataException("Use up to 10 HTTPS list addresses.");
            profile.Lists=urls;
            filterCache.Lists=filterCache.Lists.Where(x=>urls.Contains(x.Key)).ToDictionary();
            filterCache.Updated=default;
            Save();Storage.Write(ListCache,filterCache);ConfigureFilters();SendPrivacy();State();
            await RefreshLists(true);
        }
    }
}
