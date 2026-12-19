using static Native;
using System.Buffers.Binary;
using System.Net.Http.Headers;

sealed partial class Browser
{
    static readonly string[] Containers={"Personal","Work","Shopping"};
    static string ContainerPath(string root,string name)=>string.IsNullOrEmpty(name)
        ?Path.Combine(root,"Web"):Containers.Contains(name)?Path.Combine(root,"Containers",name)
        :throw new InvalidDataException("Choose a listed container.");
    void OpenContainer(string name){
        if(Private||IsPrivate(current))return;
        _=ContainerPath(root,name);
        var child=new Browser(root,false,test){profile=profile,container=name};
        child.Show(this);
    }
    static string Totp(string secret,long seconds){
        const string chars="ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var decoded=new List<byte>();
        int bits=0,buffer=0;
        foreach(char ch in secret.Replace(" ","").TrimEnd('=').ToUpperInvariant()){
            int val=chars.IndexOf(ch);
            if(val<0)throw new InvalidDataException("Use a Base32 setup key.");
            buffer=(buffer<<5)|val;bits+=5;
            if(bits>=8){bits-=8;decoded.Add((byte)(buffer>>bits));buffer&=(1<<bits)-1;}
        }
        if(decoded.Count<10||bits>=5||buffer!=0)throw new InvalidDataException("Invalid Base32 setup key.");
        Span<byte> counter=stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter,seconds/30);
        var key=decoded.ToArray();
        try{
            var hash=HMACSHA1.HashData(key,counter);
            var code=BinaryPrimitives.ReadUInt32BigEndian(hash.AsSpan(hash[^1]&15))&0x7fffffffu;
            return (code%1000000).ToString("D6",CultureInfo.InvariantCulture);
        }finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(CollectionsMarshal.AsSpan(decoded));}
    }
    void ShowCode(Login login){
        using var form=new Form{Text="Project-X · "+login.Site,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(340,118),MaximizeBox=false,MinimizeBox=false};
        var label=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=new Font("Segoe UI",17)};
        form.Controls.Add(label);
        using var clock=new System.Windows.Forms.Timer{Interval=500};
        void RefreshCode(){
            if(!vault.Open||Locked){form.Close();return;}
            long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            label.Text=Totp(login.Otp,now)+"\n"+(30-now%30)+" seconds remaining";
        }
        RefreshCode();clock.Tick+=(_,_)=>RefreshCode();clock.Start();form.ShowDialog(this);
    }
    static int BreachCount(string suffix,string body)=>BreachHits(suffix,body);
    async Task Breach(Login login){
        if(!Confirm("Check this password with Have I Been Pwned? Only the first five characters of its SHA-1 hash are sent. The service will see your IP address."))return;
        if(!DirectAllowed||blocked("api.pwnedpasswords.com","")!=0)throw new InvalidDataException("Breach lookup blocked by network policy.");
        byte[] bytes=Encoding.UTF8.GetBytes(login.Password);
        string hash;
        try{hash=Convert.ToHexString(SHA1.HashData(bytes));}finally{CryptographicOperations.ZeroMemory(bytes);}
        using var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){Timeout=TimeSpan.FromSeconds(12),MaxResponseContentBufferSize=1024*1024};
        client.DefaultRequestHeaders.Add("Add-Padding","true");
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Project-X","0.8"));
        string body=await client.GetStringAsync(BreachUrl(hash));
        if(!vault.Open||Locked||closing)return;
        if(!body.Contains(':'))throw new InvalidDataException("Breach lookup unavailable.");
        int hits=BreachCount(hash[5..],body);
        MessageBox.Show(this,hits>0?$"This password appeared {hits:N0} times. Change it wherever you use it.":"No match returned. This does not guarantee password safety.","Project-X · Password check");
    }

    static string BreachUrl(string hash)=>"https://api.pwnedpasswords.com/range/"+hash[..5];
    bool DirectAllowed=>NetworkAllowed&&route==""&&!Locked;
    static bool UserSubmission(bool form,bool gesture,bool redirect,bool content)=>form&&gesture&&!redirect&&content;
    // --- Login matching for saved and imported passwords ---
    // Registrable domains, shared-hosting suffixes and www handling are in project_x_core (src/helpers.rs).
    // example.com for login.example.com, example.co.uk for www.example.co.uk. IPs and single labels stay exact.
    internal static string LoginDomain(string host)=>Native.LoginDomain(host);
    static bool LoginUri(string value,out Uri uri)=>Uri.TryCreate(value,UriKind.Absolute,out uri)&&
        (uri.Scheme==Uri.UriSchemeHttps||uri.Scheme==Uri.UriSchemeHttp)&&uri.UserInfo.Length==0&&uri.IdnHost.Length>0;
    // 0 = same host, 1 = same host apart from www, 2 = another host on the same registrable domain, -1 = no match.
    // Pages must be HTTPS and on the same port. Shared hosting and public suffixes never cross-match.
    internal static int LoginRank(string saved,string page)
    {
        if(!LoginUri(saved,out var s)||!LoginUri(page,out var p)||p.Scheme!=Uri.UriSchemeHttps)return -1;
        int savedPort=s.Scheme==Uri.UriSchemeHttp&&s.IsDefaultPort?443:s.Port;
        if(savedPort!=p.Port)return -1;
        return LoginHostRank(s.IdnHost,p.IdnHost);
    }
    internal static bool LoginMatches(string saved,string page)=>LoginRank(saved,page)>=0;
    List<Login> MatchingLogins(string origin)=>vault.Items.Select(x=>(x,r:LoginRank(x.Site,origin))).Where(x=>x.r>=0)
        .OrderBy(x=>x.r).Select(x=>x.x).ToList();
    // Password field, or the first step of a username-first sign-in (Google, Microsoft and similar).
    const string LoginProbe="""
        (()=>{
          const shown=el=>!!el&&el.getClientRects().length>0&&getComputedStyle(el).visibility!=='hidden'&&!el.disabled;
          const find=(root,q,depth=0)=>{const hit=[...root.querySelectorAll(q)].find(shown);if(hit||depth>3)return hit;
            for(const host of root.querySelectorAll('*'))if(host.shadowRoot){const s=find(host.shadowRoot,q,depth+1);if(s)return s}return null};
          return !!(find(document,'input[type=password]:not([autocomplete=new-password])')||
            find(document,'input[autocomplete~=username]:not([type=hidden]),input[name=loginfmt],input#identifierId,input[name=identifier][type=email]'));
        })()
        """;
    async Task CheckLogin(Page p){
        if(p!=current||p?.Core==null||IsPrivate(p)||Locked||!Autofill||Site==""||profile.Never.Contains(Site)||p.Busy)return;
        var url=p.Url;
        var origin=Site;
        try{
            var result=await p.Core.ExecuteScriptAsync(LoginProbe);
            if(p!=current||Locked||p.Busy||p.Url!=url||Site!=origin||result!="true")return;
            p.LoginForm=true;
            if(p.Prompted||!vault.Exists||overlay||vault.Open&&!vault.Items.Any(x=>LoginMatches(x.Site,origin)))return;
            p.Prompted=true;
            Send(new{kind="fillOffer",site=origin,domain=LoginDomain(new Uri(origin).IdnHost)});
        }catch(Exception ex)when(ex is InvalidOperationException or COMException){}
    }
    // Fills on the page only while it is still on the expected origin. Uses the native value setter and
    // input/change events so React, Vue and Angular forms register the values. Never logs credentials.
    internal static string FillScript(string origin,string user,string password)=>"((origin,user,password)=>{"+"""
          if(location.origin!==origin)return false;
          const shown=el=>!!el&&el.getClientRects().length>0&&getComputedStyle(el).visibility!=='hidden'&&!el.disabled&&!el.readOnly;
          const all=(root,q,depth=0)=>{let list=[...root.querySelectorAll(q)];if(depth<3)for(const host of root.querySelectorAll('*'))if(host.shadowRoot)list=list.concat(all(host.shadowRoot,q,depth+1));return list};
          const pass=all(document,'input[type=password]:not([autocomplete=new-password])').find(shown);
          const scope=pass?.form||pass?.getRootNode?.()||document;
          const names='input[autocomplete~=username],input[type=email],input[name=loginfmt],input#identifierId,input[name*=user i],input[id*=user i],input[name*=login i],input[id*=login i],input[name*=email i],input[id*=email i],input[type=text],input[type=tel],input:not([type])';
          let candidates=all(scope,names).filter(i=>shown(i)&&i.type!=='password'&&i.type!=='hidden'&&i.type!=='search');
          if(pass)candidates=candidates.filter(i=>i.compareDocumentPosition(pass)&Node.DOCUMENT_POSITION_FOLLOWING||i.getRootNode()!==pass.getRootNode());
          const prefer=candidates.find(i=>i.matches('input[autocomplete~=username],input[type=email],input[name=loginfmt],input#identifierId'))||(pass?candidates.at(-1):candidates.find(i=>i.matches('input[name*=user i],input[id*=user i],input[name*=email i],input[id*=email i],input[name*=login i],input[id*=login i]')));
          const fill=(input,value)=>{
            if(!input)return false;
            input.focus();
            const proto=Object.getPrototypeOf(input),desc=Object.getOwnPropertyDescriptor(proto,'value')||Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value');
            desc.set.call(input,value);
            input.dispatchEvent(new InputEvent('input',{bubbles:true,composed:true,inputType:'insertReplacementText',data:value}));
            input.dispatchEvent(new Event('change',{bubbles:true,composed:true}));
            input.dispatchEvent(new KeyboardEvent('keyup',{bubbles:true,composed:true,key:'Unidentified'}));
            input.blur();
            return true;
          };
          const u=fill(prefer&&(!pass||prefer!==pass)?prefer:null,user);
          const p=fill(pass,password);
          return p&&u?'both':p?'password':u?'user':false;
        })(
        """+JsonSerializer.Serialize(origin)+","+JsonSerializer.Serialize(user)+","+JsonSerializer.Serialize(password)+")";
    async Task<bool> FillLogin(Login login,string origin)
    {
        if(core==null||Site!=origin||LoginRank(login.Site,origin)<0)return false;
        var result=await core.ExecuteScriptAsync(FillScript(origin,login.User,login.Password));
        vault.Used=DateTime.UtcNow;
        Log(result switch{"\"both\""=>"Login filled","\"password\""=>"Password filled","\"user\""=>"Username filled. Continue, then fill the password.",_=>"No accessible sign-in field"});
        return result is "\"both\"" or "\"password\"" or "\"user\"";
    }
    void OfferSave(Page p,string origin){
        if(p!=current||Locked||IsPrivate(p)||!Valid(origin)||profile.Never.Contains(origin)||!Autofill||p.SavedPrompt)return;
        p.SavedPrompt=true;
        Send(new{kind="saveOffer",site=origin});
        p.SaveOrigin=origin;
    }
    async Task SaveSubmitted(){
        var p=current;
        string origin=p.SaveOrigin;p.SaveOrigin=null;
        if(!Valid(origin)||IsPrivate(p)||Locked||!Autofill||profile.Never.Contains(origin))return;
        if(On("hello")&&!await VerifyWindows())return;
        if(p!=current||Locked||!Authorize())return;
        var name=Ask("Username for "+origin,false)?.Trim();
        if(string.IsNullOrEmpty(name))return;
        var password=Ask("Password for "+origin);
        if(string.IsNullOrEmpty(password)||!vault.Open||Locked)return;
        var items=vault.Items.ToList();
        int index=items.FindIndex(x=>x.Site==origin&&x.User==name);
        if(index>=0){
            if(!Confirm("Replace your saved password for "+origin+"?"))return;
            items[index]=items[index] with{Password=password};
        }else items.Add(new Login(origin,name,password));
        if(vault.Open&&!Locked&&p==current){vault.Commit(items);State();VaultList();Log("Login saved");}
    }
}
