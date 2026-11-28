using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using SymplyDiff.Core;

namespace SymplyDiff;

/// <summary>フォルダ比較の表示行。</summary>
public sealed record FolderRow(
    string Name,
    bool IsDirectory,
    FolderEntryKind Kind,
    string LeftSizeText,
    string RightSizeText,
    string LeftDateText,
    string RightDateText,
    FolderEntry Entry);

/// <summary>
/// フォルダ比較ウィンドウ（DF のフォルダ比較画面相当）。
/// 1階層を左右整列で表示し、フォルダ行のダブルクリックで中へ潜り、
/// ファイル行のダブルクリックでメイン画面のファイル比較を開く。
/// </summary>
public partial class FolderCompareView : UserControl
{
    private readonly Action<string, string> _openFilePair;
    private List<FolderRow> _rows = new List<FolderRow>();
    private string _sortKey = "Name";
    private bool _sortAsc = true;

    /// <summary>サブフォルダを開く要求（左右パスとフォルダ名）。シェルが MDI 子として開く。</summary>
    public event Action<string, string, string>? OpenFolderRequested;

    public FolderCompareView(Action<string, string> openFilePair)
    {
        InitializeComponent();
        _openFilePair = openFilePair;
        UpdateHeaders();
        DesignSettings.LoadFrom(AppSettings.Load());
        RowsList.FontFamily = DesignSettings.FontFamily;
        RowsList.FontSize = DesignSettings.FontSize;
    }

