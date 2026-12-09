using System.IO;
using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Net;
using System.Windows;
using System.Windows.Controls;

namespace FileExplorer;

public enum HashAlgorithmChoice { XXHash3, SHA256, SHA512 }

public sealed record ManifestEntry(string Path, long Length, string Algorithm, string Digest, DateTime LastWriteUtc);
public sealed record FolderManifest(int FormatVersion, string Application, string ToolVersion, DateTime CreatedUtc, string RootLabel, string Algorithm,
    List<ManifestEntry> Files, List<string> Errors);
public sealed record TransferFileRecord(string RelativePath, string SourcePath, string DestinationPath, long Length, DateTime SourceLastWriteUtc, string Outcome, string SourceDigest = "", string DestinationDigest = "");
public sealed record TransferReport(int FormatVersion, string Application, string ToolVersion, DateTime StartedUtc, DateTime FinishedUtc, string Operation, string Destination, string Algorithm, string OverallResult, int FileCount, int FailedCount, int SkippedCount, List<TransferFileRecord> Files, List<string> Errors);
public sealed record FileCheck(string Path, string Status, long ExpectedLength, long ActualLength, string ExpectedDigest, string ActualDigest, string Detail);
public sealed record FolderCheckResult(DateTime CheckedUtc, string Root, string Algorithm, List<FileCheck> Checks, List<string> ExtraFiles, List<string> Errors)
{
    public int Matched => Checks.Count(x => x.Status == "MATCH");
    public int Missing => Checks.Count(x => x.Status == "MISSING");
    public int Changed => Checks.Count(x => x.Status == "CHANGED");
    public int Unreadable => Checks.Count(x => x.Status == "UNREADABLE");
    public bool Passed => Missing == 0 && Changed == 0 && Unreadable == 0 && ExtraFiles.Count == 0 && Errors.Count == 0;
}

public static class VerificationService
{
    public const string ManifestExtension = ".filelabs-manifest.json";
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

