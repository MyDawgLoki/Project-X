global using Microsoft.Web.WebView2.Core;
global using Microsoft.Web.WebView2.WinForms;
global using System.Text.Json;
global using System.Security.Cryptography;
global using System.Diagnostics;
global using System.Globalization;
global using System.Text;

sealed partial class Browser
{
    Process transcript;
    Process assistant;
    void CloseAssistant()
    {
        var current=assistant;
        assistant=null;
        if(current==null)return;
        try { if(!current.HasExited) current.Kill(entireProcessTree:true); }
        catch (InvalidOperationException) { }
        finally {current.Dispose();}
    }
    void Assistant()
    {
        if(guard.Locked){Log("Start or unlock the session first");return;}
        if(assistant!=null && !assistant.HasExited){CloseAssistant();Log("Assistant closed");return;}
        CloseAssistant();
        var exe=Path.Combine(AppContext.BaseDirectory,"assistant","Assistant.exe");
        if(!File.Exists(exe)){Log("Assistant component missing");return;}
        var info=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)};
        // The assistant re-checks this adapter before every remote request or page load.
        if(On("requireVpn")){info.ArgumentList.Add("--require-vpn");info.ArgumentList.Add(vpnName);}
        assistant=Process.Start(info);
        Log("Ollama opened. Click again to close.");
    }
    static string Script()
    {
        using var input = new StreamReader(typeof(Browser).Assembly.GetManifestResourceStream("transcript.js"));
        return input.ReadToEnd();
    }
    // Each transcript session uses a random, non-writable window property so page scripts cannot
    // predefine or replace the handle that the host polls.
    string transcriptToken = NewTranscriptToken();
    static string NewTranscriptToken() => "__px" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    string TranscriptScript() => Script().Replace("__PX_TRANSCRIPT_KEY__", transcriptToken);
    string TranscriptCall(string call) => "window[" + JsonSerializer.Serialize(transcriptToken) + "]?." + call;

    void CloseTranscript()
    {
        var viewer = transcript;
        transcript = null;
        if (viewer == null) return;
        try {
            if (!viewer.HasExited) viewer.Kill();
            if (web?.CoreWebView2 != null)
                _ = web.CoreWebView2.ExecuteScriptAsync(TranscriptCall("stop?.()"));
        } catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }

    async void ToggleTranscript()
    {
        if (web == null) { Log("Open a video first");return; }
        if (transcript != null) { CloseTranscript(); return; }
        var core = web?.CoreWebView2;
        if (core == null || guard.Locked) { Log("Play a video first"); return; }
        using var viewer = new Process();
        viewer.StartInfo = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"Transcript.exe")) {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardOutput=true, StandardInputEncoding=new UTF8Encoding(false)
        };
        transcriptToken = NewTranscriptToken();
        try {
            viewer.Start();
            transcript = viewer;
            bool first = true;
            while (transcript == viewer) {
                var cmd = await viewer.StandardOutput.ReadLineAsync();
                if (cmd == null || transcript != viewer) break;
                if (cmd == "stop") {
                    await core.ExecuteScriptAsync(TranscriptCall("stop?.()"));
                } else if (cmd == "poll") {
                    var data = await core.ExecuteScriptAsync(first ? TranscriptScript() : TranscriptCall("poll?.()"));
                    first = false;
                    if (transcript != viewer) break;
                    await viewer.StandardInput.WriteLineAsync(data.Length < 1800000 ? data : "null");
                    await viewer.StandardInput.FlushAsync();
                } else if (double.TryParse(cmd, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                           && seconds >= 0 && seconds < 31536000) {
                    await core.ExecuteScriptAsync(TranscriptCall("seek?.(" + JsonSerializer.Serialize(seconds) + ")"));
                }
            }
        } catch (Exception) {
            if (!IsDisposed && transcript == viewer) Log("Transcript unavailable");
        } finally { if (transcript == viewer) CloseTranscript(); }
    }
    DecoyMonitor monitor;
    string origin;
    bool privateMode;

    string Decoy => Path.Combine(root, "decoys.json");
    const string records = """{"user":"test@example.invalid","password":"INVALID-DECOY","apiKey":"invalid-key","token":"invalid.token","cookie":"invalid-session","wallet":"invalid-wallet"}""";

    IEnumerable<Browser> ProfileWindows()=>Application.OpenForms.OfType<Browser>()
        .Where(w=>w.root==root&&!w.IsDisposed&&!w.closing);

    void Watch()
    {
        monitor??=ProfileWindows().Select(w=>w.monitor).FirstOrDefault(m=>m!=null)
            ??new DecoyMonitor(Decoy,test,Contain);
        if(monitor.Tripped&&!Locked){LockSession("Profile locked after a decoy alert");return;}
        monitor.Start(records);
    }
    void Contain(string reason)
    {
        var windows=ProfileWindows().Where(w=>!w.Locked).ToArray();
        foreach(var window in windows)window.guard.Lock();
        foreach(var window in windows){
            try{window.LockSession(reason);}
            catch{window.Hide();window.Close();}
        }
    }
}
