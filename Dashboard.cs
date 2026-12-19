using static Native;
sealed partial class Browser
{
    void RemoveTransient(string path)
    {
        if(path==null || !Guid.TryParseExact(Path.GetFileName(path),"N",out _))return;
        string parent=Path.GetFullPath(Path.Combine(root,"Transient"));
        if(Path.GetDirectoryName(Path.GetFullPath(path))!=parent)return;
        try{
            if(!Directory.Exists(path) || File.GetAttributes(parent).HasFlag(FileAttributes.ReparsePoint) ||
                File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))return;
            Directory.Delete(path,true);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void CleanTransient()
    {
        string dir=Path.Combine(root,"Transient");
        if(Owner==null && Directory.Exists(dir))
            foreach(string path in Directory.GetDirectories(dir))RemoveTransient(path);
    }
    async Task DisposePrivate(Page p)
    {
        var view=p.View;
        if(view==null||view.IsDisposed)return;
        view.Visible=false;
        // Only wipe data that lives in this tab's own temporary environment, never the regular profile.
        bool isolated=p.PrivateEngine!=null && p.PrivatePath!=null && p.Core?.Environment==p.PrivateEngine &&
            p.Core.Profile.IsInPrivateModeEnabled;
        try{
            if(p.Core!=null){
                p.Core.Stop();
                if(isolated){
                    p.Core.CookieManager.DeleteAllCookies();
                    await p.Core.Profile.ClearBrowsingDataAsync();
                }
            }
        }catch(Exception e) when(e is InvalidOperationException or COMException or ArgumentException){}
        finally{view.Dispose();p.View=null;if(p.PrivatePath!=null)RemoveTransient(p.PrivatePath);}
    }
    static async Task PreparePrivate(CoreWebView2 c)
    {
        if(!c.Profile.IsInPrivateModeEnabled)throw new InvalidOperationException("Private mode unavailable.");
        c.Settings.AreDefaultContextMenusEnabled=false;
        c.Settings.AreDefaultScriptDialogsEnabled=false;
        c.Settings.IsBuiltInErrorPageEnabled=false;
        c.Settings.IsGeneralAutofillEnabled=false;
        c.Settings.IsPasswordAutosaveEnabled=false;
        await c.CallDevToolsProtocolMethodAsync("Network.setCacheDisabled","{\"cacheDisabled\":true}");
        await c.CallDevToolsProtocolMethodAsync("Network.setBypassServiceWorker","{\"bypass\":true}");
        await c.AddScriptToExecuteOnDocumentCreatedAsync("""
          (()=>{
            const hide=(obj,key,value)=>{try{Object.defineProperty(obj,key,{configurable:false,get:()=>value,set:()=>{}})}catch{}};
            hide(Document.prototype,'cookie','');
            hide(Navigator.prototype,'cookieEnabled',false);
            for(const key of ['cookieStore','localStorage','sessionStorage','indexedDB','caches','SharedWorker','openDatabase'])hide(window,key,undefined);
            hide(Navigator.prototype,'serviceWorker',undefined);
            hide(Navigator.prototype,'storage',undefined);
            // Dedicated workers stay available for compatibility. Their storage stays in this tab's
            // temporary InPrivate environment, which is deleted when the tab closes.
          })()
          """);
        // WebView2 can omit Set-Cookie from the response headers exposed to the host.
        void PurgeCookies(){
            try{c.CookieManager.DeleteAllCookies();}
            catch(Exception e) when(e is InvalidOperationException or COMException){}
        }
        c.WebResourceResponseReceived+=(_,_)=>PurgeCookies();
        c.NavigationCompleted+=(_,_)=>PurgeCookies();
    }
    void SendTiles()=>Send(new{kind="tiles",items=profile.Tiles});
    static string Thumbnail(Stream input)
    {
        using var image=Image.FromStream(input,false,true);
        if(image.Width>8192||image.Height>8192)throw new InvalidDataException("Choose a smaller image.");
        using var bitmap=new Bitmap(96,96);
        using var g=Graphics.FromImage(bitmap);
        g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        double ratio=96d/Math.Max(image.Width,image.Height);
        int w=Math.Max(1,(int)(image.Width*ratio)), h=Math.Max(1,(int)(image.Height*ratio));
        g.DrawImage(image,(96-w)/2,(96-h)/2,w,h);
        using var output=new MemoryStream();
        bitmap.Save(output,System.Drawing.Imaging.ImageFormat.Png);
        return "data:image/png;base64,"+Convert.ToBase64String(output.ToArray());
    }
    void SetLogo(Tile tile,string image)
    {
        int i=profile.Tiles.FindIndex(t=>ReferenceEquals(tile,t));
        if(i<0 || tile.Custom || closing || Locked || tile.Image==image)return;
        profile.Tiles[i]=tile with{Image=image};Save();SendTiles();
    }
    readonly SemaphoreSlim iconLoads=new(4);
    bool PinnedOrigin(string origin)=>origin!=""&&profile.Options["apps"] is JsonArray apps&&
        apps.Any(a=>a is JsonArray pair&&pair.Count==2&&Origin(pair[1]?.ToString())==origin);
    void CacheSidebarIcon(string origin,string image){
        if(closing||Locked||Private||!PinnedOrigin(origin)||image.Length>65536)return;
        if(profile.SidebarIcons.GetValueOrDefault(origin)!=image){
            profile.SidebarIcons[origin]=image;
            SaveSoon();
        }
        Send(new{kind="sidebarIcon",origin,image});
    }
    async Task LoadSidebarIcon(string value){
        var origin=Origin(value);
        if(IsPrivate(current)||Locked||!PinnedOrigin(origin))return;
        if(profile.SidebarIcons.TryGetValue(origin,out var saved)){
            Send(new{kind="sidebarIcon",origin,image=saved});return;
        }
        var uri=new Uri(origin);
        if(test||!PublicDestination(uri)||!uri.IsDefaultPort||On("requireVpn")||!DirectAllowed)return;
        await iconLoads.WaitAsync();
        try{
            using var client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
                Timeout=TimeSpan.FromSeconds(5),MaxResponseContentBufferSize=512*1024};
            foreach(var host in new[]{uri.IdnHost,"www."+uri.IdnHost}){
                if(host!=uri.IdnHost&&(uri.IdnHost.Count(c=>c=='.')!=1||!uri.IsDefaultPort))break;
                if(closing||IsPrivate(current)||!DirectAllowed||On("requireVpn")||!PinnedOrigin(origin)||blocked(host,"")!=0)return;
                var icon=new UriBuilder(uri){Host=host,Path="/favicon.ico"}.Uri;
                using var response=await client.GetAsync(icon);
                if(!response.IsSuccessStatusCode)continue;
                using var stream=await response.Content.ReadAsStreamAsync();
                string image;
                try{image=Thumbnail(stream);}
                catch(ArgumentException){
                    stream.Position=0;
                    using var ico=new Icon(stream,32,32);
                    using var bmp=ico.ToBitmap();
                    using var png=new MemoryStream();
                    bmp.Save(png,System.Drawing.Imaging.ImageFormat.Png);
                    png.Position=0;image=Thumbnail(png);
                }
                if(!IsPrivate(current)&&DirectAllowed)CacheSidebarIcon(origin,image);
                return;
            }
        }catch(Exception e) when(e is HttpRequestException or TaskCanceledException or IOException or ArgumentException or OutOfMemoryException or ExternalException or NotSupportedException){}
        finally{iconLoads.Release();}
    }
    async Task CaptureIcon(Page p)
    {
        if(IsPrivate(p)||!Valid(p.Url)||p.Core==null)return;
        string origin=new Uri(p.Url).GetLeftPart(UriPartial.Authority);
        var tiles=profile.Tiles.Where(t=>!t.Custom && new Uri(t.Url).GetLeftPart(UriPartial.Authority)==origin).ToArray();
        if(tiles.Length==0&&!PinnedOrigin(origin))return;
        try{
            using var stream=await p.Core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if(stream==null || !pages.Contains(p) || !Valid(p.Url) || new Uri(p.Url).GetLeftPart(UriPartial.Authority)!=origin)return;
            string image=Thumbnail(stream);
            if(PinnedOrigin(origin))CacheSidebarIcon(origin,image);
            foreach(var tile in tiles)SetLogo(tile,image);
        }catch(Exception e) when(e is InvalidOperationException or COMException or ArgumentException or IOException or OutOfMemoryException){}
    }
    async Task DefaultLogo(Tile tile)
    {
        if(test||!NetworkAllowed||On("requireVpn")||Private)return;
        var uri=new Uri(tile.Url);
        if(On("filter",true)&&blocked(uri.IdnHost,"")!=0)return;
        try{
            using var client=new HttpClient(new HttpClientHandler{UseCookies=false,AllowAutoRedirect=false}){
                Timeout=TimeSpan.FromSeconds(6),MaxResponseContentBufferSize=512*1024};
            var bytes=await client.GetByteArrayAsync(new Uri(uri,"/favicon.ico"));
            using var stream=new MemoryStream(bytes);
            SetLogo(tile,Thumbnail(stream));
        }catch(Exception e) when(e is HttpRequestException or TaskCanceledException or IOException or ArgumentException or OutOfMemoryException){}
    }
    async Task TileCommand(string op,string value,string name,int index,int at,Page source=null)
    {
        var list=profile.Tiles;
        if(op=="add"){
            string url=value.Trim();
            if(!url.Contains("://"))url="https://"+url;
            if(!Valid(url))throw new InvalidDataException("Enter an HTTPS website address.");
            var uri=new Uri(url);
            if(list.Any(t=>t.Url==uri.AbsoluteUri)){
                Log("This address is already pinned.");return;
            }
            name=name.Trim();
            var tile=new Tile(uri.AbsoluteUri,name==""?uri.IdnHost:name[..Math.Min(name.Length,48)]);
            list.Add(tile);
            Save();SendTiles();
            if(source!=null){
                Log("Pinned to dashboard");
                await CaptureIcon(source);
                if(!list.Any(t=>ReferenceEquals(t,tile)))return;
            }
            await DefaultLogo(tile);return;
        }
        if(index<0||index>=list.Count)return;
        var item=list[index];
        switch(op){
            case "rename":
                if(item.Url!=value)return;
                name=name.Trim();
                if(name.Length is 0 or >48 || name.Any(char.IsControl))
                    throw new InvalidDataException("Enter a tile name of 1 to 48 characters.");
                list[index]=item with{Name=name};
                break;
            case "remove":list.RemoveAt(index);break;
            case "move":
                if(at<0||at>=list.Count)return;
                list.RemoveAt(index);list.Insert(at,item);break;
            case "reset":
                list[index]=item with{Image="",Custom=false};
                Save();SendTiles();await DefaultLogo(list[index]);return;
            case "image":
                using(var d=new OpenFileDialog{Filter="Tile images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico"}){
                    if(d.ShowDialog(this)!=DialogResult.OK)return;
                    using var input=File.OpenRead(d.FileName);
                    if(input.Length>8*1024*1024)throw new InvalidDataException("Use an image under 8 MB.");
                    list[index]=item with{Image=Thumbnail(input),Custom=true};
                }break;
            default:return;
        }
        Save();SendTiles();
    }
}