    public static string HashFile(string path, string algorithm)
    {
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);
        byte[] digest = algorithm switch
        {
            "CRC-32" => HashCrc32(input),
            "CRC-64" => HashCrc64(input),
            "XXH64" => HashXx64(input),
            "MD5" => MD5.HashData(input),
            "SHA-1" => SHA1.HashData(input),
            "SHA-256" => SHA256.HashData(input),
            "SHA-384" => SHA384.HashData(input),
            "SHA-512" => SHA512.HashData(input),
            "SHA3-256" => SHA3_256.HashData(input),
            "xxHash3" => HashXx(input),
            _ => throw new ArgumentException("Unsupported hash algorithm: " + algorithm)
        };
        return Convert.ToHexString(digest).ToLowerInvariant();
    }

    static byte[] HashXx(Stream input)
    {
        var hash = new XxHash3();
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) hash.Append(buffer.AsSpan(0, read));
        return hash.GetCurrentHash();
    }

    static byte[] HashCrc32(Stream input) { var hash = new Crc32(); AppendAll(hash, input); return hash.GetCurrentHash(); }
    static byte[] HashCrc64(Stream input) { var hash = new Crc64(); AppendAll(hash, input); return hash.GetCurrentHash(); }
    static byte[] HashXx64(Stream input) { var hash = new XxHash64(); AppendAll(hash, input); return hash.GetCurrentHash(); }
    static void AppendAll(NonCryptographicHashAlgorithm hash, Stream input)
    {
        var buffer = new byte[1024 * 1024];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0) hash.Append(buffer.AsSpan(0, read));
    }

    public static FolderManifest CreateManifest(string root, string outputPath, string algorithm, CancellationToken token = default)
    {
        root = NormalizeRoot(root);
        var entries = new List<ManifestEntry>();
        var errors = new List<string>();
        foreach (var path in EnumerateFiles(root, errors, token))
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetFullPath(path).Equals(Path.GetFullPath(outputPath), StringComparison.OrdinalIgnoreCase) || path.Equals(outputPath + ".tmp", StringComparison.OrdinalIgnoreCase)) continue;
            var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
            try
            {
                var before = new FileInfo(path);
                long length = before.Length;
                DateTime modified = before.LastWriteTimeUtc;
                string digest = HashFile(path, algorithm);
                var after = new FileInfo(path);
                if (!after.Exists || after.Length != length || after.LastWriteTimeUtc != modified)
                {
                    errors.Add(relative + ": changed while hashing; not included as trusted");
                    continue;
                }
                entries.Add(new(relative, length, algorithm, digest, modified));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(relative + ": " + ex.Message);
            }
        }
        var manifest = new FolderManifest(1, "FileLabs-Verified", typeof(App).Assembly.GetName().Version?.ToString() ?? "unknown", DateTime.UtcNow, root, algorithm,
            entries.OrderBy(x => x.Path, StringComparer.Ordinal).ToList(), errors);
        WriteJsonAtomic(outputPath, manifest);
        return manifest;
    }

    public static FolderCheckResult VerifyManifest(string manifestPath, string root, CancellationToken token = default)
    {
        var manifest = JsonSerializer.Deserialize<FolderManifest>(File.ReadAllText(manifestPath), JsonOptions)
            ?? throw new InvalidDataException("The manifest is empty or invalid.");
        if (manifest.FormatVersion != 1) throw new InvalidDataException("This manifest format version is not supported.");
        root = NormalizeRoot(root);
        string rootPrefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        var checks = new List<FileCheck>();
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(entry.Path) || Path.IsPathRooted(entry.Path) || entry.Path.Split('/', '\\').Any(p => p == ".."))
            {
                checks.Add(new(entry.Path ?? "", "UNREADABLE", entry.Length, -1, entry.Digest, "", "Unsafe path in manifest; refused"));
                continue;
            }
            string candidate = Path.GetFullPath(Path.Combine(root, entry.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            {
                checks.Add(new(entry.Path, "UNREADABLE", entry.Length, -1, entry.Digest, "", "Path resolves outside the selected folder; refused"));
                continue;
            }
            expected.Add(entry.Path.Replace('\\', '/'));
            if (entry.Algorithm is not ("xxHash3" or "SHA-256" or "SHA-512"))
            {
                checks.Add(new(entry.Path, "UNREADABLE", entry.Length, -1, entry.Digest, "", "Unsupported hash algorithm in manifest"));
                continue;
            }
            if (HasReparsePoint(root, candidate))
            {
                checks.Add(new(entry.Path, "UNREADABLE", entry.Length, -1, entry.Digest, "", "Path crosses a symbolic link or junction; refused"));
                continue;
            }
            if (!File.Exists(candidate))
            {
                checks.Add(new(entry.Path, "MISSING", entry.Length, -1, entry.Digest, "", "File is missing"));
                continue;
            }
            try
            {
                var before = new FileInfo(candidate);
                long length = before.Length;
                string actual = HashFile(candidate, entry.Algorithm);
                var after = new FileInfo(candidate);
                if (!after.Exists || after.Length != length || after.LastWriteTimeUtc != before.LastWriteTimeUtc)
                    checks.Add(new(entry.Path, "UNREADABLE", entry.Length, length, entry.Digest, actual, "File changed while being checked"));
                else if (length != entry.Length || !actual.Equals(entry.Digest, StringComparison.OrdinalIgnoreCase))
                    checks.Add(new(entry.Path, "CHANGED", entry.Length, length, entry.Digest, actual, "Size or digest differs"));
                else checks.Add(new(entry.Path, "MATCH", entry.Length, length, entry.Digest, actual, "Byte-for-byte match"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                checks.Add(new(entry.Path, "UNREADABLE", entry.Length, -1, entry.Digest, "", ex.Message));
            }
        }
        var extras = new List<string>();
        var errors = manifest.Errors?.ToList() ?? new List<string>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(root, "*", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                token.ThrowIfCancellationRequested();
                string relative = Path.GetRelativePath(root, path).Replace('\\', '/');
                if (!expected.Contains(relative) && !Path.GetFullPath(path).Equals(Path.GetFullPath(manifestPath), StringComparison.OrdinalIgnoreCase))
                    extras.Add(relative);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { errors.Add(ex.Message); }
        return new(DateTime.UtcNow, root, manifest.Algorithm, checks, extras.OrderBy(x => x, StringComparer.Ordinal).ToList(), errors);
    }

    public static void WriteTransferReport(TransferReport report, string htmlPath)
    {
        var counts = report.Files.GroupBy(f => f.Outcome ?? "UNKNOWN")
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
        int Count(string key) => counts.GetValueOrDefault(key);
        string Reason(TransferFileRecord f) => f.Outcome switch
        {
            "MATCH" => "Source and destination hashes match.",
            "MISMATCH" => "The source and destination hashes differ. The destination file may be incomplete or may have changed.",
            "UNREADABLE" => "The file could not be read consistently during verification. Check the transfer errors below.",
            "FAILED" => "The file could not be copied. See the transfer error details below.",
            "SKIPPED" => "The file was skipped because of the conflict decision.",
            "MOVED_NO_HASH" => "Moved on the same volume; a separate hash comparison was not performed.",
            "NOT_CHECKED" => "Hash verification was not enabled for this transfer.",
            "NOT_VERIFIED" => "No verification result was recorded for this file.",
            _ => "Verification status: " + (f.Outcome ?? "Unknown")
        };
        bool verified = report.OverallResult == "VERIFIED";
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>FileLabs transfer report</title><style>")
            .Append("body{font:14px Segoe UI,Arial;margin:32px;color:#20242b}h1{margin-bottom:8px}.status{font-size:22px;font-weight:700;margin:12px 0}.pass{color:#087443}.fail{color:#b42318}.summary{display:flex;flex-wrap:wrap;gap:10px;margin:18px 0}.metric{border:1px solid #ddd;border-radius:8px;padding:10px 14px;min-width:110px}.metric b{display:block;font-size:20px}table{border-collapse:collapse;width:100%;margin-top:20px}th,td{padding:8px;border-bottom:1px solid #ddd;text-align:left;vertical-align:top;word-break:break-word}.result{white-space:nowrap;text-align:center;width:100px;font-weight:700}.size{white-space:nowrap}.ok{color:#087443}.bad{color:#b42318}.warn{color:#946200}.digest{font:12px Consolas,monospace;max-width:260px}.detail{min-width:220px}</style></head><body>")
            .Append("<h1>FileLabs transfer verification report</h1><div class=\"status ").Append(verified ? "pass" : "fail").Append("\">")
            .Append(E(report.OverallResult)).Append("</div><p>Application: FileLabs-Verified ").Append(E(report.ToolVersion)).Append("<br>Operation: ").Append(E(report.Operation)).Append("<br>Destination: ").Append(E(report.Destination))
            .Append("<br>Algorithm: ").Append(E(report.Algorithm)).Append("<br>Started: ").Append(report.StartedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture))
            .Append("<br>Finished: ").Append(report.FinishedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)).Append("</p>")
            .Append("<div class=\"summary\">")
            .Append("<div class=\"metric\"><b>").Append(Count("MATCH").ToString("N0")).Append("</b>Matched</div>")
            .Append("<div class=\"metric\"><b class=\"fail\">").Append(Count("MISMATCH").ToString("N0")).Append("</b>Hash mismatches</div>")
            .Append("<div class=\"metric\"><b class=\"fail\">").Append(Count("UNREADABLE").ToString("N0")).Append("</b>Unreadable</div>")
            .Append("<div class=\"metric\"><b class=\"fail\">").Append(Count("FAILED").ToString("N0")).Append("</b>Copy failures</div>")
            .Append("<div class=\"metric\"><b class=\"warn\">").Append(Count("SKIPPED").ToString("N0")).Append("</b>Skipped</div>")
            .Append("<div class=\"metric\"><b>").Append((Count("NOT_VERIFIED") + Count("NOT_CHECKED") + Count("MOVED_NO_HASH")).ToString("N0")).Append("</b>Not hash-verified</div>")
            .Append("</div><p>Files recorded: ").Append(report.FileCount.ToString("N0")).Append(" · Transfer failures: ").Append(report.FailedCount.ToString("N0"))
            .Append(" · Skipped: ").Append(report.SkippedCount.ToString("N0")).Append("</p>")
            .Append("<table><tr><th>Result</th><th>Relative path</th><th>Size</th><th>Details</th><th>Source digest</th><th>Destination digest</th></tr>");
        foreach (var f in report.Files)
        {
            string outcome = f.Outcome ?? "UNKNOWN";
            bool matched = outcome == "MATCH";
            string cls = matched ? "ok" : outcome is "SKIPPED" or "NOT_CHECKED" or "MOVED_NO_HASH" or "NOT_VERIFIED" ? "warn" : "bad";
            string symbol = matched ? "&#10003;" : outcome is "SKIPPED" or "NOT_CHECKED" or "MOVED_NO_HASH" or "NOT_VERIFIED" ? "&#9888;" : "&#10007;";
            html.Append("<tr><td class=\"result ").Append(cls).Append("\">").Append(symbol).Append(" ").Append(E(outcome)).Append("</td><td>")
                .Append(E(f.RelativePath)).Append("</td><td class=\"size\">")
                .Append((f.Length / (1024d * 1024d)).ToString("N2", System.Globalization.CultureInfo.InvariantCulture)).Append(" MB</td><td class=\"detail\">")
                .Append(E(Reason(f))).Append("<br><small>Source: ").Append(E(f.SourcePath)).Append("<br>Destination: ").Append(E(f.DestinationPath)).Append("</small></td><td class=\"digest\">")
                .Append(E(f.SourceDigest)).Append("</td><td class=\"digest\">").Append(E(f.DestinationDigest)).Append("</td></tr>");
        }
        foreach (var error in report.Errors)
            html.Append("<tr><td class=\"result bad\">ERROR</td><td colspan=\"5\">").Append(E(error)).Append("</td></tr>");
        html.Append("</table><p>A successful hash comparison demonstrates byte-for-byte agreement at verification time. This report does not independently authenticate the source media, operator, or chain of custody.</p></body></html>");
        File.WriteAllText(htmlPath, html.ToString(), Encoding.UTF8);
    }

    public static string WriteFolderReport(FolderCheckResult result, string outputPath)
    {
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>FileLabs verification report</title><style>")
            .Append("body{font:14px Segoe UI,Arial;margin:32px;color:#20242b}h1{margin-bottom:4px}.pass{color:#087443}.fail{color:#b42318}")
            .Append("table{border-collapse:collapse;width:100%;margin-top:20px}th,td{padding:8px;border-bottom:1px solid #ddd;text-align:left;word-break:break-word}")
            .Append("</style></head><body><h1>FileLabs folder verification</h1><p>")
            .Append(result.Passed ? "<strong class=\"pass\">PASS — all recorded files match</strong>" : "<strong class=\"fail\">NOT VERIFIED — discrepancies or errors found</strong>")
            .Append("</p><p>Root: ").Append(E(result.Root)).Append("<br>Algorithm: ").Append(E(result.Algorithm))
            .Append("<br>Checked (UTC): ").Append(result.CheckedUtc.ToString("O")).Append("</p><p>Matched: ").Append(result.Matched)
            .Append(" · Missing: ").Append(result.Missing).Append(" · Changed: ").Append(result.Changed)
            .Append(" · Unreadable: ").Append(result.Unreadable).Append(" · Extra: ").Append(result.ExtraFiles.Count).Append("</p><table><tr><th>Status</th><th>Path</th><th>Detail</th></tr>");
        foreach (var c in result.Checks) html.Append("<tr><td>").Append(E(c.Status)).Append("</td><td>").Append(E(c.Path)).Append("</td><td>").Append(E(c.Detail)).Append("</td></tr>");
        foreach (var x in result.ExtraFiles) html.Append("<tr><td>EXTRA</td><td>").Append(E(x)).Append("</td><td>Not present in manifest</td></tr>");
        foreach (var x in result.Errors) html.Append("<tr><td>ERROR</td><td></td><td>").Append(E(x)).Append("</td></tr>");
        html.Append("</table><p>Matching hashes demonstrate byte-for-byte agreement with this manifest. They do not establish the provenance or authenticity of the manifest itself.</p></body></html>");
        File.WriteAllText(outputPath, html.ToString(), Encoding.UTF8);
        return outputPath;
    }

    static bool HasReparsePoint(string root, string candidate)
    {
        if (Directory.Exists(root) && File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint)) return true;
        string current = Path.GetDirectoryName(candidate) ?? root;
        while (!string.Equals(current, root, StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(current) || Directory.Exists(current))
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return true;
            string parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || parent == current) break;
            current = parent;
        }
        return File.Exists(candidate) && File.GetAttributes(candidate).HasFlag(FileAttributes.ReparsePoint);
    }

    static List<string> EnumerateFiles(string root, List<string> errors, CancellationToken token)
    {
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            token.ThrowIfCancellationRequested();
            string directory = pending.Pop();
            try
            {
                foreach (var file in Directory.EnumerateFiles(directory))
                {
                    token.ThrowIfCancellationRequested();
                    files.Add(file);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(Path.GetRelativePath(root, directory) + ": unable to enumerate files: " + ex.Message);
            }
            try
            {
                foreach (var child in Directory.EnumerateDirectories(directory))
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        if (!File.GetAttributes(child).HasFlag(FileAttributes.ReparsePoint))
                            pending.Push(child);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        errors.Add(Path.GetRelativePath(root, child) + ": unable to inspect directory: " + ex.Message);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add(Path.GetRelativePath(root, directory) + ": unable to enumerate subfolders: " + ex.Message);
            }
        }
        return files;
    }

    static string NormalizeRoot(string path)
    {
        string full = Path.GetFullPath(path);
        string drive = Path.GetPathRoot(full) ?? "";
        return full.Equals(drive, StringComparison.OrdinalIgnoreCase) ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    public static void WriteJsonAtomic<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, JsonOptions), Encoding.UTF8);
        File.Move(temp, path, true);
    }

    static string E(string value) => WebUtility.HtmlEncode(value ?? "");
}

