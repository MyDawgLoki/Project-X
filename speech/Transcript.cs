using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Speech.AudioFormat;
using System.Speech.Recognition;
using System.Diagnostics;

class Transcript : Form
{
    public class Packet
    {
        public string status {get;set;}
        public object[][] rows {get;set;}
        public string pcm {get;set;}
        public double at {get;set;}
    }
    readonly TextBox search = new TextBox { Dock=DockStyle.Top, MaxLength=256 };
    readonly Label status = new Label { Dock=DockStyle.Bottom, Height=54 };
    readonly ListView results = new ListView { Dock=DockStyle.Fill, View=View.Details, FullRowSelect=true, MultiSelect=false };
    readonly List<ListViewItem> rows = new List<ListViewItem>();
    string mode = "Waiting for video";
    bool speechFailed;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength=1800000 };
    // Packets come from page JavaScript, so treat every field as untrusted.
    const int MaxRows = 150, MaxText = 1600, MaxStatus = 200, MaxPcm = 512000;

    static string Clip(string text, int limit)
    {
        if (text == null) return null;
        var clean = new string(text.Where(c => !char.IsControl(c) || c == '\n').ToArray());
        return clean.Length > limit ? clean.Substring(0, limit) : clean;
    }

    static bool ValidTime(double seconds)
    {
        return seconds >= 0 && seconds < 31536000 && !double.IsNaN(seconds);
    }

    internal static bool ValidPcm(string pcm)
    {
        return pcm != null && pcm.Length > 0 && pcm.Length <= MaxPcm && pcm.Length % 4 == 0 &&
            pcm.All(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '+' || c == '/' || c == '=');
    }

    int AddRows(object[][] list)
    {
        int added = 0;
        if (list == null) return 0;
        foreach (var pair in list.Take(MaxRows)) {
            if (pair == null || pair.Length != 2) continue;
            var text = pair[1] as string;
            if (text == null || !(pair[0] is int || pair[0] is long || pair[0] is double || pair[0] is decimal)) continue;
            double seconds;
            try { seconds = Convert.ToDouble(pair[0], CultureInfo.InvariantCulture); }
            catch (OverflowException) { continue; }
            int before = rows.Count;
            Add(seconds, Clip(text, MaxText));
            if (rows.Count > before) added++;
        }
        return added;
    }

    Transcript()
    {
        Text="Transcript  •  Local session";
        Size=new Size(590,560);
        Font=new Font("Segoe UI",11);
        Padding=new Padding(12);
        BackColor=Color.FromArgb(16,30,26);
        ForeColor=Color.Honeydew;
        results.Columns.Add("Time",92);
        results.Columns.Add("Double-click a match to play",440);
        results.Resize+=delegate { results.Columns[1].Width=Math.Max(220,results.Width-115); };
        results.ShowItemToolTips=true;
        Controls.Add(results);
        Controls.Add(status);
        Controls.Add(search);
        Controls.Add(new Label {Text="Find a keyword or phrase", Dock=DockStyle.Top, Height=30});
        search.TextChanged+=delegate { Filter(); };
        results.ItemActivate+=delegate { Seek(); };
        search.KeyDown+=(s,e)=>{
            if(e.KeyCode==Keys.Enter && results.Items.Count>0) {
                e.SuppressKeyPress=true;
                results.Items[0].Selected=true;
                results.Focus();
                Seek();
            }
        };
    }

    void Seek()
    {
        if(results.SelectedItems.Count==1)
            Console.WriteLine(((double)results.SelectedItems[0].Tag).ToString("R",CultureInfo.InvariantCulture));
    }

    void Filter()
    {
        var term=search.Text.Trim();
        results.BeginUpdate();
        results.Items.Clear();
        results.Items.AddRange(rows.Where(r=>r.SubItems[1].Text.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0).ToArray());
        results.EndUpdate();
        UpdateStatus();
    }

    void UpdateStatus()
    {
        status.Text=results.Items.Count+" / "+rows.Count+" segments   •   "+mode;
    }

    void Add(double seconds,string text)
    {
        if(!(seconds>=0 && seconds<31536000) || string.IsNullOrWhiteSpace(text) || rows.Count>=20000) return;
        var time=TimeSpan.FromSeconds(seconds);
        var item=new ListViewItem(new[]{string.Format("{0:00}:{1:00}:{2:00}",(int)time.TotalHours,time.Minutes,time.Seconds),
            text.Replace("\r"," ").Replace("\n"," ").Trim()});
        item.Tag=seconds;
        item.ToolTipText=text;
        rows.Add(item);
    }

    static string Whisper(byte[] bytes,string folder)
    {
        // Pass a short WAV via stdin. No temporary audio files or shell.
        var start=new ProcessStartInfo(Path.Combine(folder,"whisper-cli.exe"),
            "-m ggml-base.en.bin -f - -nt -np") {
            WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=new UTF8Encoding(false)
        };
        using(var process=Process.Start(start)) {
            var words=process.StandardOutput.ReadToEndAsync();
            process.BeginErrorReadLine();
            var send=Task.Run(()=>{
                using(var writer=new BinaryWriter(process.StandardInput.BaseStream)) {
                    writer.Write(Encoding.ASCII.GetBytes("RIFF"));
                    writer.Write(36+bytes.Length);
                    writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                    writer.Write(16);
                    writer.Write((short)1);
                    writer.Write((short)1);
                    writer.Write(16000);
                    writer.Write(32000);
                    writer.Write((short)2);
                    writer.Write((short)16);
                    writer.Write(Encoding.ASCII.GetBytes("data"));
                    writer.Write(bytes.Length);
                    writer.Write(bytes);
                }
            });
            try {
                if(!process.WaitForExit(20000)) throw new TimeoutException();
                send.GetAwaiter().GetResult();
                if(process.ExitCode!=0) throw new InvalidDataException();
                return words.GetAwaiter().GetResult().Trim();
            } finally {
                if(!process.HasExited) process.Kill();
            }
        }
    }

    static string Recognize(byte[] bytes)
    {
        if(bytes.Length<3200 || bytes.Length>384000 || bytes.Length%2!=0) throw new InvalidDataException();
        string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"whisper");
        if(File.Exists(Path.Combine(folder,"whisper-cli.exe")) && File.Exists(Path.Combine(folder,"ggml-base.en.bin")))
            return Whisper(bytes,folder);
        using(var stream=new MemoryStream(bytes))
        using(var engine=new SpeechRecognitionEngine())
        {
            engine.SetInputToAudioStream(stream,new SpeechAudioFormatInfo(16000,AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            engine.LoadGrammar(new DictationGrammar());
            var text=new StringBuilder();
            for(int i=0;i<24;i++) {
                var result=engine.Recognize(TimeSpan.FromSeconds(12));
                if(result==null) break;
                text.Append(result.Text).Append(" ");
            }
            return text.ToString();
        }
    }

    async Task Receive()
    {
        try {
            while(!IsDisposed) {
                Console.WriteLine("poll");
                var line=await Task.Run(()=>Console.ReadLine());
                if(line==null || IsDisposed) break;
                if(line.Length>1800000) { mode="Player data too large. Reopen Transcript.";UpdateStatus();return; }
                var packet=json.Deserialize<Packet>(line);
                if(packet==null) { mode="Video unavailable. Reopen Transcript.";UpdateStatus();return; }
                mode=Clip(packet.status,MaxStatus)??"";
                int previous=rows.Count;
                AddRows(packet.rows);
                if(packet.pcm!=null && !speechFailed && ValidPcm(packet.pcm) && ValidTime(packet.at)) {
                    try {
                        byte[] bytes=Convert.FromBase64String(packet.pcm);
                        string words=await Task.Run(()=>Recognize(bytes));
                        if(IsDisposed) return;
                        Add(packet.at,words);
                    } catch {
                        speechFailed=true;
                        Console.WriteLine("stop");
                        mode="Local dictation unavailable. Enable video captions and reopen Transcript.";
                        UpdateStatus();
                        return;
                    }
                }
                if(previous!=rows.Count) Filter(); else UpdateStatus();
                await Task.Delay(packet.rows!=null && packet.rows.Length>=150?30:550);
            }
        } catch {
            if(!IsDisposed) {mode="Unable to read this player.";UpdateStatus();}
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        Console.InputEncoding=new UTF8Encoding(false);
        Console.OutputEncoding=new UTF8Encoding(false);
        if(args.Length==2 && (args[0]=="--read"||args[0]=="--speech-test")){
            int rate;if(!int.TryParse(args[1],out rate)||rate < -5 || rate>5)return 2;
            try{
                using(var voice=new System.Speech.Synthesis.SpeechSynthesizer()){
                    voice.Rate=rate;
                    if(args[0]=="--speech-test")voice.SetOutputToNull();
                    else voice.SetOutputToDefaultAudioDevice();
                    string text=Console.In.ReadToEnd();
                    if(text.Length==0||text.Length>150000)return 2;
                    voice.Speak(text);return 0;
                }
            }catch(Exception){return 3;}
        }
        Application.EnableVisualStyles();
        using(var form=new Transcript()) {
            if(args.Contains("--test")) {
                var packet=form.json.Deserialize<Packet>("{\"rows\":[[2.5,\"First phrase\"],[8,\"Second phrase\"]]}");
                foreach(var row in packet.rows) form.Add(Convert.ToDouble(row[0]),(string)row[1]);
                form.search.Text="sEcOnD PhRaSe";
                if(form.results.Items.Count!=1 || (double)form.results.Items[0].Tag!=8) return 1;
                form.search.Text="absent";
                if(form.results.Items.Count!=0) return 2;
                form.search.Clear();
                if(form.results.Items.Count!=2) return 3;
                var hostile=form.json.Deserialize<Packet>("{\"rows\":[[\"x\",\"bad time\"],[-1,\"negative\"],[3,5],[4]," +
                    "[1e300,\"huge\"],[9,\"" + new string('a',5000) + "\"]]}");
                if(form.AddRows(hostile.rows)!=1 || form.rows.Last().SubItems[1].Text.Length!=MaxText) return 4;
                if(ValidPcm(new string('A',MaxPcm+4)) || ValidPcm("abc") || ValidPcm("ab<>") || !ValidPcm("AAAA")) return 5;
                if(Clip("ok\u0007"+new string('b',300),MaxStatus).Length!=MaxStatus || Clip("a\u0000b",10)!="ab") return 6;
                return 0;
            }
            form.Shown+=async delegate {form.search.Focus(); await form.Receive();};
            Application.Run(form);
        }
        return 0;
    }
}
