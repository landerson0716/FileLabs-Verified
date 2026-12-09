using Microsoft.Win32;
using System.IO;

namespace FileExplorer;

internal static class ExplorerIntegration
{
    const string Classes = @"Software\Classes";
    static readonly string[] Algorithms = { "CRC-32", "CRC-64", "XXH64", "MD5", "SHA-1", "SHA-256", "SHA-384", "SHA-512", "SHA3-256", "xxHash3" };

    internal static void SetRegistered(bool enabled)
    {
        if (enabled) Register(); else Unregister();
    }

    static readonly string CopyClsid = "{9F6B6E11-2A19-4B30-9D42-618B71312001}";
    static readonly string MoveClsid = "{9F6B6E12-2A19-4B30-9D42-618B71312002}";
    static readonly string HashClsid = "{9F6B6E13-2A19-4B30-9D42-618B71312003}";

    static void Register()
    {
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FileLabs.exe");
        string dll = Path.Combine(AppContext.BaseDirectory, "ExplorerCommand.dll");
        if (!File.Exists(dll))
            throw new FileNotFoundException("The Windows Explorer command extension is missing.", dll);

        // Register the in-process COM server per-user. This avoids MSIX/AppX deployment,
        // developer mode and sideloading policy while exposing IExplorerCommand to Explorer.
        RegisterComClass(CopyClsid, dll);
        RegisterComClass(MoveClsid, dll);
        RegisterComClass(HashClsid, dll);

        foreach (string root in new[] { @"Software\Classes\*\shell", @"Software\Classes\Directory\shell" })
        {
            RegisterModernVerb(root + @"\FileLabs.Copy", "Copy with FileLabs", CopyClsid, exe);
            RegisterModernVerb(root + @"\FileLabs.Move", "Move with FileLabs", MoveClsid, exe);
        }
        RegisterModernVerb(@"Software\Classes\*\shell\FileLabs.Hash", "Calculate hashes with FileLabs", HashClsid, exe);

        // Keep classic verbs as a fallback under Show more options.
        foreach (string root in new[] { @"Software\Classes\*\shell", @"Software\Classes\Directory\shell" })
        {
            AddVerb(root + @"\FileLabs.Copy", "Copy with FileLabs", "\"" + exe + "\" --explorer-copy \"%1\"");
            AddVerb(root + @"\FileLabs.Move", "Move with FileLabs", "\"" + exe + "\" --explorer-move \"%1\"");
        }
        string hashRoot = Classes + @"\*\shell\FileLabs.Hash";
        using (var key = Registry.CurrentUser.CreateSubKey(hashRoot))
        {
            key.SetValue("MUIVerb", "Calculate hashes with FileLabs");
            key.SetValue("SubCommands", "");
            key.SetValue("Icon", exe);
            key.SetValue("MultiSelectModel", "Single");
        }
        using (var shell = Registry.CurrentUser.CreateSubKey(hashRoot + @"\shell"))
        {
            foreach (string algorithm in Algorithms)
                AddVerb(hashRoot + @"\shell\FileLabs." + algorithm.Replace("-", "").Replace("#", "3"),
                    algorithm, "\"" + exe + "\" --explorer-hash \"" + algorithm + "\" \"%1\"");
        }
    }

    static void RegisterComClass(string clsid, string dll)
    {
        using var key = Registry.CurrentUser.CreateSubKey(Classes + @"\CLSID\" + clsid + @"\InprocServer32");
        key.SetValue("", dll);
        key.SetValue("ThreadingModel", "Apartment");
    }

    static void RegisterModernVerb(string keyPath, string label, string clsid, string exe)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue("MUIVerb", label);
        key.SetValue("ExplorerCommandHandler", clsid);
        key.SetValue("Icon", exe);
        key.SetValue("MultiSelectModel", "Player");
    }

    static void AddVerb(string keyPath, string label, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue("", label);
        key.SetValue("Icon", Environment.ProcessPath ?? "FileLabs.exe");
        key.SetValue("MultiSelectModel", "Single");
        using var cmd = Registry.CurrentUser.CreateSubKey(keyPath + @"\command");
        cmd.SetValue("", command);
    }

    static void Unregister()
    {
        foreach (string path in new[] {
            Classes + @"\*\shell\FileLabs.Copy", Classes + @"\*\shell\FileLabs.Move",
            Classes + @"\Directory\shell\FileLabs.Copy", Classes + @"\Directory\shell\FileLabs.Move",
            Classes + @"\*\shell\FileLabs.Hash",
            Classes + @"\CLSID\" + CopyClsid + @"\InprocServer32",
            Classes + @"\CLSID\" + MoveClsid + @"\InprocServer32",
            Classes + @"\CLSID\" + HashClsid + @"\InprocServer32"
        }) Registry.CurrentUser.DeleteSubKeyTree(path, false);
    }
}