public sealed class VerificationWindow : Window
{
    readonly TextBlock status = new() { Text = "Create a manifest for a folder, or verify a folder against an existing manifest.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) };
    readonly ComboBox algorithm = new() { Width = 150, Margin = new Thickness(8, 0, 0, 0), ItemsSource = new[] { "xxHash3", "SHA-256", "SHA-512" }, SelectedItem = "SHA-256" };

    public VerificationWindow(Window owner)
    {
        Owner = owner; Title = "FileLabs verification tools"; Width = 620; Height = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = System.Windows.Media.Brushes.White; Foreground = System.Windows.Media.Brushes.Black;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(new TextBlock { Text = "Folder integrity", FontSize = 22, FontWeight = FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = "Hash a folder into a versioned manifest, then verify that folder later. Reports identify missing, changed, extra and unreadable files.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 12) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new TextBlock { Text = "Hash algorithm", VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(algorithm);
        panel.Children.Add(row);
        var create = new Button { Content = "Create folder manifest…", Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 16, 0, 6), HorizontalAlignment = HorizontalAlignment.Left };
        create.Click += Create_Click; panel.Children.Add(create);
        var verify = new Button { Content = "Verify folder against manifest…", Padding = new Thickness(12, 8, 12, 8), HorizontalAlignment = HorizontalAlignment.Left };
        verify.Click += Verify_Click; panel.Children.Add(verify);
        panel.Children.Add(status);
        Content = panel;
    }

    async void Create_Click(object sender, RoutedEventArgs e)
    {
        var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Select the folder to hash" };
        if (folder.ShowDialog(this) != true) return;
        var save = new Microsoft.Win32.SaveFileDialog { Title = "Save folder manifest", Filter = "FileLabs manifest (*.filelabs-manifest.json)|*.filelabs-manifest.json", FileName = "folder.filelabs-manifest.json", InitialDirectory = folder.FolderName };
        if (save.ShowDialog(this) != true) return;
        try
        {
            status.Text = "Hashing files…";
            var manifest = await Task.Run(() => VerificationService.CreateManifest(folder.FolderName, save.FileName, algorithm.SelectedItem?.ToString() ?? "SHA-256"));
            status.Text = $"Manifest created: {manifest.Files.Count:N0} files recorded; {manifest.Errors.Count:N0} read/change errors. Saved to {save.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) { status.Text = "Manifest failed: " + ex.Message; }
    }

    async void Verify_Click(object sender, RoutedEventArgs e)
    {
        var open = new Microsoft.Win32.OpenFileDialog { Title = "Select a FileLabs manifest", Filter = "FileLabs manifest (*.filelabs-manifest.json)|*.filelabs-manifest.json|JSON files (*.json)|*.json" };
        if (open.ShowDialog(this) != true) return;
        var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Select the folder to verify" };
        if (folder.ShowDialog(this) != true) return;
        var save = new Microsoft.Win32.SaveFileDialog { Title = "Save verification report", Filter = "HTML report (*.html)|*.html", FileName = "FileLabs-verification-report.html", InitialDirectory = folder.FolderName };
        if (save.ShowDialog(this) != true) return;
        try
        {
            status.Text = "Verifying files…";
            var result = await Task.Run(() => VerificationService.VerifyManifest(open.FileName, folder.FolderName));
            VerificationService.WriteFolderReport(result, save.FileName);
            status.Text = $"{(result.Passed ? "PASS" : "NOT VERIFIED")}: {result.Matched} matched, {result.Missing} missing, {result.Changed} changed, {result.Unreadable} unreadable, {result.ExtraFiles.Count} extra. Report: {save.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException) { status.Text = "Verification failed: " + ex.Message; }
    }
}
