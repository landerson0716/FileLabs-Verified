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

    static void Register()
    {
        string exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "FileLabs.exe");
        // %1, not %*: the old ("Show more options") menu does not expand %*; it drops it, so the app got the
        // switch and no file, and every command looked like it did nothing (1.0.83 report).
        foreach (string root in new[] { @"Software\Classes\*\shell", @"Software\Classes\Directory\shell" })
        {
            AddVerb(root + @"\FileLabs.Copy", "Copy with FileLabs", $"\"{exe}\" --explorer-background-copy \"%1\"");
            AddVerb(root + @"\FileLabs.Move", "Move with FileLabs", $"\"{exe}\" --explorer-background-move \"%1\"");
        }

        string hashRoot = Classes + @"\*\shell\FileLabs.Hash";
        using (var key = Registry.CurrentUser.CreateSubKey(hashRoot))
        {
            key.SetValue("MUIVerb", "Calculate hashes with FileLabs");
            key.SetValue("SubCommands", "");
            key.SetValue("Icon", exe);
            key.SetValue("MultiSelectModel", "Player");
        }
        using (var shell = Registry.CurrentUser.CreateSubKey(hashRoot + @"\shell"))
        {
            // No per-item icon: Explorer takes each one out of the 80 MB exe while it builds the menu, and ten
            // copies of the same picture made the old menu slow to open (1.0.87 report). The parent has one.
            foreach (string algorithm in Algorithms)
                AddVerb(hashRoot + @"\shell\FileLabs." + algorithm.Replace("-", "").Replace("#", "3"),
                    algorithm, $"\"{exe}\" --explorer-hash \"{algorithm}\" \"%1\"", withIcon: false);
        }
    }

    static void AddVerb(string keyPath, string label, string command, bool withIcon = true)
    {
        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        key.SetValue("", label);
        if (withIcon) key.SetValue("Icon", Environment.ProcessPath ?? "FileLabs.exe");
        key.SetValue("MultiSelectModel", "Player");
        using var cmd = Registry.CurrentUser.CreateSubKey(keyPath + @"\command");
        cmd.SetValue("", command);
    }

    static void Unregister()
    {
        foreach (string path in new[] {
            Classes + @"\*\shell\FileLabs.Copy", Classes + @"\*\shell\FileLabs.Move",
            Classes + @"\Directory\shell\FileLabs.Copy", Classes + @"\Directory\shell\FileLabs.Move",
            Classes + @"\*\shell\FileLabs.Hash"
        }) Registry.CurrentUser.DeleteSubKeyTree(path, false);
    }
}
