using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Rectangle = System.Windows.Shapes.Rectangle;
using SymplyDiff.Core;
using Microsoft.Win32;

namespace SymplyDiff;

public partial class FileCompareView : UserControl
{
    private List<AlignedRow> _rows = new();
    private List<int> _diffRows = new();
    private DecodedText? _leftDecoded;
    private DecodedText? _rightDecoded;
    private CancellationTokenSource? _compareCts;
    private readonly AppSettings _settings = AppSettings.Load();

    /// <summary>フォルダ比較を開く要求。シェルが MDI 子ウィンドウとして開く。</summary>
    public event Action<string?, string?>? FolderCompareRequested;

    /// <summary>バイナリ比較を開く要求（左右パス）。シェルが MDI 子として開く。</summary>
    public event Action<string, string>? BinaryCompareRequested;

    public FileCompareView()
    {
        InitializeComponent();
        DesignSettings.LoadFrom(_settings);
        ApplyDesign();

        // 前回の状態を復元
        IgnoreWhitespaceCheck.IsChecked = _settings.IgnoreWhitespace;
        IgnoreCaseCheck.IsChecked = _settings.IgnoreCase;
        LeftPathBox.Text = _settings.LastLeftPath;
        RightPathBox.Text = _settings.LastRightPath;

        // 起動引数: SymplyDiff.exe <左ファイル> <右ファイル>
        var args = Environment.GetCommandLineArgs();
        if (args.Length >= 2) LeftPathBox.Text = args[1];
        if (args.Length >= 3)
        {
            RightPathBox.Text = args[2];
            Compare();
        }

        RowsList.Loaded += (_, _) => HookScrollViewer();
    }

    /// <summary>デザイン設定（フォント・凡例の色）を画面へ反映する。</summary>
    private void ApplyDesign()
    {
        RowsList.FontFamily = DesignSettings.FontFamily;
        RowsList.FontSize = DesignSettings.FontSize;
        LegendDiffL.Background = DesignSettings.ChangedLeft;
        LegendDiffR.Background = DesignSettings.ChangedRight;
        LegendAdded.Background = DesignSettings.Added;
        LegendRemoved.Background = DesignSettings.Removed;
        LegendMoved.Background = DesignSettings.Moved;
        LegendAbsent.Background = DesignSettings.Absent;
    }

    // ---- 左端の全体マップ（差分位置の帯） ----
    private ScrollViewer? _scrollViewer;
    private Rectangle? _viewportRect;

    private void HookScrollViewer()
    {
        if (_scrollViewer is not null) return;
        _scrollViewer = FindVisualChild<ScrollViewer>(RowsList);
        if (_scrollViewer is not null)
            _scrollViewer.ScrollChanged += (_, _) => UpdateViewport();
    }