    // ---- 列ソート（見出しクリックで切替、再クリックで昇順／降順反転） ----
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not TextBlock tb || tb.Tag is not string key) return;
        if (_sortKey == key)
            _sortAsc = !_sortAsc;
        else
        {
            _sortKey = key;
            _sortAsc = true;
        }
        ApplySort();
        UpdateHeaders();
    }

    private void ApplySort()
    {
        IEnumerable<FolderRow> sorted = _sortKey switch
        {
            "LeftSize" => _rows.OrderBy(r => r.Entry.LeftSize is null)
                               .ThenBy(r => r.Entry.LeftSize ?? 0),
            "RightSize" => _rows.OrderBy(r => r.Entry.RightSize is null)
                                .ThenBy(r => r.Entry.RightSize ?? 0),
            "LeftDate" => _rows.OrderBy(r => r.Entry.LeftModified is null)
                               .ThenBy(r => r.Entry.LeftModified ?? DateTime.MinValue),
            "RightDate" => _rows.OrderBy(r => r.Entry.RightModified is null)
                                .ThenBy(r => r.Entry.RightModified ?? DateTime.MinValue),
            _ => _rows.OrderBy(r => !r.IsDirectory)
                      .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase),
        };
        var list = sorted.ToList();
        if (!_sortAsc) list.Reverse();
        RowsList.ItemsSource = list;
    }

    private void UpdateHeaders()
    {
        string Mark(string key) =>
            _sortKey == key ? (_sortAsc ? " ▲" : " ▼") : "";
        HdrNameL.Text = "名前" + Mark("Name");
        HdrNameR.Text = "名前" + Mark("Name");
        HdrSizeL.Text = "サイズ" + Mark("LeftSize");
        HdrSizeR.Text = "サイズ" + Mark("RightSize");
        HdrDateL.Text = "更新日時" + Mark("LeftDate");
        HdrDateR.Text = "更新日時" + Mark("RightDate");
    }

    public void SetFolders(string leftDir, string rightDir)
    {
        LeftDirBox.Text = leftDir;
        RightDirBox.Text = rightDir;
        CompareFolders();
    }

    public void SetLeftFolder(string leftDir) => LeftDirBox.Text = leftDir;

    /// <summary>左右どちらかに空きがあるか（シェルがドロップの振り分けに使う）。</summary>
    public bool HasEmptySlot =>
        string.IsNullOrWhiteSpace(LeftDirBox.Text) ||
        string.IsNullOrWhiteSpace(RightDirBox.Text);

    /// <summary>
    /// ドロップされたフォルダを空きスロットへ入れる。両方埋まれば自動で比較する。
    /// 空きがなければ false（呼び出し側が新しい子を開く）。
    /// </summary>
    public bool TryAcceptFolder(string dir)
    {
        if (string.IsNullOrWhiteSpace(LeftDirBox.Text))
        {
            LeftDirBox.Text = dir;
            return true;
        }
        if (string.IsNullOrWhiteSpace(RightDirBox.Text))
        {
            RightDirBox.Text = dir;
            CompareFolders();
            return true;
        }
        return false;
    }

    // ---- ドラッグ＆ドロップ ----
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] items || items.Length == 0)
            return;
        // 処理済みを立てないと Drop がシェルへ伝播し、新しい子が開いてしまう
        e.Handled = true;
        var dirs = items.Where(Directory.Exists).ToArray();
        var files = items.Where(File.Exists).ToArray();
        if (dirs.Length >= 2)
        {
            SetFolders(dirs[0], dirs[1]);
        }
        else if (dirs.Length == 1)
        {
            if (!TryAcceptFolder(dirs[0]))
                SetFolders(dirs[0], ""); // 両方埋まっていたら左を差し替えてやり直し
        }
        else if (files.Length >= 2)
        {
            _openFilePair(files[0], files[1]);
        }
    }

    private void PickLeft_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder() is { } path) LeftDirBox.Text = path;
    }

    private void PickRight_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder() is { } path) RightDirBox.Text = path;
    }

    private static string? PickFolder()
    {
        // OpenFolderDialog は .NET Framework の WPF には無いダイアログ。
        // 代わりに Framework 標準の FolderBrowserDialog
        // （System.Windows.Forms）を使う。
        using var dlg = new System.Windows.Forms.FolderBrowserDialog();
        return dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK
            ? dlg.SelectedPath
            : null;
    }

    private CancellationTokenSource? _compareCts;

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (_compareCts is not null)
        {
            // 比較中は「中止」ボタンとして働く（DF の Cancel 相当）
            _compareCts.Cancel();
            return;
        }
        CompareFolders();
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _compareCts is not null)
        {
            // 長い比較の中止（DF の ESC 相当）
            _compareCts.Cancel();
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            // 最新化: フォルダを再走査して再比較（比較ボタンと同じ）
            CompareFolders();
            e.Handled = true;
        }
    }

    private async void CompareFolders()
    {
        if (_compareCts is not null) return; // 比較中は新しい比較を始めない
        var left = LeftDirBox.Text.Trim();
        var right = RightDirBox.Text.Trim();
        if (!Directory.Exists(left) || !Directory.Exists(right))
        {
            StatusText.Text = "左右両方のフォルダを指定してください";
            return;
        }
        var s = AppSettings.Load();
        var folderOptions = new FolderCompareOptions
        {
            ContentCompare = s.FolderContentCompare,
            Recursive = s.FolderRecursive,
            CompareModified = s.FolderCompareModified,
            Extensions = s.FolderExtensions,
        };
        _compareCts = new CancellationTokenSource();
        var token = _compareCts.Token;
        FolderCompareGoButton.Content = "中止";
        StatusText.Text = "比較中...（ESC または「中止」で中止できます）";
        try
        {
            var entries = await Task.Run(
                () => FolderCompare.Compare(left, right, folderOptions, token));
            var rows = entries.Select(ToRow).ToList();
            _rows = rows;
            ApplySort();
            int diff = rows.Count(r => r.Kind != FolderEntryKind.Same);
            StatusText.Text = diff == 0
                ? "相違なし（フォルダの内容は同一です）"
                : $"相違フォルダ ({diff})";
            AppSettings.RecordHistory("Folder", left, right);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "比較を中止しました";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"比較に失敗しました: {ex.Message}";
        }
        finally
        {
            _compareCts?.Dispose();
            _compareCts = null;
            FolderCompareGoButton.Content = "比較";
        }
    }

    // ---- 左右フォルダをエクスプローラで開く（DF の編集メニュー「フォルダ編集」相当） ----
    private void OpenLeftExplorer_Click(object sender, RoutedEventArgs e) =>
        OpenInExplorer(LeftDirBox.Text.Trim());

    private void OpenRightExplorer_Click(object sender, RoutedEventArgs e) =>
        OpenInExplorer(RightDirBox.Text.Trim());

    private static void OpenInExplorer(string dir)
    {
        if (Directory.Exists(dir))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dir}\"",
                UseShellExecute = true,
            });
        }
    }

    private static FolderRow ToRow(FolderEntry e) => new(
        e.Name,
        e.IsDirectory,
        e.Kind,
        SizeText(e.LeftSize, e.IsDirectory, e.Kind != FolderEntryKind.RightOnly),
        SizeText(e.RightSize, e.IsDirectory, e.Kind != FolderEntryKind.LeftOnly),
        DateText(e.LeftModified),
        DateText(e.RightModified),
        e);

    // DF の表示に倣う：フォルダは "---"、ファイルは 1024 バイトで割って切り上げた KB
    private static string SizeText(long? size, bool isDirectory, bool exists)
    {
        if (!exists) return "";
        if (isDirectory) return "---";
        if (size is null) return "";
        long kb = Math.Max(1, (long)Math.Ceiling(size.Value / 1024.0));
        return $"{kb} KB";
    }

    private static string DateText(DateTime? time) =>
        time?.ToString("yy/MM/dd HH:mm:ss") ?? "";

    private void RowsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RowsList.SelectedItem is not FolderRow row) return;
        if (row.IsDirectory)
        {
            // DF の MDI と同じく、潜るたびに新しい子ウィンドウを開く（シェル側で生成）。
            // このビューはそのまま残るので、子を閉じれば元の場所に戻れる。
            OpenFolderRequested?.Invoke(
                row.Entry.LeftFullPath, row.Entry.RightFullPath, row.Name);
        }
        else if (row.Kind is FolderEntryKind.Same or FolderEntryKind.Different)
        {
            _openFilePair(row.Entry.LeftFullPath, row.Entry.RightFullPath);
        }
        else
        {
            StatusText.Text = "片側にしかないファイルはファイル比較を開けません";
        }
    }
}

/// <summary>フォルダ比較の行の種類 → 左右それぞれの背景色。</summary>
public sealed class FolderSideBrushConverter : IValueConverter
{
    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush DiffL = Frozen(0xFF, 0xF5, 0x9D);
    private static readonly Brush DiffR = Frozen(0xB2, 0xEB, 0xF2);
    private static readonly Brush Absent = Frozen(0xE0, 0xE0, 0xE0);

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not FolderEntryKind kind) return Brushes.Transparent;
        bool left = (parameter as string) != "R";
        return kind switch
        {
            FolderEntryKind.Different => left ? DiffL : DiffR,
            FolderEntryKind.LeftOnly => left ? DiffL : Absent,
            FolderEntryKind.RightOnly => left ? Absent : DiffR,
            _ => Brushes.Transparent,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
