using static Native;
using System.Text.RegularExpressions;
sealed partial class Browser
{
    string Ask(string title,bool secret=true)
    {
        using var d=new Form{Text="Project-X",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(430,152),
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,Font=new Font("Segoe UI",10)};
        var input=new TextBox{Left=20,Top=56,Width=388,UseSystemPasswordChar=secret,ShortcutsEnabled=!secret};
        var ok=new Button{Text="Continue",Left=303,Top=102,Width=106,Height=31,DialogResult=DialogResult.OK};
        var cancel=new Button{Text="Cancel",Left=197,Top=102,Width=97,Height=31,DialogResult=DialogResult.Cancel};
        d.Controls.AddRange(new Control[]{input,new Label{Text=title,Left=20,Width=395,Height=45,Top=10},ok,cancel});
        d.AcceptButton=ok;d.CancelButton=cancel;
        return d.ShowDialog(this)==DialogResult.OK?input.Text:null;
    }
    bool Authorize(bool force=false)
    {
        if(!force && vault.Open){vault.Used=DateTime.UtcNow;return true;}
        string phrase=Ask(vault.Exists?"Enter your Project-X vault password.":"Create a vault password (at least 12 characters).");
        if(phrase==null)return false;
        if(!vault.Exists && phrase!=Ask("Confirm the vault password."))throw new InvalidDataException("Passwords did not match.");
        vault.Unlock(phrase);
        return true;
    }
    void LockSession(string message)
    {
        guard.Lock();vault.Dispose();timer.Stop();
        sourceViewer?.Close();extensionPopup?.Close();aiCancel?.Cancel();ReturnPlayer();CloseOverlay();ClearCopied();CloseAssistant();CloseTranscript();
        try{StopJobs();}catch(InvalidOperationException){}
        StopSpeech();article="";StopSync();
        foreach(var page in pages){if(IsPrivate(page))_=DisposePrivate(page);else page.View?.Dispose();}
        pages.Clear();closed.Clear();current=null;
        // Leave F11 so the lock screen keeps normal window controls; F11 is ignored while locked.
        pageFull=false;
        if(full)Fullscreen();
        Send(new{kind="purge"});
        State();Log(message+" — browsing locked");
    }
    async Task Unlock()
    {
        if(!vault.Exists)throw new InvalidDataException("No existing vault. Restart Project-X after reviewing the alert.");
        if(On("hello") && !await VerifyWindows())return;
        if(!Authorize(true))return;
        try{Watch();}catch{vault.Dispose();throw new InvalidDataException("Review decoys.json and incidents.px before restarting.");}
        guard.Dispose();
        guard=new Guard(false);
        guard.Start();
        _=guard.ProbeAsync();
        timer.Start();
        await NewPage();
    }
    bool verifying;
    async Task<bool> VerifyWindows()
    {
        if(verifying)return false;
        verifying=true;
        var parent=Handle;
        try{
            bool valid=await Task.Run(()=>Native.consent(parent)==1);
            if(!valid)Log("Windows Hello unavailable or verification declined.");
            return valid && !closing && !IsDisposed;
        }finally{verifying=false;}
    }
    void VaultList()
    {
        if(!vault.Open)return;
        var repeated=vault.Items.GroupBy(x=>x.Password).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        Send(new{kind="vault",items=vault.Items.Select(x=>new{id=x.Id,x.Site,x.User,otp=!string.IsNullOrEmpty(x.Otp),weak=x.Password.Length<12,duplicate=repeated.Contains(x.Password)})});
    }
    async Task Credentials(string op,JsonObject m)
    {
        if(Private)throw new InvalidDataException("Vault operations require a Standard profile.");
        if(op=="lock"){vault.Dispose();Send(new{kind="purge"});State();return;}
        if(On("hello") && (!vault.Open || op is "reveal" or "copy" or "fill" or "fillSite" or "backup" or "erase" or "restore" or "importPasswords" or "otp" or "code" or "breach")
            && (!await VerifyWindows() || Locked))return;
        if(!Authorize(op is "erase" or "restore" or "backup" || (op is "fill" or "fillSite" or "copy" or "reveal" or "otp" or "code" or "breach" && On("reauth",true))))return;
        string url=Site;
        // Logins are addressed by their stable ID, never by list position.
        string loginId=m["login"]?.ToString()??"";
        var login=loginId==""?null:vault.Items.FirstOrDefault(x=>x.Id==loginId);
        var items=vault.Items.ToList();
        int id=login==null?-1:items.FindIndex(x=>x.Id==login.Id);
        switch(op){
            case "otp" when login!=null:
                if(string.IsNullOrEmpty(login.Otp)&&!Confirm("Saving the code key with this password lets anyone who unlocks the vault access both factors. Keep a separate authenticator for stronger separation. Continue?"))return;
                var secret=Ask("Base32 setup key · SHA-1, 6 digits, 30 seconds. Blank removes it.");
                if(secret==null||Locked||!vault.Open)return;
                if(secret!="")_=Totp(secret,0);
                if(!string.IsNullOrEmpty(login.Otp)&&!Confirm("Replace or remove the existing authenticator key?"))return;
                items[id]=login with{Otp=secret};vault.Commit(items);break;
            case "code" when login!=null&&!string.IsNullOrEmpty(login.Otp):ShowCode(login);break;
            case "breach" when login!=null:await Breach(login);break;
            case "importPasswords":ImportPasswords();break;
            case "save":
                string username=m["user"]?.ToString().Trim()??"",password=m["password"]?.ToString()??"";
                if(url=="" || username=="" || password=="")throw new InvalidDataException("Open an HTTPS site and enter both fields.");
                int match=items.FindIndex(l=>l.Site==url&&l.User==username);
                if(match>=0)items[match]=items[match] with{Password=password};
                else items.Add(new(url,username,password));
                vault.Commit(items);Log("Login saved");break;
            case "edit" when login!=null:
                string name=Ask("New username for "+login.Site,false);
                if(string.IsNullOrWhiteSpace(name))return;
                string value=Ask("New password. Leave blank to keep the current one.");
                if(value==null)return;
                if(items.Any(l=>l!=login && l.Site==login.Site && l.User==name))throw new InvalidDataException("This login exists.");
                items[id]=login with{User=name,Password=value==""?login.Password:value};
                vault.Commit(items);break;
            case "fill" when login!=null:
                // Imported logins match the same host, www and non-www, and sibling hosts on the same registrable domain.
                if(url=="" || !LoginMatches(login.Site,url)){Log("This login is saved for "+login.Site+", not "+url+".");return;}
                if(!Confirm("Fill "+login.User+" on "+url+"? The site can read filled values."))return;
                await FillLogin(login,url);break;
            case "fillSite":{
                // One click from the page's "Fill login" offer. Same-site matches fill directly; a sibling
                // subdomain asks first; several matches open the vault filtered to this site.
                if(url==""){Log("Open an HTTPS sign-in page first.");return;}
                var found=MatchingLogins(url);
                if(found.Count==0){Log("No saved login for "+new Uri(url).IdnHost+".");break;}
                var best=found.Where(x=>LoginRank(x.Site,url)==LoginRank(found[0].Site,url)).ToList();
                if(best.Count==1&&found.Count==1){
                    if(LoginRank(best[0].Site,url)==2&&!Confirm("Fill "+best[0].User+" (saved for "+best[0].Site+") on "+url+"?"))return;
                    if(Locked||!vault.Open||Site!=url)return;
                    await FillLogin(best[0],url);
                }else Send(new{kind="fillChoose",domain=LoginDomain(new Uri(url).IdnHost)});
                break;
            }
            case "reveal" when login!=null:MessageBox.Show(this,login.Password,"Project-X • "+login.Site);break;
            case "copy" when login!=null:
                if(!Confirm("Copy to the shared Windows clipboard for 30 seconds?"))return;
                var data=new DataObject();
                data.SetText(login.Password);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(new byte[4]));
                Clipboard.SetDataObject(data,true);
                clearSequence=GetClipboardSequenceNumber();clipboardDeadline=Environment.TickCount64+30000;
                break;
            case "delete" when login!=null:
                if(Confirm($"Delete {login.User} from {login.Site}?")){items.RemoveAt(id);vault.Commit(items);}break;
            case "site" when login!=null:
                if(Confirm($"Delete all {items.Count(x=>x.Site==login.Site)} logins for {login.Site}?")){
                    items.RemoveAll(x=>x.Site==login.Site);vault.Commit(items);
                }break;
            case "erase":
                if(Confirm("Delete every saved login? Exported backups remain separate.")){
                    vault.Erase();Send(new{kind="purge"});State();return;
                }break;
            case "backup":
                using(var save=new SaveFileDialog{Filter="Encrypted Project-X backup|*.pxvault"})
                    if(save.ShowDialog(this)==DialogResult.OK)vault.Backup(save.FileName);
                break;
            case "restore":
                using(var open=new OpenFileDialog{Filter="Encrypted Project-X backup|*.pxvault"})
                    if(open.ShowDialog(this)==DialogResult.OK && Confirm("Replace the current vault with this backup?")){
                        var pass=Ask("Enter the backup password.");if(pass!=null)vault.Restore(open.FileName,pass);
                    }
                break;
        }
        State();VaultList();
    }

    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    uint clearSequence;
    long clipboardDeadline;
    void ClearCopied()
    {
        if(clearSequence==0)return;
        try{if(GetClipboardSequenceNumber()==clearSequence)Clipboard.Clear();}catch(ExternalException){}
        clearSequence=0;
    }
    async Task ClipboardTool(string op,string value)
    {
        if(Site=="")throw new InvalidDataException("Open an HTTPS page first.");
        if(op!="paste"){
            guard.Clear();
            privateMode=op=="private";
            if(privateMode && !guard.Hardware)throw new InvalidDataException("TPM private copy unavailable on this device.");
            if(!privateMode)value=Clipboard.GetText();
            if(value.Length==0 || Encoding.UTF8.GetByteCount(value)>190)throw new InvalidDataException("Use 1–190 bytes of text.");
            origin=Site;
            guard.Arm(value,Environment.TickCount64,privateMode);
            Log("Checked paste ready for 30 seconds");return;
        }
        if(!guard.Pending || origin!=Site || !Confirm("Fill the focused field at "+Site+"?"))return;
        string checkedText=guard.Check(privateMode?"":Clipboard.GetText(),Environment.TickCount64);
        if(guard.Mismatch){
            // Cancel this paste only. Open tabs and unsaved forms are kept.
            if(!privateMode)try{Clipboard.Clear();}catch(ExternalException){}
            origin=null;
            Log("Clipboard changed after the checked copy. Paste cancelled and the clipboard cleared. Copy again to retry.");
            return;
        }
        if(checkedText==null)return;
        var result=await core.ExecuteScriptAsync("(()=>{if(location.origin!=="+JsonSerializer.Serialize(Site)+
            ")return false;const e=document.activeElement;if(!e||!['INPUT','TEXTAREA'].includes(e.tagName)||!e.getClientRects().length)return false;e.value="+
            JsonSerializer.Serialize(checkedText)+";e.dispatchEvent(new Event('input',{bubbles:true}));return true})()");
        Log(result=="true"?"Field filled":"Select a field first");
    }

    void Bookmarks(string op,JsonObject m)
    {
        string folder=m["folder"]?.ToString().Trim()??profile.Folder;
        string name=m["name"]?.ToString().Trim()??"";
        string url=m["url"]?.ToString()??"";
        if(op=="addFolder" && name.Length>0 && !profile.Folders.Contains(name)){
            profile.Folders.Add(name);profile.Folder=name;
        }
        if(op=="rename" && name!="" && !profile.Folders.Contains(name) && profile.Folders.Contains(folder)){
            profile.Folders[profile.Folders.IndexOf(folder)]=name;
            profile.Marks=profile.Marks.Select(x=>x.Folder==folder?x with{Folder=name}:x).ToList();
            profile.Folder=name;
        }
        if(op=="deleteFolder" && profile.Folders.Count>1 && Confirm("Delete the folder and its bookmarks?")){
            profile.Folders.Remove(folder);profile.Marks.RemoveAll(x=>x.Folder==folder);profile.Folder=profile.Folders.First();
        }
        if(op=="choose" && profile.Folders.Contains(folder))profile.Folder=folder;
        if(op=="remove")profile.Marks.RemoveAll(x=>x.Url==url);
        if(op=="save" && Valid(url) && profile.Folders.Contains(folder)){
            profile.Marks.RemoveAll(x=>x.Url==url || x.Url==m["previous"]?.ToString());
            profile.Marks.Add(new(url,name.Length==0?url:name,folder));profile.Folder=folder;
        }
        if(op=="export"){
            using var d=new SaveFileDialog{Filter="Project-X bookmarks|*.json"};
            if(d.ShowDialog(this)==DialogResult.OK)Storage.Atomic(d.FileName,JsonSerializer.SerializeToUtf8Bytes(profile.Marks,Storage.Json));
        }
        if(op=="import"){
            using var d=new OpenFileDialog{Filter="Project-X bookmarks|*.json"};
            if(d.ShowDialog(this)==DialogResult.OK && new FileInfo(d.FileName).Length<4_000_000){
                foreach(var x in JsonSerializer.Deserialize<List<Mark>>(File.ReadAllBytes(d.FileName),Storage.Json).Take(3000)){
                    if(x==null || !Valid(x.Url)||string.IsNullOrEmpty(x.Folder)||x.Title==null||profile.Marks.Any(y=>y.Url==x.Url))continue;
                    if(!profile.Folders.Contains(x.Folder))profile.Folders.Add(x.Folder);
                    profile.Marks.Add(x);
                }
            }
        }
        marksRevision++;
        Save();State();
    }
}