    private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindVisualChild<T>(child) is { } nested) return nested;
        }
        return null;
    }

    private static int MapPriority(RowKind kind) => kind switch
    {
        RowKind.Changed => 4,
        RowKind.MovedFrom or RowKind.MovedTo => 3,
        RowKind.Added or RowKind.Removed => 2,
        _ => 0,
    };

    private static Color MapColor(RowKind kind) => kind switch
    {
        RowKind.Changed => Color.FromRgb(0xFF, 0xB3, 0x00),
        RowKind.MovedFrom or RowKind.MovedTo => Color.FromRgb(0x95, 0x75, 0xCD),
        RowKind.Added => Color.FromRgb(0x66, 0xBB, 0x6A),
        RowKind.Removed => Color.FromRgb(0xE5, 0x73, 0x73),
        _ => Colors.Transparent,
    };

    private void BuildOverview()
    {
        OverviewMap.Children.Clear();
        _viewportRect = null;
        double h = OverviewMap.ActualHeight;
        if (_rows.Count == 0 || h <= 0) return;
        int total = _rows.Count;
        for (int y = 0; y < (int)h; y++)
        {
            int from = (int)(y * (double)total / h);
            int to = Math.Min(total, Math.Max(from + 1, (int)((y + 1) * (double)total / h)));
            int best = 0;
            Color color = Colors.Transparent;
            for (int i = from; i < to; i++)
            {
                int p = MapPriority(_rows[i].Kind);
                if (p > best) { best = p; color = MapColor(_rows[i].Kind); }
            }
            if (best == 0) continue;
            var rect = new Rectangle
            {
                Width = 12,
                Height = 1,
                Fill = new SolidColorBrush(color),
            };
            Canvas.SetLeft(rect, 2);
            Canvas.SetTop(rect, y);
            OverviewMap.Children.Add(rect);
        }
        _viewportRect = new Rectangle
        {
            Width = 16,
            Fill = new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)),
            Stroke = new SolidColorBrush(Color.FromArgb(110, 0, 0, 0)),
        };
        OverviewMap.Children.Add(_viewportRect);
        UpdateViewport();
    }

    private void UpdateViewport()
    {
        if (_scrollViewer is null || _viewportRect is null) return;
        double h = OverviewMap.ActualHeight;
        double extent = _scrollViewer.ExtentHeight;
        if (h <= 0 || extent <= 0) return;
        double top = _scrollViewer.VerticalOffset / extent * h;
        double height = Math.Max(10, _scrollViewer.ViewportHeight / extent * h);
        Canvas.SetTop(_viewportRect, top);
        _viewportRect.Height = Math.Min(height, Math.Max(0, h - top));
    }

    private void OverviewMap_SizeChanged(object sender, SizeChangedEventArgs e) =>
        BuildOverview();

    private void OverviewMap_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_rows.Count == 0 || OverviewMap.ActualHeight <= 0) return;
        var pos = e.GetPosition(OverviewMap);
        int index = Math.Min(_rows.Count - 1, Math.Max(0,
            (int)(pos.Y / OverviewMap.ActualHeight * _rows.Count)));
        RowsList.SelectedIndex = index;
        RowsList.ScrollIntoView(_rows[index]);
    }

    /// <summary>終了時にシェルから呼ばれる。パスと比較オプションを保存する（ウィンドウ位置はシェルの担当）。</summary>
    public void SaveState()
    {
        // 鮮度の新しい設定へ自分の分だけ書き戻す（履歴などを巻き戻さないため）
        var fresh = AppSettings.Load();
        fresh.LastLeftPath = LeftPathBox.Text.Trim();
        fresh.LastRightPath = RightPathBox.Text.Trim();
        fresh.IgnoreWhitespace = IgnoreWhitespaceCheck.IsChecked == true;
        fresh.IgnoreCase = IgnoreCaseCheck.IsChecked == true;
        fresh.Save();
    }

    /// <summary>ドロップ等でファイルが渡されたときの入口（2つで即比較、1つは空いている側へ）。</summary>
    public void AcceptFiles(string[] files)
    {
        if (files.Length >= 2)
        {
            LeftPathBox.Text = files[0];
            RightPathBox.Text = files[1];
            Compare();
        }
        else if (files.Length == 1)
        {
            if (string.IsNullOrWhiteSpace(LeftPathBox.Text))
                LeftPathBox.Text = files[0];
            else
            {
                RightPathBox.Text = files[0];
                Compare();
            }
        }
    }

    private void OpenLeft_Click(object sender, RoutedEventArgs e)
    {
        if (PickFile() is { } path)
        {
            LeftPathBox.Text = path;
            if (!string.IsNullOrWhiteSpace(RightPathBox.Text)) Compare();
        }
    }

    private void OpenRight_Click(object sender, RoutedEventArgs e)
    {
        if (PickFile() is { } path)
        {
            RightPathBox.Text = path;
            if (!string.IsNullOrWhiteSpace(LeftPathBox.Text)) Compare();
        }
    }

    private static string? PickFile()
    {
        var dlg = new OpenFileDialog { Filter = "すべてのファイル|*.*" };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    private void Compare_Click(object sender, RoutedEventArgs e)
    {
        if (_compareCts is not null)
        {
            // 比較中は「中止」ボタンとして働く（DF の Cancel 相当）
            _compareCts.Cancel();
            return;
        }
        Compare();
    }

    private async void Compare()
    {
        if (_compareCts is not null) return; // 比較中は新しい比較を始めない
        var left = LeftPathBox.Text.Trim();
        var right = RightPathBox.Text.Trim();
        if (!File.Exists(left) || !File.Exists(right))
        {
            StatusText.Text = "左右両方のファイルを指定してください";
            return;
        }

        // UI スレッドで入力を確定させてから、重い処理をバックグラウンドへ渡す
        var options = new DiffOptions
        {
            IgnoreWhitespace = IgnoreWhitespaceCheck.IsChecked == true,
            IgnoreCase = IgnoreCaseCheck.IsChecked == true,
            IgnoreTabSpace = _settings.IgnoreTabSpace,
            CommentMarkers = ParseMarkers(_settings.CommentMarkers),
            ColumnStart = _settings.ColumnStart,
            ColumnEnd = _settings.ColumnEnd,
            DetectMoves = _settings.DetectMoves,
        };
        var leftKind = ForcedKind(LeftEncodingBox);
        var rightKind = ForcedKind(RightEncodingBox);
        int ls = _settings.LineRangeLeftStart, le = _settings.LineRangeLeftEnd;
        int rs = _settings.LineRangeRightStart, re = _settings.LineRangeRightEnd;

        _compareCts = new CancellationTokenSource();
        var token = _compareCts.Token;
        CompareButton.Content = "中止";
        StatusText.Text = "比較中...（ESC または「中止」で中止できます）";
        try
        {
            var result = await Task.Run(() =>
            {
                var ld = TextFileCodec.Decode(File.ReadAllBytes(left), leftKind);
                var rd = TextFileCodec.Decode(File.ReadAllBytes(right), rightKind);
                var leftLines = SliceLines(ld.Lines, ls, le, out int leftOffset);
                var rightLines = SliceLines(rd.Lines, rs, re, out int rightOffset);
                var ops = LineDiff.Compute(leftLines, rightLines, options, token);
                var moves = MoveDetector.Detect(leftLines, rightLines, ops, options, token);
                token.ThrowIfCancellationRequested();
                var rows = Alignment.Align(ops, moves)
                    .Select(r => r with
                    {
                        OldLineNumber = r.OldLineNumber is { } o ? o + leftOffset : null,
                        NewLineNumber = r.NewLineNumber is { } n ? n + rightOffset : null,
                        MovedCounterpart = r.MovedCounterpart is { } mc
                            ? mc + (r.OldLineNumber is not null ? rightOffset : leftOffset)
                            : null,
                    })
                    .ToList();
                return (ld, rd, rows);
            });
            _leftDecoded = result.ld;
            _rightDecoded = result.rd;
            _rows = result.rows;
            _diffRows = _rows
                .Select((row, i) => (row, i))
                .Where(t => t.row.Kind != RowKind.Equal)
                .Select(t => t.i)
                .ToList();
            RowsList.ItemsSource = _rows;
            BuildOverview();

            var encInfo =
                $"（左: {TextFileCodec.DisplayName(_leftDecoded.Encoding)} / {NewLineName(_leftDecoded.NewLine)}" +
                $"、右: {TextFileCodec.DisplayName(_rightDecoded.Encoding)} / {NewLineName(_rightDecoded.NewLine)}）";
            var newlineNote = _settings.CompareNewlines &&
                              _leftDecoded.NewLine != _rightDecoded.NewLine
                ? "／改行コードが異なります"
                : "";
            if (_diffRows.Count == 0)
            {
                StatusText.Text = $"差分なし（同一の内容です） {encInfo}{newlineNote}";
            }
            else
            {
                int changed = _rows.Count(r => r.Kind == RowKind.Changed);
                int added = _rows.Count(r => r.Kind == RowKind.Added);
                int removed = _rows.Count(r => r.Kind == RowKind.Removed);
                int moved = _rows.Count(r => r.Kind == RowKind.MovedFrom);
                var movedNote = moved > 0 ? $" / 移動 {moved}" : "";
                StatusText.Text =
                    $"差分 {_diffRows.Count} 行: 変更 {changed} / 追加 {added} / 削除 {removed}{movedNote} {encInfo}{newlineNote}";
                JumpToDiff(0);
            }
            AppSettings.RecordHistory("File", left, right);
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "比較を中止しました";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"読み込みに失敗しました: {ex.Message}";
        }
        finally
        {
            _compareCts?.Dispose();
            _compareCts = null;
            CompareButton.Content = "比較";
        }
    }

    private static TextEncodingKind? ForcedKind(System.Windows.Controls.ComboBox box) =>
        box.SelectedIndex switch
        {
            1 => TextEncodingKind.Utf8,
            2 => TextEncodingKind.Utf16Le,
            3 => TextEncodingKind.Utf16Be,
            4 => TextEncodingKind.ShiftJis,
            5 => TextEncodingKind.EucJp,
            _ => null, // 自動判定
        };

    private static string NewLineName(string newLine) => newLine switch
    {
        "\r\n" => "CRLF",
        "\n" => "LF",
        _ => "CR",
    };

    private void Encoding_SelectionChanged(object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
    {
        // 両ファイルが揃っていれば、文字コードを変えて即再比較する
        if (IsLoaded &&
            File.Exists(LeftPathBox.Text.Trim()) &&
            File.Exists(RightPathBox.Text.Trim()))
        {
            Compare();
        }
    }

    private void RowsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) =>
        ShowLineCompare();

    private void LineCompareMenu_Click(object sender, RoutedEventArgs e) =>
        ShowLineCompare();

    private void ShowLineCompare()
    {
        // 変更行を選んでいるときだけ、行比較ダイアログ（文字単位ハイライト）を開く
        if (RowsList.SelectedItem is AlignedRow row && row.Kind == RowKind.Changed)
            new LineCompareWindow(row) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    // ---- 外部エディタ（DF のオプション「パス」タブ相当。%P=パス、%L=行番号） ----
    private void OpenLeftEditor_Click(object sender, RoutedEventArgs e) =>
        OpenInEditor(leftSide: true);

    private void OpenRightEditor_Click(object sender, RoutedEventArgs e) =>
        OpenInEditor(leftSide: false);

    private void OpenInEditor(bool leftSide)
    {
        var path = (leftSide ? LeftPathBox.Text : RightPathBox.Text).Trim();
        if (!File.Exists(path))
        {
            StatusText.Text = "エディタで開くファイルが指定されていません";
            return;
        }
        int line = 1;
        if (RowsList.SelectedItem is AlignedRow row)
            line = (leftSide ? row.OldLineNumber : row.NewLineNumber) ?? 1;

        var template = string.IsNullOrWhiteSpace(_settings.ExternalEditor)
            ? "notepad.exe %P"
            : _settings.ExternalEditor;
        var command = template
            .Replace("%P", path).Replace("%p", path)
            .Replace("%L", line.ToString()).Replace("%l", line.ToString());

        string exe, arguments;
        if (command.StartsWith("\""))
        {
            int end = command.IndexOf('"', 1);
            // 閉じ引用符が無い場合、v1.0.3 の command[1..end] は末尾1文字を
            // 除いた範囲（[1..^1] 相当）だった。Substring(1, end - 1) だと
            // end == -1 で例外になるため、その場合だけ同じ意味に読み替える。
            exe = end >= 0
                ? command.Substring(1, end - 1)
                : command.Substring(1, Math.Max(0, command.Length - 2));
            arguments = command.Substring(end + 1).Trim();
        }
        else
        {
            int space = command.IndexOf(' ');
            exe = space < 0 ? command : command.Substring(0, space);
            arguments = space < 0 ? "" : command.Substring(space + 1);
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"エディタを起動できませんでした: {ex.Message}";
        }
    }

    // ---- 比較結果の保存（DF の「印刷・保存」タブのファイル出力相当） ----
    private void SaveReport_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0 || _leftDecoded is null || _rightDecoded is null)
        {
            StatusText.Text = "先に比較を実行してください";
            return;
        }
        var dlg = new SaveFileDialog
        {
            Filter = "テキストファイル|*.txt|すべてのファイル|*.*",
            FileName = "SymplyDiff-report.txt",
        };
        if (dlg.ShowDialog() != true) return;

        bool diffOnly = DiffOnlyCheck.IsChecked == true;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("SymplyDiff 比較結果");
        sb.AppendLine($"左: {LeftPathBox.Text.Trim()}");
        sb.AppendLine($"    {TextFileCodec.DisplayName(_leftDecoded.Encoding)} / {NewLineName(_leftDecoded.NewLine)}");
        sb.AppendLine($"右: {RightPathBox.Text.Trim()}");
        sb.AppendLine($"    {TextFileCodec.DisplayName(_rightDecoded.Encoding)} / {NewLineName(_rightDecoded.NewLine)}");
        sb.AppendLine("凡例: [=] 同じ  [!] 変更  [+] 追加  [-] 削除");
        sb.AppendLine(new string('-', 60));
        foreach (var row in _rows)
        {
            if (diffOnly && row.Kind == RowKind.Equal) continue;
            var mark = row.Kind switch
            {
                RowKind.Changed => "[!]",
                RowKind.Added => "[+]",
                RowKind.Removed => "[-]",
                RowKind.MovedFrom => "[>]",
                RowKind.MovedTo => "[<]",
                _ => "[=]",
            };
            var oldNo = row.OldLineNumber?.ToString("D5") ?? "     ";
            var newNo = row.NewLineNumber?.ToString("D5") ?? "     ";
            sb.AppendLine($"{mark} {oldNo} {row.OldText} | {newNo} {row.NewText}");
        }
        try
        {
            File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
            StatusText.Text = $"比較結果を保存しました: {dlg.FileName}";
        }
        catch (Exception ex)
        {
            StatusText.Text = $"保存に失敗しました: {ex.Message}";
        }
    }

    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(_settings) { Owner = Window.GetWindow(this) };
        if (window.ShowDialog() == true)
        {
            // 履歴は鮮度の新しい方を残す（このビューの保持分は古い可能性がある）
            _settings.History = AppSettings.Load().History ?? new System.Collections.Generic.List<CompareHistoryEntry>();
            _settings.Save();
            DesignSettings.LoadFrom(_settings);
            ApplyDesign();
            IgnoreWhitespaceCheck.IsChecked = _settings.IgnoreWhitespace;
            IgnoreCaseCheck.IsChecked = _settings.IgnoreCase;
            StatusText.Text = "設定を保存しました";
            if (File.Exists(LeftPathBox.Text.Trim()) && File.Exists(RightPathBox.Text.Trim()))
                Compare();
        }
    }

    /// <summary>行比較範囲で切り出す（行番号表示用に開始オフセットも返す）。</summary>
    private static string[] SliceLines(string[] lines, int start, int end, out int offset)
    {
        int from = start > 0 ? Math.Min(start - 1, lines.Length) : 0;
        int to = end > 0 ? Math.Min(end, lines.Length) : lines.Length;
        if (to < from) to = from;
        offset = from;
        var slice = new string[to - from];
        Array.Copy(lines, from, slice, 0, slice.Length);
        return slice;
    }

    /// <summary>コメントマーカー文字列（DF 式：複数は \n リテラル区切り）を配列にする。</summary>
    private static string[] ParseMarkers(string text) =>
        text.Split(new[] { "\\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(m => m.Trim())
            .Where(m => m.Length > 0)
            .ToArray();

    // ---- VS Code 連携 ----
    private void OpenLeftVsCode_Click(object sender, RoutedEventArgs e) =>
        OpenInVsCode(leftSide: true);

    private void OpenRightVsCode_Click(object sender, RoutedEventArgs e) =>
        OpenInVsCode(leftSide: false);

    private void OpenInVsCode(bool leftSide)
    {
        var path = (leftSide ? LeftPathBox.Text : RightPathBox.Text).Trim();
        if (!File.Exists(path))
        {
            StatusText.Text = "VS Code で開くファイルが指定されていません";
            return;
        }
        int line = 1;
        if (RowsList.SelectedItem is AlignedRow row)
            line = (leftSide ? row.OldLineNumber : row.NewLineNumber) ?? 1;
        LaunchVsCode($"-g \"{path}:{line}\"");
    }

    private void OpenVsCodeDiff_Click(object sender, RoutedEventArgs e)
    {
        var left = LeftPathBox.Text.Trim();
        var right = RightPathBox.Text.Trim();
        if (!File.Exists(left) || !File.Exists(right))
        {
            StatusText.Text = "差分表示する左右両方のファイルを指定してください";
            return;
        }
        LaunchVsCode($"--diff \"{left}\" \"{right}\"");
    }

    private void LaunchVsCode(string arguments)
    {
        var code = FindVsCode();
        if (code is null)
        {
            StatusText.Text = "VS Code が見つかりません（code コマンド／標準のインストール先を確認してください）";
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = code,
                Arguments = arguments,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            StatusText.Text = $"VS Code を起動できませんでした: {ex.Message}";
        }
    }

    private static string? FindVsCode()
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "")
                     .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in new[] { "code.cmd", "code.exe" })
            {
                var candidate = Path.Combine(dir.Trim(), name);
                if (File.Exists(candidate)) return candidate;
            }
        }
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        foreach (var candidate in new[]
                 {
                     Path.Combine(local, "Programs", "Microsoft VS Code", "bin", "code.cmd"),
                     Path.Combine(programFiles, "Microsoft VS Code", "bin", "code.cmd"),
                 })
        {
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private void FolderCompare_Click(object sender, RoutedEventArgs e)
    {
        var left = LeftPathBox.Text.Trim();
        var right = RightPathBox.Text.Trim();
        if (Directory.Exists(left) && Directory.Exists(right))
            OpenFolderCompare(left, right);
        else
            OpenFolderCompare(null, null);
    }

    private void BinaryCompare_Click(object sender, RoutedEventArgs e) =>
        BinaryCompareRequested?.Invoke(
            LeftPathBox.Text.Trim(), RightPathBox.Text.Trim());

    public void OpenFilePair(string leftFile, string rightFile)
    {
        LeftPathBox.Text = leftFile;
        RightPathBox.Text = rightFile;
        Compare();
    }

    // ---- 差分ジャンプ ----
    private void NextDiff_Click(object sender, RoutedEventArgs e) => MoveDiff(+1);
    private void PrevDiff_Click(object sender, RoutedEventArgs e) => MoveDiff(-1);

    private void MoveDiff(int direction)
    {
        if (_diffRows.Count == 0) return;
        int current = RowsList.SelectedIndex;
        int target;
        if (direction > 0)
            target = _diffRows.Where(i => i > current).DefaultIfEmpty(_diffRows[0]).First();
        else
            target = _diffRows.Where(i => i < current).DefaultIfEmpty(_diffRows[_diffRows.Count - 1]).Last();
        JumpToDiff(_diffRows.IndexOf(target));
    }

    private void JumpToDiff(int diffIndex)
    {
        if (diffIndex < 0 || diffIndex >= _diffRows.Count) return;
        var rowIndex = _diffRows[diffIndex];
        RowsList.SelectedItem = _rows[rowIndex];
        RowsList.ScrollIntoView(_rows[rowIndex]);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _compareCts is not null)
        {
            // 長い比較の中止（DF の ESC 相当）
            _compareCts.Cancel();
            e.Handled = true;
        }
        else if (e.Key == Key.F6)
        {
            MoveDiff(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : +1);
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            // 最新化: ファイルを読み直して再比較（比較ボタンと同じ）
            Compare();
            e.Handled = true;
        }
        else if (e.Key == Key.G && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            ShowLineJump();
            e.Handled = true;
        }
    }

    // ---- 行番号へジャンプ（DF の表示メニュー「ファイルの行番号」相当） ----
    private void LineJump_Click(object sender, RoutedEventArgs e) => ShowLineJump();

    private void ShowLineJump()
    {
        if (_rows.Count == 0)
        {
            StatusText.Text = "先に比較してください";
            return;
        }
        var dlg = new JumpToLineWindow { Owner = Window.GetWindow(this) };
        if (dlg.ShowDialog() != true) return;
        int n = dlg.LineNumber;
        bool isLeft = dlg.IsLeft;
        int idx = _rows.FindIndex(r => (isLeft ? r.OldLineNumber : r.NewLineNumber) == n);
        if (idx < 0)
        {
            StatusText.Text = $"{(isLeft ? "左" : "右")}ファイルの {n} 行目は見つかりませんでした";
            return;
        }
        RowsList.SelectedIndex = idx;
        RowsList.ScrollIntoView(_rows[idx]);
        StatusText.Text = $"{(isLeft ? "左" : "右")}ファイルの {n} 行目へジャンプしました";
    }

    // ---- 左右フォルダをエクスプローラで開く（DF の編集メニュー「フォルダ編集」相当） ----
    private void OpenLeftFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(LeftPathBox.Text.Trim());

    private void OpenRightFolder_Click(object sender, RoutedEventArgs e) =>
        OpenFolderInExplorer(RightPathBox.Text.Trim());

    private static void OpenFolderInExplorer(string filePath)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (dir is not null && Directory.Exists(dir))
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{dir}\"",
                UseShellExecute = true,
            });
        }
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
        // 処理済みを立てないと Drop がシェルへ伝播し、フォルダ比較の子が二重に開いてしまう
        e.Handled = true;
        var dirs = items.Where(Directory.Exists).ToArray();
        var files = items.Where(File.Exists).ToArray();
        if (dirs.Length > 0 && files.Length > 0)
        {
            StatusText.Text = "ファイルとフォルダが混ざっています。どちらか一方ずつドロップしてください";
            return;
        }
        if (dirs.Length >= 2)
        {
            OpenFolderCompare(dirs[0], dirs[1]);
        }
        else if (dirs.Length == 1)
        {
            OpenFolderCompare(dirs[0], null);
        }
        else if (files.Length >= 1)
        {
            AcceptFiles(files);
        }
    }

    private void OpenFolderCompare(string? leftDir, string? rightDir) =>
        FolderCompareRequested?.Invoke(leftDir, rightDir);
}
