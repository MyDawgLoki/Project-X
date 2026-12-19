sealed partial class Browser
{
    async Task Transport(Page page,string op)
    {
        if(page.Core==null || page.Sleeping || Mode=="Lockdown"){Log("Open an active media tab first.");return;}
        if(op is not ("prev" or "rewind" or "play" or "advance" or "next" or "back10" or "forward10"))return;
        string result=await page.Core.ExecuteScriptAsync($$"""
          (()=>{
            const action='{{op}}';
            {{FindMedia}}
            const root=v?.closest('[data-px-native],#movie_player,.video-js,.plyr')||document;
            const available=b=>!b.disabled && b.getAttribute('aria-disabled')!=='true';
            if(action==='next'||action==='prev'){
              const selector=action==='next'
                ?'.ytp-next-button,[data-testid="control-button-skip-forward"],button[aria-label="Next" i],button[aria-label="Next track" i],.next-button,.skipControl__next'
                :'.ytp-prev-button,[data-testid="control-button-skip-back"],button[aria-label="Previous" i],button[aria-label="Previous track" i],.previous-button,.skipControl__previous';
              const button=[...root.querySelectorAll(selector)].find(available);
              if(!button)return false;
              button.click();return true;
            }
            if(!v)return false;
            if(v.hasAttribute('data-project-x-view')){
              const selector=({
                play:'.ytp-play-button,.vjs-play-control,[data-plyr="play"],[data-testid="control-button-playpause"]',
                back10:'.vjs-skip-backward-10,[data-plyr="rewind"],button[aria-label="Rewind 10 seconds" i]',
                forward10:'.vjs-skip-forward-10,[data-plyr="fast-forward"],button[aria-label="Forward 10 seconds" i]'
              })[action];
              const button=selector&&[...root.querySelectorAll(selector)].find(available);
              if(button){button.click();return true}
            }
            if(action==='play')(v.paused||v.ended)?v.play().catch(()=>{}):v.pause();
            else v.currentTime=Math.max(0,Math.min(v.duration||Infinity,v.currentTime+({advance:5,rewind:-5,back10:-10,forward10:10})[action]));
            return true;
          })()
          """);
        if(result!="true")Log("This site has no accessible control for that action.");
    }
    const string FindMedia="""
        const list=[...document.querySelectorAll('video,audio')];
        const v=document.querySelector('video[data-project-x-view]') ||
          list.find(x=>!x.paused&&!x.ended) || list.find(x=>x.currentTime>0&&!x.ended) || list[0];
        """;
    bool readingPlayback;
    async Task Playback(Page page)
    {
        if(readingPlayback||page.Core==null||page.Sleeping||Mode=="Lockdown")return;
        readingPlayback=true;
        try{
            var result=await page.Core.ExecuteScriptAsync("(()=>{"+FindMedia+"return v?!v.paused&&!v.ended:null})()");
            if(!Locked&&pages.Contains(page)&&page.Core!=null)
                Send(new{kind="playback",page.Id,playing=result=="true" || (result=="null"&&page.Core.IsDocumentPlayingAudio)});
        }catch(InvalidOperationException){}finally{readingPlayback=false;}
    }
    const string ClearPlayer="""
        document.getElementById('project-x-player-style')?.remove();
        for(const v of document.querySelectorAll('video[data-project-x-view]')){
          if(v.hasAttribute('data-px-added-controls'))v.controls=false;
          v.removeAttribute('data-px-added-controls');
          v.removeAttribute('data-project-x-view');
        }
        document.querySelector('[data-px-toolbar]')?.removeAttribute('data-px-toolbar');
        for(const n of document.querySelectorAll('[data-px-native]'))n.removeAttribute('data-px-native');
        document.documentElement.removeAttribute('data-px-hover');
        window.dispatchEvent(new Event('resize'));
        """;
    Form floating;
    Page media;
    // Blank tab opened while the video is popped out. Removed on return if still unused.
    Page placeholder;
    void ReturnPlayer()
    {
        if(floating==null)return;
        var frame=floating;
        floating=null;
        var page=media;
        media=null;
        if(page?.View!=null && !page.View.IsDisposed){
            page.View.Visible=false;
            page.View.Dock=DockStyle.None;
            Controls.Add(page.View);
            if(page.Core!=null)_=page.Core.ExecuteScriptAsync(ClearPlayer);
        }
        var spare=placeholder;
        placeholder=null;
        if(spare!=null && spare!=page && pages.Contains(spare) && spare.View==null && spare.Url=="" &&
           page!=null && pages.Contains(page)){
            pages.Remove(spare);
            if(current==spare){current=page;page.Last=Environment.TickCount64;}
        }
        frame.Dispose();
        ShowPage();
        State();
    }
    async Task PopPlayer()
    {
        if(floating!=null){ReturnPlayer();return;}
        var page=current;
        if(page?.Core==null || !Native.Valid(page.Url)){Log("Open a video first");return;}
        var ok=await page.Core.ExecuteScriptAsync(PopScriptFor(Ext("extNativePip")));
        if(page!=current || Locked || page.Core==null || floating!=null){
            if(page.Core!=null && media!=page)await page.Core.ExecuteScriptAsync(ClearPlayer);
            return;
        }
        if(ok is not ("\"native\"" or "\"custom\"")){Log("No accessible video found.");return;}
        Float(page,ok=="\"native\"");
        await NewPage();
        if(floating!=null&&media==page)placeholder=current;
    }
    // Selectors for platform players that draw their own controls. The whole container is popped out
    // so the site's own play, timeline, volume, captions, settings and quality controls stay usable.
    internal const string NativePlayers="#movie_player,.html5-video-player,.video-js,.plyr,[data-a-target=\"video-player\"],.video-player,.vp-player-inner,.player,.watch-video--player-view,.webPlayerUIContainer,.atvwebplayersdk-overlays-container,[data-testid=\"player\"],.jwplayer,.shaka-video-container,.bitmovinplayer-container,.btm-media-client,.vjs-tech-container,.media-player,.player-container";
    internal const string PopScript="(()=>{const nativeSelectors="+"'"+NativePlayers+"'"+";"+"""
            const videos=[...document.querySelectorAll('video')];
            const v=videos.find(x=>!x.paused) || videos.find(x=>x.currentTime>0) || videos[0];
            if(!v)return false;
            document.getElementById('project-x-player-style')?.remove();
            for(const n of document.querySelectorAll('[data-px-native]'))n.removeAttribute('data-px-native');
            const style=document.createElement('style');
            style.id='project-x-player-style';
            v.setAttribute('data-project-x-view','');
            const vr=v.getBoundingClientRect();
            const controlish=el=>[...el.querySelectorAll('button,[role=button],[role=slider],input[type=range],.ytp-chrome-bottom,[class*=control i],[class*=Control],[data-testid*=control i]')]
              .filter(b=>!v.contains(b)&&b!==v);
            const hasControls=el=>el.matches('#movie_player,.html5-video-player')?!!el.querySelector('.ytp-chrome-bottom'):controlish(el).length>0;
            const big=el=>{const r=el.getBoundingClientRect();return r.width>=vr.width*.8&&r.height>=vr.height*.8&&r.width<=innerWidth*1.05+vr.width};
            // Prefer a known platform wrapper, then the nearest ancestor that encloses the video and its control bar.
            let player=null;
            for(let el=v.parentElement;el&&el!==document.body&&el!==document.documentElement;el=el.parentElement){
              if(el.matches(nativeSelectors)&&hasControls(el)&&big(el)){player=el;if(el.matches('#movie_player,.html5-video-player'))break;}
              if(player)break;
            }
            if(!player){
              let el=v.parentElement;
              for(let depth=0;el&&depth<5&&el!==document.body;depth++,el=el.parentElement){
                if(!big(el))break;
                const buttons=controlish(el).filter(b=>/play|pause|volume|mute|seek|fullscreen|caption|subtitle|setting|progress|timeline|scrub/i.test((b.getAttribute('aria-label')||'')+' '+(b.className?.baseVal??b.className??'')+' '+(b.getAttribute('data-testid')||'')));
                if(buttons.length>=2){player=el;break;}
              }
            }
            if(player&&NATIVE_PIP){
              player.setAttribute('data-px-native','');
              style.textContent=[
                'html,body{overflow:hidden!important;background:#000!important;scrollbar-width:none!important}',
                '::-webkit-scrollbar{display:none!important}',
                'body *:not([data-px-native]):not([data-px-native] *){visibility:hidden!important}',
                '*:has([data-px-native]){transform:none!important;filter:none!important;perspective:none!important;contain:none!important;will-change:auto!important;clip-path:none!important;overflow:visible!important;opacity:1!important}',
                '[data-px-native]{visibility:visible!important;position:fixed!important;inset:0!important;left:0!important;top:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;min-width:0!important;min-height:0!important;margin:0!important;padding:0!important;transform:none!important;background:#000!important;z-index:2147483647!important}',
                '[data-px-native] .html5-video-container{width:100%!important;height:100%!important}',
                '[data-px-native] video[data-project-x-view]{position:absolute!important;left:0!important;top:0!important;width:100%!important;height:100%!important;max-width:none!important;max-height:none!important;object-fit:contain!important;transform:none!important}'
              ].join('\n');
              document.head.append(style);
              window.dispatchEvent(new Event('resize'));
              return 'native';
            }
            if(!v.controls){
              v.setAttribute('data-px-added-controls','');v.controls=true;
            }
            style.textContent=[
              'html,body{overflow:hidden!important;background:#000!important;scrollbar-width:none!important}',
              '::-webkit-scrollbar{display:none!important}',
              'body *{visibility:hidden!important}',
              '*:has(video[data-project-x-view]){transform:none!important;filter:none!important;perspective:none!important;contain:none!important;will-change:auto!important;clip-path:none!important;overflow:visible!important;opacity:1!important}',
              'video[data-project-x-view]{visibility:visible!important;position:fixed!important;inset:0!important;width:100vw!important;height:100vh!important;max-width:none!important;max-height:none!important;margin:0!important;transform:none!important;background:#000!important;object-fit:contain!important;z-index:2147483647!important}',
              'html:not([data-px-hover]) video[data-project-x-view]::-webkit-media-controls{display:none!important}',
              'html[data-px-hover] video[data-project-x-view]::-webkit-media-controls-panel{opacity:1!important}',
            ].join('\n');
            document.head.append(style);return 'custom';
          })()
          """;
    // Settings > Extensions > Native-Controls Picture-in-Picture. Off always uses the classic Project-X bar.
    internal static string PopScriptFor(bool native)=>PopScript.Replace("NATIVE_PIP",native?"true":"false");
    void Float(Page page,bool nativeControls)
    {
        media=page;
        var player=new PlayerFrame(this){TopMost=true,Size=new Size(660,374),
            FormBorderStyle=FormBorderStyle.None,StartPosition=FormStartPosition.CenterScreen,BackColor=Color.Black,Text="Project-X   /   "+Site};
        floating=player;
        // Rounded Windows 11 corners on the pop-out, while the video itself drops the tab's rounded viewport region.
        player.HandleCreated+=(_,_)=>Corner(player.Handle,true);
        var bar=new FlowLayoutPanel{Visible=false,Height=36,BackColor=Color.FromArgb(18,24,22),WrapContents=false};
        Button ActionButton(string label,string action,int width=40){
            var button=new Button{Text=label,Width=width,Height=30,FlatStyle=FlatStyle.Flat,ForeColor=Color.White,
                AccessibleName=action,Margin=new Padding(1,3,1,3)};
            button.FlatAppearance.BorderSize=0;
            button.Click+=async (_,_)=>{
                if(action=="Return"){ReturnPlayer();return;}
                if(media!=page)return;
                try{await Transport(page,action);}catch(InvalidOperationException){}
            };
            bar.Controls.Add(button);
            return button;
        }
        // Native platform controls replace Project-X's playback bar. Only a small Return pill remains.
        Button previous=null,toggle=null,following=null;
        ComboBox speed=null;
        string[] rates={"0.5","1","1.25","1.5","2"};
        if(!nativeControls){
            previous=ActionButton("|\u25C0","prev");
            previous.AccessibleName="Previous track";
            ActionButton("\u221210","back10").AccessibleName="Rewind 10 seconds";
            toggle=ActionButton("\u25B6","play");
            ActionButton("+10","forward10").AccessibleName="Forward 10 seconds";
            following=ActionButton("\u25B6|","next");
            following.AccessibleName="Next track";
            speed=new ComboBox{Width=62,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Playback speed",Margin=new Padding(2,6,2,2)};
            speed.Items.AddRange(rates.Select(x=>x+"x").ToArray());
            var chooser=speed;
            speed.SelectionChangeCommitted+=async (_,_)=>{
                if(media!=page||page.Core==null||chooser.SelectedIndex<0)return;
                try{await page.Core.ExecuteScriptAsync("(()=>{const v=document.querySelector('video[data-project-x-view]');if(v)v.playbackRate="+rates[chooser.SelectedIndex]+"})()");}
                catch(InvalidOperationException){}
            };
            bar.Controls.Add(speed);
        }
        var back=ActionButton("Return","Return",65);
        back.AccessibleName="Return video to tab";
        if(nativeControls){
            bar.Height=28;back.Height=24;back.Margin=new Padding(2);
            bar.BackColor=Color.FromArgb(18,24,22);
        }
        bar.Width=bar.Controls.Cast<Control>().Sum(c=>c.Width+c.Margin.Horizontal);
        player.MinimumSize=nativeControls?new Size(320,180):new Size(bar.Width+36,210);
        var surface=new PlayerSurface(player,bar){NativeControls=nativeControls};
        player.NativeControls=nativeControls;
        surface.FormClosing+=(_,e)=>{
            if(e.CloseReason==CloseReason.UserClosing && floating==player){e.Cancel=true;BeginInvoke(ReturnPlayer);}
        };
        RoundView(page.View,false);
        page.View.Dock=DockStyle.Fill;
        player.Controls.Add(page.View);player.Controls.Add(bar);
        bar.BringToFront();
        page.View.Visible=true;
        var timer=new System.Windows.Forms.Timer{Interval=40};
        long next=0;
        bool pending=false,wasHover=false;
        timer.Tick+=async (_,_)=>{
            if(floating!=player||page.Core==null)return;
            player.RefreshTrim();
            bool hover=player.ClientRectangle.Contains(player.PointToClient(Cursor.Position))||surface.Capture||speed?.DroppedDown==true;
            if(hover){
                int top=Math.Max(player.Padding.Top,surface.Grip)+4;
                bar.Location=nativeControls
                    ?new Point(player.ClientSize.Width-bar.Width-Math.Max(player.Padding.Right,surface.Grip)-6,top)
                    :new Point((player.ClientSize.Width-bar.Width)/2,top);
                bar.ForeColor=player.Accent;
                foreach(Control control in bar.Controls)if(control is Button)control.ForeColor=bar.ForeColor;
            }
            bar.Visible=hover;
            surface.Sync();
            if(hover!=wasHover){
                wasHover=hover;next=0;
                _=page.Core.ExecuteScriptAsync("document.documentElement.toggleAttribute('data-px-hover',"+(hover?"true":"false")+")");
            }
            if(pending||Environment.TickCount64<next)return;
            next=Environment.TickCount64+(hover?250:900);
            pending=true;
            try{
                var status=await page.Core.ExecuteScriptAsync("""
                    (()=>{const v=document.querySelector('video[data-project-x-view]');
                      const root=v?.closest('#movie_player,.video-js,.plyr')||document;
                      const has=q=>[...root.querySelectorAll(q)].some(b=>!b.disabled&&b.getAttribute('aria-disabled')!=='true');
                      return v?[v.paused||v.ended,v.playbackRate,
                        has('.ytp-prev-button,[data-testid="control-button-skip-back"],button[aria-label="Previous" i],button[aria-label="Previous track" i],.previous-button,.skipControl__previous'),
                        has('.ytp-next-button,[data-testid="control-button-skip-forward"],button[aria-label="Next" i],button[aria-label="Next track" i],.next-button,.skipControl__next')]:null})()
                    """);
                if(floating!=player)return;
                if(status=="null"){ReturnPlayer();return;}
                var info=JsonNode.Parse(status);
                if(info is not JsonArray a || a.Count!=4 || nativeControls)return;
                bool paused=a[0].GetValue<bool>();
                toggle.Text=paused?"\u25B6":"\u275A\u275A";
                toggle.AccessibleName=paused?"Play":"Pause";
                if(!speed.DroppedDown)speed.SelectedIndex=Array.IndexOf(rates,a[1].ToString());
                previous.Enabled=a[2].GetValue<bool>();
                following.Enabled=a[3].GetValue<bool>();
            }catch(Exception ex) when(ex is InvalidOperationException or JsonException or FormatException or OverflowException){}
            finally{pending=false;}
        };
        player.Disposed+=(_,_)=>timer.Dispose();
        player.FormClosing+=(_,e)=>{if(floating==player){e.Cancel=true;BeginInvoke(ReturnPlayer);}};
        player.RefreshTrim();
        player.Show();surface.Sync();surface.Show(player);timer.Start();
    }
    // WebView2 owns a separate HWND. An owned input surface lets Windows deliver
    // drags over the video without intercepting playback buttons or the timeline.
    sealed class PlayerSurface : Form
    {
        readonly Form frame;
        readonly Control controls;
        Rectangle previousBar,previousTimeline;
        Size previousSize;
        bool previousNative;
        // With native platform controls only the border and a thin top strip move or resize the window.
        // Everything else passes through so the site's own controls stay clickable.
        public bool NativeControls {get;set;}
        public int Strip=>Math.Max(14,frame.DeviceDpi/6);
        int hit;
        Point origin;
        Rectangle initial;
        public int Grip=>Math.Max(7,frame.DeviceDpi/12);
        protected override bool ShowWithoutActivation=>true;
        public PlayerSurface(Form frame,Control controls){
            this.frame=frame;
            this.controls=controls;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            ShowInTaskbar=false;
            TopMost=true;
            BackColor=Color.Black;
            Opacity=.005;
            frame.LocationChanged+=(_,_)=>Sync();
            frame.SizeChanged+=(_,_)=>Sync();
        }
        public void Sync(){
            if(IsDisposed||frame.IsDisposed||frame.WindowState==FormWindowState.Minimized)return;
            if(Bounds!=frame.Bounds)Bounds=frame.Bounds;
            var bar=controls.Visible?controls.Bounds:Rectangle.Empty;
            int g=Grip;
            int bottom=Math.Max(g,frame.Padding.Bottom);
            int height=Math.Min(Height/3,(int)Math.Ceiling(78*frame.DeviceDpi/96d));
            var timeline=controls.Visible?new Rectangle(g,Height-bottom-height,Width-2*g,height+bottom-g):Rectangle.Empty;
            if(NativeControls)timeline=Rectangle.Empty;
            if(previousSize==Size&&previousBar==bar&&previousTimeline==timeline&&previousNative==NativeControls)return;
            previousSize=Size;previousBar=bar;previousTimeline=timeline;previousNative=NativeControls;
            var area=new Region(ClientRectangle);
            if(NativeControls){
                int top=Math.Max(g,Math.Min(Strip,Height/4));
                area.Exclude(Rectangle.FromLTRB(g,top,Math.Max(g,Width-g),Math.Max(top,Height-g)));
            }
            if(!bar.IsEmpty)area.Exclude(bar);
            if(!timeline.IsEmpty)area.Exclude(timeline);
            Region=area;
        }
        public int Hit(Point p){
            int x=p.X<Grip?1:p.X>=Width-Grip?2:0;
            int y=p.Y<Grip?4:p.Y>=Height-Grip?8:0;
            return x|y;
        }
        public Rectangle DragBounds(Rectangle start,int sides,int dx,int dy){
            if(sides==0){start.Offset(dx,dy);return start;}
            int l=start.Left,r=start.Right,t=start.Top,b=start.Bottom;
            if((sides&1)!=0)l=Math.Min(l+dx,r-frame.MinimumSize.Width);
            if((sides&2)!=0)r=Math.Max(r+dx,l+frame.MinimumSize.Width);
            if((sides&4)!=0)t=Math.Min(t+dy,b-frame.MinimumSize.Height);
            if((sides&8)!=0)b=Math.Max(b+dy,t+frame.MinimumSize.Height);
            return Rectangle.FromLTRB(l,t,r,b);
        }
        protected override void OnMouseDown(MouseEventArgs e){
            if(e.Button!=MouseButtons.Left)return;
            hit=Hit(e.Location);
            initial=frame.Bounds;
            origin=Cursor.Position;
            Capture=true;
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(Capture&&e.Button==MouseButtons.Left){
                var p=Cursor.Position;
                frame.Bounds=DragBounds(initial,hit,p.X-origin.X,p.Y-origin.Y);
            }else Cursor=Hit(e.Location) switch {
                1 or 2=>Cursors.SizeWE,4 or 8=>Cursors.SizeNS,
                5 or 10=>Cursors.SizeNWSE,6 or 9=>Cursors.SizeNESW,_=>Cursors.SizeAll
            };
        }
        protected override void OnMouseUp(MouseEventArgs e){Capture=false;}
    }
    sealed class PlayerFrame : Form
    {
        readonly Browser browser;
        public Color Accent {get;private set;}
        public bool NativeControls {get;set;}
        public PlayerFrame(Browser owner){
            browser=owner;
            DoubleBuffered=true;
            ResizeRedraw=true;
        }
        bool Rgb=>browser.On("rgb");
        string Effect=>Rgb||browser.Opt("frame")=="RGB"?"Spectrum":
            browser.Opt("frame")=="Neon"?"Static":browser.Opt("effect","Colorflow");
        Color ThemeColor(string key,string fallback){
            string value=browser.Opt(key,fallback);
            return ColorTranslator.FromHtml(System.Text.RegularExpressions.Regex.IsMatch(value,@"^#[0-9a-fA-F]{6}$")?value:fallback);
        }
        public void RefreshTrim(){
            Accent=ThemeColor("accent","#2cf91d");
            int width=Effect=="Off"?0:Math.Max(Rgb?2:0,browser.Num("width",2,0,12));
            if(Padding.All!=width)Padding=new Padding(width);
            if(width>0)Invalidate(false);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            int d=Padding.Left,w=ClientSize.Width,h=ClientSize.Height;
            if(d<=0||w<=2*d||h<=2*d)return;
            var second=ThemeColor("second","#00f9ca");
            var dark=Color.FromArgb(6,23,16);
            Color[] colors=Effect switch{
                "Spectrum"=>Array.ConvertAll(new[]{"#ff3355","#feaa10","#70ff14","#00ecff","#3760ff","#c921fe","#ff3355"},ColorTranslator.FromHtml),
                "Colorflow"=>[Color.FromArgb(20,53,35),Accent,Color.FromArgb(17,68,37),second,Color.FromArgb(20,53,35)],
                "Wave"=>[Accent,second,Accent,second,Accent],
                "Dual flow"=>[Accent,dark,Accent,dark,Accent],
                "Comet"=>[dark,Accent,dark,dark,dark],
                "Gradient"=>[Accent,second,Accent],
                _=>[Accent,Accent]
            };
            double phase=Environment.TickCount64/100000d*Math.Max(Rgb?24:0,browser.Num("speed",22,0,100));
            if(!Rgb&&!browser.On("motion",true))phase=0;
            if(browser.Opt("direction")=="Counterclockwise")phase=-phase;
            if(browser.Opt("direction")=="Alternate")phase=3*Math.Sin(phase);
            if(Effect=="Gradient")phase=0;
            double light=Rgb?1:browser.Num("opacity",100,0,100)*browser.Num("brightness",100,0,100)/10000d;
            if(Effect=="Breathing")light*=.65+.35*Math.Sin(phase*5);
            if(Effect=="Pulse")light*=.3+.7*Math.Abs(Math.Sin(phase*8));
            Color Sample(double x,double y){
                double angle=(Math.Atan2(y-h*.5,x-w*.5)-phase)/Math.Tau;
                double f=(angle-Math.Floor(angle))*(colors.Length-1);
                int i=Math.Min(colors.Length-2,(int)f);
                var a=colors[i];var b=colors[i+1];
                int Mix(int l,int r)=>(int)((l+(r-l)*(f-i))*light);
                return Color.FromArgb(Mix(a.R,b.R),Mix(a.G,b.G),Mix(a.B,b.B));
            }
            void Edge(Rectangle r,bool vertical){
                var blend=new System.Drawing.Drawing2D.ColorBlend(65);
                for(int i=0;i<=64;i++){
                    float t=i/64f;
                    blend.Positions[i]=t;
                    blend.Colors[i]=Sample(r.X+r.Width*(vertical?.5:t),r.Y+r.Height*(vertical?t:.5));
                }
                using var brush=new System.Drawing.Drawing2D.LinearGradientBrush(r,Color.Black,Color.Black,vertical?90f:0f);
                brush.InterpolationColors=blend;
                e.Graphics.FillRectangle(brush,r);
            }
            Edge(new(0,0,w,d),false);Edge(new(0,h-d,w,d),false);
            Edge(new(0,d,d,h-2*d),true);Edge(new(w-d,d,d,h-2*d),true);
        }
    }
}
