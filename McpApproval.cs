sealed partial class Browser
{
    static string ClientLabel(string name)=>Native.McpClientLabel(name);
    static bool PublicDestination(Uri uri){
        // Local-network suffixes are refused in project_x_core.
        return uri.HostNameType==UriHostNameType.Dns&&!uri.IsLoopback&&Native.PublicHost(uri.IdnHost);
    }
    static string DisplayUrl(Uri uri)=>uri.Scheme+"://"+uri.IdnHost+(uri.IsDefaultPort?"":":"+uri.Port)+uri.AbsolutePath+uri.Query+uri.Fragment;
    static string ApprovalText(string client,string name,int id,string before,string url){
        string body="Client (self-reported)  "+client+"\r\n"+McpTools[name]+"\r\n";
        var current=Uri.TryCreate(before,UriKind.Absolute,out var source)?DisplayUrl(source):"New tab";
        if(name=="list_tabs")body+="\r\nShares titles and origins of all regular tabs in this window.";
        else if(name!="new_tab")body+="\r\nTab "+id+"    "+current;
        if(url!=""){
            var dest=new Uri(url);
            body+="\r\n\r\nDestination host    "+dest.IdnHost;
            if(source==null||source.Scheme!=dest.Scheme||source.IdnHost!=dest.IdnHost||source.Port!=dest.Port)
                body+="\r\nWarning — different origin. This can send data to another site.";
            if(dest.Query.Length>80)body+="\r\nWarning — long query string may contain sensitive data.";
            if(dest.IdnHost.Contains("xn--",StringComparison.OrdinalIgnoreCase))body+="\r\nWarning — internationalized domain. Check for look-alike characters.";
            body+="\r\n\r\n"+DisplayUrl(dest);
        }
        if(name=="screenshot")body+="\r\n\r\nShares visible pixels, which may contain sensitive information. Cross-origin frames block capture.";
        if(name=="read_markdown")body+="\r\n\r\nMay share sensitive page text, including content below the fold.";
        return body;
    }
    // Modeless and mouse-only. Showing the prompt must not redirect typing or disable the main form.
    sealed class ApprovalForm:Form{
        protected override bool ShowWithoutActivation=>true;
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData){
            if(keyData==Keys.Escape){Close();return true;}
            return keyData is Keys.Enter or Keys.Space||base.ProcessCmdKey(ref msg,keyData);
        }
    }
    async Task<bool> ApproveMcp(string prompt,Func<bool> valid,CancellationToken token){
        if(token.IsCancellationRequested||!valid())return false;
        if(test){
            if(mcpTestWait)await Task.Delay(2000,token);
            return false;
        }
        using var dialog=new ApprovalForm{Text="Project-X   •   MCP permission",StartPosition=FormStartPosition.Manual,
            ClientSize=new Size(580,350),MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.FixedDialog,
            BackColor=Color.FromArgb(18,23,21),ForeColor=Color.White};
        var area=Screen.FromControl(this).WorkingArea;
        dialog.Location=new Point(area.Right-dialog.Width-20,area.Bottom-dialog.Height-20);
        var details=new TextBox{ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,Text=prompt,Bounds=new Rectangle(16,14,548,268),
            BackColor=dialog.BackColor,ForeColor=dialog.ForeColor,BorderStyle=BorderStyle.None,Font=new Font("Segoe UI",10)};
        var allow=new Button{Text="Allow once",Enabled=false,Bounds=new Rectangle(432,298,132,36),FlatStyle=FlatStyle.Flat,ForeColor=Color.FromArgb(44,249,29),TabStop=false};
        var deny=new Button{Text="Deny",Bounds=new Rectangle(324,298,96,36),FlatStyle=FlatStyle.Flat};
        var status=new Label{Bounds=new Rectangle(16,306,296,30)};
        dialog.Controls.AddRange([details,status,deny,allow]);
        var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var timer=Stopwatch.StartNew();
        using var clock=new System.Windows.Forms.Timer{Interval=100};
        bool armed=false;
        bool Live()=>timer.ElapsedMilliseconds<30000&&!token.IsCancellationRequested&&valid();
        clock.Tick+=(_,_)=>{
            if(!Live()){done.TrySetResult(false);return;}
            allow.Enabled=timer.ElapsedMilliseconds>=600;
            status.Text="Expires in "+(30-timer.ElapsedMilliseconds/1000)+" seconds";
        };
        allow.MouseDown+=(_,e)=>armed=e.Button==MouseButtons.Left&&allow.Enabled&&Live();
        allow.MouseUp+=(_,e)=>{
            if(armed&&e.Button==MouseButtons.Left&&allow.ClientRectangle.Contains(e.Location)&&Live())done.TrySetResult(true);
            armed=false;
        };
        deny.Click+=(_,_)=>done.TrySetResult(false);
        dialog.FormClosed+=(_,_)=>done.TrySetResult(false);
        dialog.Show(this);clock.Start();
        return await done.Task&&Live();
    }
}
