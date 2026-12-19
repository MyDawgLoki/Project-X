using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

// Per-user (HKCU) browser registration shared by Setup.exe, Uninstall.exe and Project-X's
// "Set as default browser" button. No admin rights. Windows still asks the user to pick the
// default in Settings, because UserChoice is protected and must never be written directly.
// Kept C# 5 compatible because Setup.exe and Uninstall.exe build with the .NET Framework compiler.
public static class DefaultBrowser {
    public const string AppName = "Project-X";
    public const string ProgId = "ProjectXHTML";
    public const string ClassKey = @"Software\Classes\" + ProgId;
    public const string ClientKey = @"Software\Clients\StartMenuInternet\Project-X";
    public const string CapabilitiesKey = ClientKey + @"\Capabilities";
    public const string RegisteredKey = @"Software\RegisteredApplications";
    public const string SettingsUri = "ms-settings:defaultapps?registeredAppUser=Project-X";
    public static readonly string[] Schemes = { "http", "https" };
    // Local documents Project-X opens safely (validated, rooted, non-UNC files only).
    public static readonly string[] FileTypes = { ".htm", ".html", ".pdf", ".webp" };
    public static string OpenWithKey(string type) { return @"Software\Classes\" + type + @"\OpenWithProgids"; }

    public static string OpenCommand(string exe) { return "\"" + exe + "\" \"%1\""; }

    public static void Register(RegistryKey hive, string exe) {
        if (hive == null) throw new ArgumentNullException("hive");
        if (String.IsNullOrEmpty(exe) || !System.IO.Path.IsPathRooted(exe)) throw new ArgumentException("Use the full path to Project-X.exe.");
        string icon = "\"" + exe + "\",0";
        using (RegistryKey key = hive.CreateSubKey(ClassKey)) {
            key.SetValue("", "Project-X HTML Document");
            key.SetValue("FriendlyTypeName", "Project-X HTML Document");
            using (RegistryKey app = key.CreateSubKey("Application")) {
                app.SetValue("ApplicationName", AppName);
                app.SetValue("ApplicationIcon", icon);
                app.SetValue("ApplicationDescription", "Private, secure Project-X web browser");
            }
            using (RegistryKey def = key.CreateSubKey("DefaultIcon")) def.SetValue("", icon);
            using (RegistryKey cmd = key.CreateSubKey(@"shell\open\command")) cmd.SetValue("", OpenCommand(exe));
        }
        using (RegistryKey client = hive.CreateSubKey(ClientKey)) {
            client.SetValue("", AppName);
            using (RegistryKey def = client.CreateSubKey("DefaultIcon")) def.SetValue("", icon);
            using (RegistryKey cmd = client.CreateSubKey(@"shell\open\command")) cmd.SetValue("", "\"" + exe + "\"");
            using (RegistryKey caps = client.CreateSubKey("Capabilities")) {
                caps.SetValue("ApplicationName", AppName);
                caps.SetValue("ApplicationDescription", "Private, secure Project-X web browser");
                caps.SetValue("ApplicationIcon", icon);
                using (RegistryKey urls = caps.CreateSubKey("URLAssociations"))
                    foreach (string scheme in Schemes) urls.SetValue(scheme, ProgId);
                using (RegistryKey files = caps.CreateSubKey("FileAssociations"))
                    foreach (string type in FileTypes) files.SetValue(type, ProgId);
                using (RegistryKey menu = caps.CreateSubKey("StartMenu")) menu.SetValue("StartMenuInternet", AppName);
            }
        }
        // List Project-X under "Open with" for each local type without taking over the current default.
        foreach (string type in FileTypes)
            using (RegistryKey openWith = hive.CreateSubKey(OpenWithKey(type))) openWith.SetValue(ProgId, new byte[0], RegistryValueKind.None);
        using (RegistryKey apps = hive.CreateSubKey(RegisteredKey)) apps.SetValue(AppName, CapabilitiesKey);
        Notify(hive);
    }

    // The executable the current registration opens, or null.
    public static string RegisteredCommand(RegistryKey hive) {
        using (RegistryKey cmd = hive.OpenSubKey(ClassKey + @"\shell\open\command")) {
            return cmd == null ? null : cmd.GetValue("") as string;
        }
    }

    public static bool IsRegistered(RegistryKey hive, string exe) {
        return String.Equals(RegisteredCommand(hive), OpenCommand(exe), StringComparison.OrdinalIgnoreCase);
    }

    // Removes the registration only when it belongs to this copy (or any copy when exe is null).
    public static bool Unregister(RegistryKey hive, string exe) {
        string command = RegisteredCommand(hive);
        if (exe != null && command != null && !String.Equals(command, OpenCommand(exe), StringComparison.OrdinalIgnoreCase)) return false;
        hive.DeleteSubKeyTree(ClassKey, false);
        hive.DeleteSubKeyTree(ClientKey, false);
        foreach (string type in FileTypes)
            using (RegistryKey openWith = hive.OpenSubKey(OpenWithKey(type), true)) {
                if (openWith != null) openWith.DeleteValue(ProgId, false);
            }
        using (RegistryKey apps = hive.OpenSubKey(RegisteredKey, true)) {
            if (apps != null) apps.DeleteValue(AppName, false);
        }
        Notify(hive);
        return true;
    }

    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
    static void Notify(RegistryKey hive) {
        // Only tell Explorer about real HKCU changes, not test hives.
        if (hive.Name != Registry.CurrentUser.Name) return;
        try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch (Exception) {}
    }
}
