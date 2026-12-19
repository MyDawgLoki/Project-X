using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

public static class Install {
    public static void CopyPackage(string destination,string desktop,bool shortcut){
        string source=AppDomain.CurrentDomain.BaseDirectory;
        string[] files=Uninstall.PackageFiles(source).Where(f=>!f.StartsWith(@"tools\")||File.Exists(Path.Combine(source,f))).Concat(new[]{"Uninstall.exe"}).ToArray();
        foreach(string file in files)
            if(!File.Exists(Path.Combine(source,file)))throw new IOException("Extract the complete ZIP first. Missing " + file);
        if(Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new IOException("This destination is in use. Uninstall the previous copy and remove its leftover Uninstall.exe first.");
        string link=Path.Combine(desktop,"Project-X.lnk");
        if(shortcut && File.Exists(link))throw new IOException("A Project-X shortcut already exists. Rename it or uncheck the shortcut option.");
        Directory.CreateDirectory(destination);
        if(File.GetAttributes(destination).HasFlag(FileAttributes.ReparsePoint))throw new IOException("Choose a regular installation directory.");
        var copied=new System.Collections.Generic.List<string>();
        try{
            foreach(string file in files){
                string path=Path.Combine(destination,file);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.Copy(Path.Combine(source,file),path,false);
                copied.Add(path);
            }
            string marker=Path.Combine(destination,Uninstall.Receipt);
            using(var file=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                copied.Add(marker);
                using(var writer=new StreamWriter(file))writer.Write(Uninstall.ReceiptText(destination));
            }
            if(shortcut){
                dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                dynamic sc=shell.CreateShortcut(link);
                sc.TargetPath=Path.Combine(destination,"Project-X.exe");
                sc.WorkingDirectory=destination;
                sc.Description="Project-X browser";
                sc.Save();
                if(!File.Exists(link))throw new IOException("Could not create the desktop shortcut.");
            }
            // Offer Project-X in Windows Default Apps. The user still chooses the default there.
            try{DefaultBrowser.Register(Registry.CurrentUser,Path.Combine(destination,"Project-X.exe"));}
            catch(Exception){}
        }catch{
            foreach(string file in copied)File.Delete(file);
            foreach(string dir in copied.Select(f=>Path.GetDirectoryName(f)).SelectMany(Parents).Distinct().OrderByDescending(d=>d.Length)){
                if(!dir.StartsWith(destination+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))continue;
                if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
            }
            throw;
        }
    }
    static System.Collections.Generic.IEnumerable<string> Parents(string dir){
        while(!string.IsNullOrEmpty(dir)){yield return dir;dir=Path.GetDirectoryName(dir);}
    }
    [STAThread]
    static void Main(){
        Application.EnableVisualStyles();
        string dest=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Project-X");
        var form=new Form{Text="Project-X Setup",ClientSize=new Size(520,260),StartPosition=FormStartPosition.CenterScreen,
            FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,BackColor=Color.FromArgb(15,20,18),ForeColor=Color.White,
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),Font=new Font("Segoe UI",10)};
        var title=new Label{Text="Install Project-X",Location=new Point(24,18),AutoSize=true,Font=new Font("Segoe UI",18,FontStyle.Bold)};
        var location=new Label{Text="Only for your Windows account\r\n"+dest,Location=new Point(26,71),Size=new Size(466,60)};
        var choice=new CheckBox{Text="Create a desktop shortcut",Location=new Point(27,139),AutoSize=true,Checked=true};
        var ok=new Button{Text="Install",Location=new Point(353,199),Size=new Size(140,38),BackColor=Color.FromArgb(44,249,29),ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
        var cancel=new Button{Text="Cancel",Location=new Point(222,199),Size=new Size(116,38),FlatStyle=FlatStyle.Flat};
        cancel.Click+=(_,e)=>form.Close();
        ok.Click+=async (_,e)=>{
            bool link=choice.Checked;
            string desktop=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            form.ControlBox=false;ok.Enabled=cancel.Enabled=choice.Enabled=false;ok.Text="Installing...";
            try{
                await Task.Run(()=>CopyPackage(dest,desktop,link));
                MessageBox.Show(form,"Installed in "+dest+"\r\nOpen Project-X.exe to start browsing.","Project-X");
                form.Close();
            }catch(Exception ex){
                MessageBox.Show(form,ex.Message,"Setup incomplete");
                form.ControlBox=true;ok.Enabled=cancel.Enabled=choice.Enabled=true;ok.Text="Install";
            }
        };
        form.Controls.AddRange(new Control[]{title,location,choice,ok,cancel});
        form.AcceptButton=ok;form.CancelButton=cancel;Application.Run(form);
    }
}
