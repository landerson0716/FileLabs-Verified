using System.IO;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FileExplorer;

public sealed class HashingWindow : Window
{
    public static readonly string[] Algorithms =
    {
        "CRC-32", "CRC-64", "XXH64", "MD5", "SHA-1", "SHA-256",
        "SHA-384", "SHA-512", "SHA3-256", "xxHash3"
    };

    readonly string[] paths;
    readonly string algorithm;
    readonly DataGrid grid = new() { AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, HeadersVisibility = DataGridHeadersVisibility.Column, GridLinesVisibility = DataGridGridLinesVisibility.Horizontal, MinHeight = 220 };
    readonly TextBlock status = new() { Text = "Ready", Margin = new Thickness(0, 8, 0, 0) };
    readonly ProgressBar progress = new() { Height = 7, Minimum = 0, Margin = new Thickness(0, 8, 0, 0) };
    readonly Button save = new() { Content = "Save HTML report…", Padding = new Thickness(14, 8, 14, 8), IsEnabled = false };
    readonly List<HashRow> rows = new();

    sealed class HashRow
    {
        public string File { get; set; }
        public string Size { get; set; }
        public string Hash { get; set; }
        public string Result { get; set; }
    }

    public HashingWindow(Window owner, IEnumerable<string> files, string selectedAlgorithm)
    {
        if (owner != null) Owner = owner;
        paths = files.Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        algorithm = selectedAlgorithm;
        Title = "FileLabs — Calculate file hashes";
        Width = 1050; Height = 620; MinWidth = 760; MinHeight = 420;
        WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen;
        Background = Brushes.White; Foreground = Brushes.Black;
        var panel = new DockPanel { Margin = new Thickness(18) };
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        header.Children.Add(new TextBlock { Text = "File hash results", FontSize = 23, FontWeight = FontWeights.SemiBold });
        header.Children.Add(new TextBlock { Text = paths.Length.ToString("N0") + " file(s)  ·  Algorithm: " + algorithm, Foreground = Brushes.DimGray, Margin = new Thickness(0, 4, 0, 0) });
        DockPanel.SetDock(header, Dock.Top); panel.Children.Add(header);
        var footer = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var close = new Button { Content = "Close", Padding = new Thickness(14, 8, 14, 8), Margin = new Thickness(0, 0, 8, 0) };
        close.Click += (_, _) => Close();
        save.Click += Save_Click;
        buttons.Children.Add(save); buttons.Children.Add(close);
        footer.Children.Add(status); footer.Children.Add(progress); footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom); panel.Children.Add(footer);
        grid.Columns.Add(new DataGridTextColumn { Header = "File", Binding = new System.Windows.Data.Binding(nameof(HashRow.File)), Width = new DataGridLength(2, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Size", Binding = new System.Windows.Data.Binding(nameof(HashRow.Size)), Width = 105 });
        grid.Columns.Add(new DataGridTextColumn { Header = algorithm, Binding = new System.Windows.Data.Binding(nameof(HashRow.Hash)), Width = new DataGridLength(3, DataGridLengthUnitType.Star) });
        grid.Columns.Add(new DataGridTextColumn { Header = "Result", Binding = new System.Windows.Data.Binding(nameof(HashRow.Result)), Width = 150 });
        panel.Children.Add(grid);
        Content = panel;
        Loaded += async (_, _) => await CalculateAsync();
    }

    async Task CalculateAsync()
    {
        progress.Maximum = Math.Max(1, paths.Length);
        for (int i = 0; i < paths.Length; i++)
        {
            string path = paths[i];
            var row = new HashRow { File = path, Size = "", Hash = "", Result = "Hashing…" };
            rows.Add(row); grid.Items.Add(row);
            try
            {
                var before = new FileInfo(path);
                long length = before.Length;
                DateTime modified = before.LastWriteTimeUtc;
                string digest = await Task.Run(() => VerificationService.HashFile(path, algorithm));
                var after = new FileInfo(path);
                row.Size = (length / (1024d * 1024d)).ToString("N2", CultureInfo.InvariantCulture) + " MB";
                row.Hash = digest;
                row.Result = after.Exists && after.Length == length && after.LastWriteTimeUtc == modified ? "Complete" : "Changed while hashing";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or CryptographicException)
            {
                row.Result = "Error: " + ex.Message;
            }
            grid.Items.Refresh();
            progress.Value = i + 1;
            status.Text = "Processed " + (i + 1).ToString("N0") + " of " + paths.Length.ToString("N0") + " files";
        }
        save.IsEnabled = rows.Any(r => !string.IsNullOrEmpty(r.Hash));
        status.Text += "  ·  Finished";
    }

    void Save_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save FileLabs hash report",
            Filter = "HTML report (*.html)|*.html",
            FileName = "FileLabs-hash-report.html",
            InitialDirectory = paths.Length > 0 ? Path.GetDirectoryName(paths[0]) : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dialog.ShowDialog(this) != true) return;
        var html = new StringBuilder();
        html.Append("<!doctype html><html><head><meta charset=\"utf-8\"><title>FileLabs hash report</title><style>")
            .Append("body{font:14px Segoe UI,Arial;margin:32px;color:#20242b}table{border-collapse:collapse;width:100%;margin-top:20px}th,td{padding:8px;border-bottom:1px solid #ddd;text-align:left;vertical-align:top;overflow-wrap:anywhere}.ok{color:#087443}.bad{color:#b42318}")
            .Append("</style></head><body><h1>FileLabs hash report</h1><p>Algorithm: ").Append(WebUtility.HtmlEncode(algorithm))
            .Append("<br>Created: ").Append(DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture))
            .Append("<br>Files selected: ").Append(paths.Length).Append("</p><table><tr><th>File</th><th>Size</th><th>Hash</th><th>Result</th></tr>");
        foreach (var r in rows)
            html.Append("<tr><td>").Append(WebUtility.HtmlEncode(r.File)).Append("</td><td>").Append(WebUtility.HtmlEncode(r.Size))
                .Append("</td><td>").Append(WebUtility.HtmlEncode(r.Hash)).Append("</td><td class=\"")
                .Append(r.Result == "Complete" ? "ok" : "bad").Append("\">").Append(WebUtility.HtmlEncode(r.Result)).Append("</td></tr>");
        html.Append("</table></body></html>");
        File.WriteAllText(dialog.FileName, html.ToString(), Encoding.UTF8);
        status.Text = "HTML report saved: " + dialog.FileName;
    }
}
