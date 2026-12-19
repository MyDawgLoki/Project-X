using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;
using Microsoft.Win32;

public static class Uninstall {
    const string Title = "Uninstall Project-X";
    internal const string Receipt = ".project-x-install";
    internal static string ReceiptText(string root) {
        return "Project-X installation v1\r\n" + Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
    }
    static void RequireInstallation(string root) {
        string marker=Path.Combine(root,Receipt);
        if(!Exists(root) || Exists(Path.Combine(root,"Setup.exe")) ||
           !Exists(marker) || new FileInfo(marker).Length>4096 ||
           !String.Equals(File.ReadAllText(marker),ReceiptText(root),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This folder is not a verified Project-X installation. No files were removed.\r\n\r\nTo uninstall, run Uninstall.exe in the installed copy under %LOCALAPPDATA%\\Programs\\Project-X.");
    }
    public static readonly string[] Files = {
        @"libsodium.dll",
        @"Microsoft.Web.WebView2.Core.dll",
        @"Microsoft.Web.WebView2.WinForms.dll",
        @"Microsoft.Web.WebView2.Wpf.dll",
        @"NOTICE.txt",
        @"Project-X.deps.json",
        @"Project-X.runtimeconfig.json",
        @"project_x_core.dll",
        @"Project-X-MCP.exe",
        @"README.txt",
        @"Transcript.exe",
        @"assistant\Assistant.deps.json",
        @"assistant\Assistant.dll",
        @"assistant\Assistant.exe",
        @"assistant\Assistant.runtimeconfig.json",
        @"assistant\Microsoft.Web.WebView2.Core.dll",
        @"assistant\Microsoft.Web.WebView2.WinForms.dll",
        @"assistant\Microsoft.Web.WebView2.Wpf.dll",
        @"assistant\USAGE.txt",
        @"tools\FFmpeg-LICENSE.txt",
        @"tools\ffmpeg.exe",
        @"tools\ffprobe.exe",
        @"tools\yt-dlp-LICENSE.txt",
        @"tools\yt-dlp-THIRD_PARTY_LICENSES.txt",
        @"tools\yt-dlp.exe",
        @"runtimes\win-x86\native\WebView2Loader.dll",
        @"runtimes\win-x64\native\WebView2Loader.dll",
        @"runtimes\win-arm64\native\WebView2Loader.dll",
        @"assistant\runtimes\win-x86\native\WebView2Loader.dll",
        @"assistant\runtimes\win-x64\native\WebView2Loader.dll",
        @"assistant\runtimes\win-arm64\native\WebView2Loader.dll",
        @"Project-X.dll",
        @"Project-X.exe",
    };

    // Wave 9b: Build.ps1 writes the package file list from the actual build output, so NuGet builds (WebView2 loaders
    // under runtimes\) and -WebSDK builds (WebView2Loader.dll at the root, no Wpf assembly) both install and uninstall.
    internal const string Manifest = "package-files.txt";
    internal static string[] PackageFiles(string root) {
        string manifest=Path.Combine(root,Manifest);
        if(!File.Exists(manifest))return Files;
        var list=new List<string>();
        foreach(string raw in File.ReadAllLines(manifest)){
            string file=raw.Trim();
            if(file.Length==0)continue;
            if(!SafeRelative(file))throw new InvalidOperationException("The package file list is invalid: "+file);
            if(!list.Contains(file,StringComparer.OrdinalIgnoreCase))list.Add(file);
        }
        if(list.Count==0)throw new InvalidOperationException("The package file list is empty.");
        return list.ToArray();
    }
    // Relative paths inside the package only: no rooted paths, drives, streams, "." or ".." segments.
    static bool SafeRelative(string file) {
        if(file.Length>240||Path.IsPathRooted(file)||file.IndexOfAny(new[]{':','/','*','?','"','<','>','|'})>=0||file.Any(char.IsControl))return false;
        if(file.Equals("Setup.exe",StringComparison.OrdinalIgnoreCase)||file.Equals("Uninstall.exe",StringComparison.OrdinalIgnoreCase))return false;
        return file.Split('\\').All(part=>part.Length>0&&part!="."&&part!=".."&&part==part.TrimEnd(' ','.'));
    }

    static bool Exists(string path) {
        try {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Linked files or folders cannot be removed. Check " + path);
            return true;
        } catch (FileNotFoundException) { return false; }
          catch (DirectoryNotFoundException) { return false; }
    }

    public static void RemoveShortcut(string root,string desktop) {
        string path=Path.Combine(desktop,"Project-X.lnk");
        if(!File.Exists(path))return;
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic shortcut=shell.CreateShortcut(path);
        if(string.Equals((string)shortcut.TargetPath,Path.Combine(root,"Project-X.exe"),StringComparison.OrdinalIgnoreCase)
            && (string)shortcut.Description=="Project-X browser")File.Delete(path);
    }
    public static bool Remove(Func<string,bool> confirm) {
        string root = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
        RequireInstallation(root);
        if (!confirm("Remove the Project-X application and its bundled tools from\r\n" + root +
            "\r\n\r\nClose the browser, assistant and media tools first. Your browser profile, saved passwords and personal files will be kept.\r\n\r\nContinue?")) return false;
        RequireInstallation(root);
        var dirs = new HashSet<string>();
        var paths = new List<string>();
        foreach (string file in PackageFiles(root)) {
            var path = root;
            foreach (string part in file.Split('\\')) {
                path = Path.Combine(path,part);
                if (!Exists(path)) break;
                if (path == Path.Combine(root,file)) {
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None)) {}
                    paths.Add(path);
                } else dirs.Add(path);
            }
        }
        RemoveShortcut(root,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        // Remove the per-user browser registration when it points at this copy.
        try { DefaultBrowser.Unregister(Registry.CurrentUser,Path.Combine(root,"Project-X.exe")); } catch (Exception) {}
        foreach (string path in paths) File.Delete(path);
        foreach (string dir in dirs.OrderByDescending(x=>x.Length))
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir,false);
        File.Delete(Path.Combine(root,Receipt));
        return true;
    }

    [STAThread]
    static int Main() {
        Application.EnableVisualStyles();
        try {
            if (Remove(text=>MessageBox.Show(text,Title,MessageBoxButtons.YesNo,MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes))
                MessageBox.Show("Project-X was removed. Your profile and vault were kept.\r\nYou can now delete Uninstall.exe and the folder if it is empty.",Title);
            return 0;
        } catch(InvalidOperationException ex) {
            MessageBox.Show(ex.Message,Title,MessageBoxButtons.OK,MessageBoxIcon.Information);
            return 1;
        } catch(Exception ex) {
            MessageBox.Show("Uninstall incomplete. Close any running Project-X apps and try again.\r\n\r\n"+ex.Message,
                Title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return 1;
        }
    }
}
