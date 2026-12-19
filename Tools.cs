using static Native;
using System.Net.NetworkInformation;

sealed partial class Browser
{
    readonly Dictionary<int,CoreWebView2DownloadOperation> downloads=new();
    Process videoJob;
    CancellationTokenSource direct;
    string mediaProgress="";
    int nextJob;
    string vpnName="";
    List<string> vpnProfiles=new();
    bool switching,refreshing;
    bool? killed;
    // vpnName is only set while that adapter is up. RefreshVpn runs every 8 seconds and on adapter changes,
    // so requests no longer enumerate every network interface.
    bool NetworkAllowed=>!switching && (!On("requireVpn") || vpnName!="");
    async Task KillSwitch(Page p,bool block)
    {
        // Best-effort DevTools block for traffic WebResourceRequested cannot see, such as WebSockets.
        try{
            if(p.Core==null)return;
            await p.Core.CallDevToolsProtocolMethodAsync("Network.enable","{}");
            await p.Core.CallDevToolsProtocolMethodAsync("Network.setBlockedURLs",block?"{\"urls\":[\"*\",\"ws://*\",\"wss://*\"]}":"{\"urls\":[]}");
            if(block)p.Core.Stop();
        }catch(Exception e) when(e is InvalidOperationException or COMException or ArgumentException){}
    }
    async Task ApplyKillSwitch()
    {
        bool block=On("requireVpn") && !NetworkAllowed;
        if(killed==block)return;
        bool wasBlocked=killed==true;
        killed=block;
        if(!block && !wasBlocked)return;
        foreach(var p in pages.ToArray())if(p.Core!=null)await KillSwitch(p,block);
        if(block)CloseAssistant();
    }
    static string SafeName(string name)=>Native.SafeFileName(name);
    bool Confirm(string text)=>!test && MessageBox.Show(this,text,"Project-X",MessageBoxButtons.YesNo,
        MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    void StopJobs()
    {
        direct?.Cancel();
        foreach(var d in downloads.Values.ToArray())try{d.Cancel();}catch(InvalidOperationException){}
        if(videoJob!=null && !videoJob.HasExited)videoJob.Kill(true);
    }
    static bool LocalDownloadFolder(string path)=>Native.LocalFolder(path);
    string DownloadPath(bool media)
    {
        var folder=Opt(media?"mediaDownloadPath":"downloadPath");
        return LocalDownloadFolder(folder)?folder:"";
    }
    void Download(Page page,CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled=true;
        string uri=e.DownloadOperation.Uri??"";
        // Web app exports use blob: or data: URLs. They are allowed from HTTPS pages after the same save prompt.
        bool local=uri.StartsWith("blob:https://",StringComparison.OrdinalIgnoreCase) || uri.StartsWith("data:",StringComparison.OrdinalIgnoreCase);
        if(IsPrivate(page) || Locked || !NetworkAllowed || Mode=="Lockdown" || !Valid(page.Url) || !(local || Valid(uri))){
            e.Cancel=true;return;
        }
        string name=SafeName(Path.GetFileName(e.ResultFilePath));
        string source=new Uri(page.Url).IdnHost;
        bool background=page!=current;
        var deferral=e.GetDeferral();
        BeginInvoke(()=>{
            try{
                if(closing || Locked || !pages.Contains(page)){e.Cancel=true;return;}
                using var dialog=new SaveFileDialog{RestoreDirectory=true,InitialDirectory=DownloadPath(false),FileName=name,OverwritePrompt=true,
                    Title=(background?"Save download from background tab • ":"Save download • ")+source};
                if(dialog.ShowDialog(this)!=DialogResult.OK){e.Cancel=true;return;}
                e.ResultFilePath=dialog.FileName;
                int id=++nextJob;
                string destination=dialog.FileName;
                var job=e.DownloadOperation;
                downloads[id]=job;
                job.StateChanged+=(_,_)=>{
                    if(job.State==CoreWebView2DownloadState.InProgress || closing)return;
                    if(job.State==CoreWebView2DownloadState.Completed){
                        downloads.Remove(id);
                        RecordDownload(destination);
                    }else if(!job.CanResume)downloads.Remove(id);
                    State();
                };
                Log("Download started");
            }catch(Exception ex){e.Cancel=true;Fail(ex);}
            finally{deferral.Complete();}
        });
    }
    void RecordDownload(string file)
    {
        if(!Private){
            profile.Downloads.Insert(0,new("",Path.GetFileName(file),DateTime.UtcNow));
            try{Save();}catch(Exception ex){Fail(ex);}
        }
        Log("Download finished");
    }
    static string[] MediaArgs(string format)=>format switch {
        "mp4" or "webm"=>new[]{"--remux-video",format},
        "audio"=>new[]{"-x"},
        "mp3" or "wav" or "m4a" or "aac" or "flac" or "opus" or "vorbis"
            =>new[]{"-f","bestaudio/best","-x","--audio-format",format},
        _=>throw new InvalidDataException("Unsupported media format.")
    };
    string MediaFolder()
    {
        var folder=Opt("mediaDownloadPath");
        if(string.IsNullOrEmpty(folder))folder=Environment.GetFolderPath(Environment.SpecialFolder.MyVideos,Environment.SpecialFolderOption.Create);
        if(!LocalDownloadFolder(folder))throw new InvalidDataException("Choose an available folder under Media download path.");
        return folder;
    }
    async Task Video(string url,string format)
    {
        if(videoJob!=null || direct!=null || Mode=="Lockdown" || !NetworkAllowed || On("requireVpn"))
            throw new InvalidDataException("Media job active or blocked by the current privacy policy.");
        if(!Valid(url))throw new InvalidDataException("Enter the HTTPS address of the media.");
        string exe=Path.Combine(AppContext.BaseDirectory,"tools","yt-dlp.exe");
        if(format=="")format=Opt("format","mp4");
        var args=MediaArgs(format);
        bool audio=args.Contains("-x");
        string tools=Path.GetDirectoryName(exe);
        if(audio && new[]{exe,Path.Combine(tools,"ffmpeg.exe"),Path.Combine(tools,"ffprobe.exe")}.Any(x=>!File.Exists(x)))
            throw new InvalidDataException("Audio requires yt-dlp.exe, ffmpeg.exe and ffprobe.exe in the tools folder beside Project-X.exe.");
        if(!File.Exists(exe)){
            var target=new Uri(url);
            if(On("filter",true) && !profile.Exceptions.Contains(target.IdnHost) && blocked(target.IdnHost,"")!=0)
                throw new InvalidDataException("This address is on the domain blocklist.");
            var ext=Path.GetExtension(target.AbsolutePath).ToLowerInvariant();
            if(ext is ".mp4" or ".webm" or ".mov" or ".m4v")await DirectVideo(url,ext);
            else throw new InvalidDataException("Platform links require yt-dlp and FFmpeg. Direct MP4, MOV or WebM URLs work now.");
            return;
        }
        var folder=MediaFolder();
        using var job=new Process();
        var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(exe)};
        info.ArgumentList.Add("--paths");info.ArgumentList.Add(folder);
        info.ArgumentList.Add("--ffmpeg-location");info.ArgumentList.Add(Path.GetDirectoryName(exe));
        foreach(var arg in new[]{"--ignore-config","--no-plugin-dirs","--no-playlist","--no-overwrites",
            "--restrict-filenames","--windows-filenames","--no-exec","-o","%(title).120s-%(id).40s.%(ext)s"})
            info.ArgumentList.Add(arg);
        foreach(var arg in args)info.ArgumentList.Add(arg);
        if(!audio && Num("quality",0,0,4320)>0){
            info.ArgumentList.Add("-S");info.ArgumentList.Add("res:"+Num("quality",0,0,4320));
        }
        info.ArgumentList.Add("--");info.ArgumentList.Add(url);
        // Keep the final filename in Downloads, including after conversion.
        info.ArgumentList.Insert(0,"after_move:filepath");
        info.ArgumentList.Insert(0,"--print");
        info.RedirectStandardOutput=true;
        job.StartInfo=info;
        mediaProgress=format.ToUpperInvariant()+" download in progress";
        job.Start();videoJob=job;Log(mediaProgress);ReportDownloads();
        try{
            var output=job.StandardOutput.ReadToEndAsync();
            await job.WaitForExitAsync();
            string saved=(await output).Trim().Split('\n').Last().Trim();
            if(!closing && !Locked){
                if(job.ExitCode==0)RecordDownload(saved.Length==0?format.ToUpperInvariant()+" media":saved);
                else Log("Download stopped or media unavailable");
            }
        }finally{videoJob=null;mediaProgress="";ReportDownloads();}
    }
    async Task DirectVideo(string url,string ext)
    {
        var folder=MediaFolder();
        var destination=Path.Combine(folder,"video"+ext);
        for(int i=1;File.Exists(destination);i++)destination=Path.Combine(folder,$"video ({i})"+ext);
        string temp=destination+"."+Guid.NewGuid().ToString("N")+".part";
        using var client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false});
        using var cancel=new CancellationTokenSource();
        direct=cancel;ReportDownloads();
        try{
            using var response=await client.GetAsync(url,HttpCompletionOption.ResponseHeadersRead,cancel.Token);
            response.EnsureSuccessStatusCode();
            if(response.Content.Headers.ContentType?.MediaType?.StartsWith("video/")!=true)
                throw new InvalidDataException("The server did not return a video stream.");
            await using var input=await response.Content.ReadAsStreamAsync(cancel.Token);
            await using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536,true)){
                byte[] bytes=new byte[65536];
                int n;
                while((n=await input.ReadAsync(bytes,cancel.Token))>0){
                    await output.WriteAsync(bytes.AsMemory(0,n),cancel.Token);
                    mediaProgress=$"{output.Position/1048576d:0.0} MB received";
                }
                if(output.Length==0)throw new InvalidDataException("Empty video response.");
            }
            cancel.Token.ThrowIfCancellationRequested();
            File.Move(temp,destination);
            RecordDownload(destination);
        }catch(OperationCanceledException){Log("Download stopped");}
        finally{
            direct=null;mediaProgress="";
            if(File.Exists(temp))File.Delete(temp);
            ReportDownloads();
        }
    }
    async Task RefreshVpn()
    {
        if(refreshing || switching)return;
        refreshing=true;
        try{
            // Per-user and all-users ("anyone who uses this device") phonebooks.
            var books=new[]{Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.CommonApplicationData}
                .Select(folder=>Path.Combine(Environment.GetFolderPath(folder),"Microsoft","Network","Connections","Pbk","rasphone.pbk"));
            var (names,active)=await Task.Run(()=>{
                var found=new List<string>();
                foreach(var book in books){
                    try{
                        if(File.Exists(book))found.AddRange(File.ReadLines(book).Where(line=>line.StartsWith('[') &&
                            line.EndsWith(']')).Select(line=>line[1..^1]).Where(s=>s.Length>0 && !s.StartsWith('/')));
                    }catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
                }
                var up=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up)
                    .Select(n=>n.Name).ToHashSet();
                return (found.Distinct().ToList(),up);
            });
            if(closing)return;
            vpnProfiles=names;
            vpnName=names.FirstOrDefault(active.Contains)??"";
            await ApplyKillSwitch();
            State();
            if(panel=="vpn")Send(new{kind="vpn",names,vpnName});
        } finally {refreshing=false;}
    }
    async Task SwitchVpn(string name)
    {
        if(switching || refreshing)return;
        await RefreshVpn();
        var candidates=vpnProfiles.Where(s=>s!=vpnName).ToList();
        if(name=="")name=candidates.FirstOrDefault()??"";
        if(!candidates.Contains(name))throw new InvalidDataException("Configure another Windows VPN profile with saved credentials first.");
        if(!Confirm($"Switch the Windows connection to {name}? This affects the entire device."))return;
        switching=true;
        try{
            StopJobs();CloseAssistant();
            foreach(var p in pages)p.Core?.Stop();
            async Task Dial(string profileName,bool disconnect){
                var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"rasdial.exe")){
                    UseShellExecute=false,CreateNoWindow=true};
                info.ArgumentList.Add(profileName);
                if(disconnect)info.ArgumentList.Add("/disconnect");
                using var proc=Process.Start(info);
                await proc.WaitForExitAsync();
                if(proc.ExitCode!=0)throw new InvalidDataException("Windows could not switch profiles. Check VPN settings.");
            }
            if(vpnName!="")await Dial(vpnName,true);
            vpnName="";
            await Dial(name,false);
        }finally{switching=false;await RefreshVpn();}
        Log(vpnName==name?"Windows profile connected. Routing is unverified.":"Profile connection unconfirmed.");
    }

    async Task Extensions(string op,string id)
    {
        if(Private || !On("extensions"))throw new InvalidDataException("Enable extensions in Settings and restart in Standard mode.");
        await EnsureView(current);
        if(user==null)return;
        if(op=="install"){
            using var picker=new FolderBrowserDialog{Description="Select an unpacked Chromium extension"};
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            var manifest=Path.Combine(picker.SelectedPath,"manifest.json");
            if(!File.Exists(manifest)||new FileInfo(manifest).Length>512000)throw new InvalidDataException("Invalid extension manifest.");
            var data=JsonNode.Parse(File.ReadAllText(manifest));
            string detail=string.Join("\n",new[]{"name","permissions","host_permissions","optional_permissions","content_scripts"}
                .Select(k=>k+"  "+data[k]?.ToJsonString()));
            if(!Confirm("Install this extension? It may read browsing data.\n"+detail[..Math.Min(detail.Length,1300)]))return;
            var added=await user.AddBrowserExtensionAsync(picker.SelectedPath);
            // Remember the toolbar popup so the Extensions panel can open it (WebView2 has no extension toolbar).
            if(PopupPath(data) is string popup){profile.ExtensionPopups[added.Id]=popup;Save();}
        }
        var list=await user.GetBrowserExtensionsAsync();
        var item=list.FirstOrDefault(e=>e.Id==id);
        if(item!=null){
            if(op=="remove" && Confirm("Remove "+item.Name+"?")){await item.RemoveAsync();if(profile.ExtensionPopups.Remove(item.Id))Save();}
            if(op=="toggle")await item.EnableAsync(!item.IsEnabled);
            if(op=="popup"){await OpenExtensionPopup(item.Id);return;}
            if(op=="linkPopup"){
                using var picker=new FolderBrowserDialog{Description="Select the folder of "+item.Name+" to use its toolbar popup"};
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                var popup=ReadPopup(picker.SelectedPath)??throw new InvalidDataException("This extension has no toolbar popup.");
                profile.ExtensionPopups[item.Id]=popup;Save();
            }
        }
        var installed=await user.GetBrowserExtensionsAsync();
        foreach(var stale in profile.ExtensionPopups.Keys.Where(k=>!installed.Any(e=>e.Id==k)).ToArray())profile.ExtensionPopups.Remove(stale);
        Send(new{kind="extensions",items=installed.Select(e=>new{e.Id,e.Name,e.IsEnabled,popup=profile.ExtensionPopups.ContainsKey(e.Id)})});
    }
    // Returns the container names that failed ("" is the main profile).
    static async Task<List<string>> ClearEachProfile(Func<string,Task> clear,IEnumerable<string> names=null){
        var failed=new List<string>();
        foreach(var name in (names??Containers.Prepend("")).ToList()){
            try{await clear(name);}
            catch(Exception ex)when(ex is not (OperationCanceledException or OutOfMemoryException)){
                failed.Add(name);
            }
        }
        return failed;
    }
    Task<List<string>> ClearProfiles(CoreWebView2BrowsingDataKinds kinds,DateTime since,DateTime until,IEnumerable<string> names=null){
        return ClearEachProfile(async name=>{
            if(Locked||closing)throw new OperationCanceledException();
            var path=ContainerPath(root,name);
            var active=Windows().FirstOrDefault(w=>!w.Private&&w.container==name&&w.user!=null);
            if(active!=null){
                await active.user.ClearBrowsingDataAsync(kinds,since,until);
                return;
            }
            if(!Directory.Exists(path))return;
            using var view=new WebView2{Visible=false};
            Controls.Add(view);
            var regular=Windows().FirstOrDefault(w=>!w.Private&&w.container==name)
                ??Windows().FirstOrDefault(w=>!w.Private)??this;
            var env=await CoreWebView2Environment.CreateAsync(null,path,regular.WebOptions(false));
            await view.EnsureCoreWebView2Async(env);
            await view.CoreWebView2.Profile.ClearBrowsingDataAsync(kinds,since,until);
        },names);
    }
    async Task Clear(JsonObject m)
    {
        DateTime now=DateTime.UtcNow;
        var since=now.AddMinutes(-Math.Clamp(m["minutes"]?.GetValue<int>()??0,0,43200));
        if(since==now)since=DateTime.UnixEpoch;
        DateTime until=now;
        if(DateTime.TryParse(m["from"]?.ToString(),out var first))since=first.ToUniversalTime();
        if(DateTime.TryParse(m["to"]?.ToString(),out var last))until=last.AddDays(1).ToUniversalTime();
        if(until<=since)throw new InvalidDataException("Check the selected time range.");
        var kinds=(CoreWebView2BrowsingDataKinds)0;
        bool Selected(string key)=>m[key]?.GetValue<bool>()==true;
        if(Selected("history"))kinds|=CoreWebView2BrowsingDataKinds.BrowsingHistory;
        if(Selected("downloads"))kinds|=CoreWebView2BrowsingDataKinds.DownloadHistory;
        if(Selected("cookies"))kinds|=CoreWebView2BrowsingDataKinds.Cookies;
        if(Selected("cache"))kinds|=CoreWebView2BrowsingDataKinds.DiskCache;
        if(Selected("storage"))kinds|=CoreWebView2BrowsingDataKinds.AllDomStorage;
        if(Selected("autofill"))kinds|=CoreWebView2BrowsingDataKinds.GeneralAutofill;
        if(kinds==0 && !Selected("permissions")){Log("Select at least one item.");return;}
        if(!Confirm(Selected("cookies")?"Clear the selected browsing data in the main profile and all containers? Cookies may sign you out.":"Clear the selected browsing data in the main profile and all containers?"))return;
        var failed=kinds==0?new List<string>():await ClearProfiles(kinds,since,until);
        if(Locked||closing)return;
        if(Selected("history")){
            profile.History.RemoveAll(x=>x.When>=since && x.When<=until);
            // Session restore has no timestamps, so it is only cleared for All time or an explicit request.
            bool everything=(since==DateTime.UnixEpoch && until>=now) || Selected("session");
            if(everything){profile.Session.Clear();profile.Recovery.Clear();}
            // Recently closed tabs live per window; every window sharing this profile applies the same range.
            foreach(var w in Application.OpenForms.OfType<Browser>().Where(w=>w.root==root&&w.profile==profile).Append(this).Distinct())
                w.FilterClosed(since,until,everything);
        }
        if(Selected("downloads"))profile.Downloads.RemoveAll(x=>x.When>=since && x.When<=until);
        if(Selected("permissions"))profile.Permissions.Clear();
        Save();Log(failed.Count==0?"Selected browsing data cleared":"Some browser data could not be cleared in "+string.Join(", ",failed.Select(n=>n==""?"Main":n))+".");State();
    }
    internal void FilterClosed(DateTime since,DateTime until,bool everything){
        var keep=closed.Where(x=>ClosedKeep(x.When,since,until,everything)).Reverse().ToArray();
        closed.Clear();
        foreach(var item in keep)closed.Push(item);
    }
}
