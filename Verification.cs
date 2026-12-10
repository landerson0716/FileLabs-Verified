using System.IO;
using System.IO.Hashing;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace FileExplorer;

public sealed record TransferFileRecord(string RelativePath, string SourcePath, string DestinationPath, long Length, DateTime SourceLastWriteUtc, string Outcome, string SourceDigest = "", string DestinationDigest = "");
public sealed record TransferReport(int FormatVersion, string Application, string ToolVersion, DateTime StartedUtc, DateTime FinishedUtc, string Operation, string Destination, string Algorithm, string OverallResult, int FileCount, int FailedCount, int SkippedCount, List<TransferFileRecord> Files, List<string> Errors);

public static class VerificationService
{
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

    public static void WriteTransferReport(TransferReport report, string htmlPath)
    {
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>FileLabs transfer report</title><style>")
            .Append("body{font:14px Segoe UI,Arial;margin:32px;color:#20242b}table{border-collapse:collapse;width:100%;margin-top:20px}th,td{padding:8px;border-bottom:1px solid #ddd;text-align:left;word-break:break-word}.result{white-space:nowrap;text-align:center;width:64px;font-size:18px;font-weight:700}.size{white-space:nowrap}.pass{color:#087443}.fail{color:#b42318}</style></head><body>")
            .Append("<h1>FileLabs transfer verification report</h1><h2 class=\"").Append(report.OverallResult == "VERIFIED" ? "pass" : "fail").Append("\">")
            .Append(E(report.OverallResult)).Append("</h2><p>Application: FileLabs-Verified ").Append(E(report.ToolVersion)).Append("<br>Operation: ").Append(E(report.Operation)).Append("<br>Destination: ").Append(E(report.Destination))
            .Append("<br>Algorithm: ").Append(E(report.Algorithm)).Append("<br>Started: ").Append(report.StartedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture))
            .Append("<br>Finished: ").Append(report.FinishedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture)).Append("</p><p>Files recorded: ").Append(report.FileCount)
            .Append(" · Failed: ").Append(report.FailedCount).Append(" · Skipped: ").Append(report.SkippedCount).Append("</p><table><tr><th>Result</th><th>Relative path</th><th>Size</th><th>Source</th><th>Destination file</th><th>Source digest</th><th>Destination digest</th></tr>");
        foreach (var f in report.Files)
        {
            bool matched = f.Outcome == "MATCH";
            html.Append("<tr><td class=\"result ").Append(matched ? "pass" : "fail").Append("\" title=\"").Append(E(f.Outcome)).Append("\">")
                .Append(matched ? "&#10003;" : "&#10007;").Append("</td><td>").Append(E(f.RelativePath)).Append("</td><td class=\"size\">")
                .Append((f.Length / (1024d * 1024d)).ToString("N2", System.Globalization.CultureInfo.InvariantCulture)).Append(" MB")
                .Append("</td><td>").Append(E(f.SourcePath)).Append("</td><td>").Append(E(f.DestinationPath)).Append("</td><td>").Append(E(f.SourceDigest)).Append("</td><td>").Append(E(f.DestinationDigest)).Append("</td></tr>");
        }
        foreach (var error in report.Errors) html.Append("<tr><td>ERROR</td><td colspan=\"6\">").Append(E(error)).Append("</td></tr>");
        html.Append("</table><p>A successful hash comparison demonstrates byte-for-byte agreement at verification time. This report does not independently authenticate the source media, operator, or chain of custody.</p></body></html>");
        File.WriteAllText(htmlPath, html.ToString(), Encoding.UTF8);
    }

    static string E(string value) => WebUtility.HtmlEncode(value ?? "");
}
