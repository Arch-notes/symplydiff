using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SymplyDiff;

/// <summary>
/// MDI シェル（DF のメインウィンドウ相当）。ファイル比較・フォルダ比較は
/// すべてこのウィンドウの内側に MDI 子ウィンドウとして開く。
/// ウィンドウ位置の保存と、ドロップの振り分けもシェルの担当。
/// </summary>
public partial class MainWindow : Window
{
    private FileCompareView? _fileView;
    private MdiWindow? _fileFrame;
    private int _cascadeStep;
    private int _zTop;

    public MainWindow()
    {
        InitializeComponent();

        var settings = AppSettings.Load();
        if (settings.WindowLeft is { } l && settings.WindowTop is { } t &&
            settings.WindowWidth is { } w && settings.WindowHeight is { } h &&
            w >= 400 && h >= 300 &&
            l > SystemParameters.VirtualScreenLeft - 100 &&
            t > SystemParameters.VirtualScreenTop - 100 &&
            l < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 &&
            t < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l; Top = t; Width = w; Height = h;
        }

        Closing += (_, _) =>
        {
            _fileView?.SaveState();
            var fresh = AppSettings.Load();
            var bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;
            fresh.WindowLeft = bounds.Left;
            fresh.WindowTop = bounds.Top;
            fresh.WindowWidth = bounds.Width;
            fresh.WindowHeight = bounds.Height;
            fresh.Save();
        };

        Loaded += (_, _) => EnsureFileView();
    }

    // ---- MDI 子の管理 ----
    private MdiWindow AddChild(string title, UIElement content, double width, double height,
        double? left = null, double? top = null)
    {
        var frame = new MdiWindow(title, content)
        {
            Width = width,
            Height = height,
        };
        double l = left ?? 24 * (_cascadeStep % 8);
        double t = top ?? 24 * (_cascadeStep % 8);
        _cascadeStep++;
        Canvas.SetLeft(frame, l);
        Canvas.SetTop(frame, t);
        Panel.SetZIndex(frame, ++_zTop);
        frame.Activated += () => Panel.SetZIndex(frame, ++_zTop);
        frame.CloseRequested += () =>
        {
            Workspace.Children.Remove(frame);
            if (ReferenceEquals(frame, _fileFrame))
            {
                _fileFrame = null;
                _fileView = null;
            }
        };
        Workspace.Children.Add(frame);
        return frame;
    }

    private FileCompareView EnsureFileView()
    {
        if (_fileView is not null)
        {
            if (_fileFrame is not null) Panel.SetZIndex(_fileFrame, ++_zTop);
            return _fileView;
        }
        _fileView = new FileCompareView();
        _fileView.FolderCompareRequested += (l, r) => AddFolderChild(l, r);
        _fileView.BinaryCompareRequested += (l, r) => AddBinaryChild(l, r);
        _fileFrame = AddChild("ファイル比較", _fileView,
            Math.Max(300, Workspace.ActualWidth), Math.Max(200, Workspace.ActualHeight), 0, 0);
        return _fileView;
    }

    private void AddFolderChild(string? leftDir, string? rightDir, string? name = null)
    {
        var view = new FolderCompareView(OpenFilePairFromFolder);
        view.OpenFolderRequested += (l, r, n) => AddFolderChild(l, r, n);
        if (leftDir is not null && rightDir is not null)
            view.SetFolders(leftDir, rightDir);
        else if (leftDir is not null)
            view.SetLeftFolder(leftDir);
        double w = Math.Min(1040, Math.Max(320, Workspace.ActualWidth - 32));
        double h = Math.Min(620, Math.Max(240, Workspace.ActualHeight - 32));
        AddChild(name is null ? "フォルダ比較" : $"フォルダ比較 - {name}", view, w, h);
    }

    private void OpenFilePairFromFolder(string leftFile, string rightFile)
    {
        var view = EnsureFileView();
        view.OpenFilePair(leftFile, rightFile);
    }

    private void AddBinaryChild(string? leftFile, string? rightFile)
    {
        var view = new BinaryCompareView();
        if (!string.IsNullOrEmpty(leftFile) && !string.IsNullOrEmpty(rightFile))
            view.OpenPair(leftFile, rightFile);
        double w = Math.Min(1180, Math.Max(320, Workspace.ActualWidth - 32));
        double h = Math.Min(620, Math.Max(240, Workspace.ActualHeight - 32));
        AddChild("バイナリ比較", view, w, h);
    }

    // ---- 比較履歴（DF のファイルメニュー「今まで比較した履歴」相当、最大16件） ----
    private void History_Click(object sender, RoutedEventArgs e)
    {
        var history = AppSettings.Load().History ?? new System.Collections.Generic.List<CompareHistoryEntry>();
        var menu = new ContextMenu();
        if (history.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = "（履歴なし）", IsEnabled = false });
        }
        else
        {
            foreach (var h in history)
            {
                var item = new MenuItem
                {
                    Header = $"{KindLabel(h.Kind)}: {ShortName(h.Left)} ⇔ {ShortName(h.Right)}",
                    ToolTip = $"{h.Left}\n{h.Right}",
                    Tag = h,
                };
                item.Click += HistoryItem_Click;
                menu.Items.Add(item);
            }
            menu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "履歴をクリア" };
            clear.Click += (_, _) =>
            {
                var s = AppSettings.Load();
                s.History = new System.Collections.Generic.List<CompareHistoryEntry>();
                s.Save();
            };
            menu.Items.Add(clear);
        }
        menu.PlacementTarget = (UIElement)sender;
        menu.IsOpen = true;
    }

    private static string KindLabel(string kind) => kind switch
    {
        "Folder" => "フォルダ",
        "Binary" => "バイナリ",
        _ => "ファイル",
    };

    private static string ShortName(string path)
    {
        var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private void HistoryItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: CompareHistoryEntry h }) return;
        switch (h.Kind)
        {
            case "Folder": AddFolderChild(h.Left, h.Right); break;
            case "Binary": AddBinaryChild(h.Left, h.Right); break;
            default: EnsureFileView().OpenFilePair(h.Left, h.Right); break;
        }
    }

    private void ShellBinaryCompare_Click(object sender, RoutedEventArgs e) =>
        AddBinaryChild(null, null);

    private void ShellFolderCompare_Click(object sender, RoutedEventArgs e) =>
        AddFolderChild(null, null);

    private void Workspace_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // ファイル比較の子はワークスペースいっぱいに追随させる
        if (_fileFrame is not null)
        {
            _fileFrame.Width = Math.Max(300, Workspace.ActualWidth);
            _fileFrame.Height = Math.Max(200, Workspace.ActualHeight);
        }
    }

    // ---- ドラッグ＆ドロップ（シェル背景へのドロップの振り分け） ----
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
        var dirs = items.Where(Directory.Exists).ToArray();
        var files = items.Where(File.Exists).ToArray();
        if (dirs.Length >= 2)
            AddFolderChild(dirs[0], dirs[1]);
        else if (dirs.Length == 1)
        {
            // 既存のフォルダ比較の子に空きがあれば、そこへ入れる（新しい子は開かない）
            if (!TryFillExistingFolderChild(dirs[0]))
                AddFolderChild(dirs[0], null);
        }
        else if (files.Length >= 1)
            EnsureFileView().AcceptFiles(files);
    }

    /// <summary>最前面のフォルダ比較の子から順に、空きスロットへフォルダを入れる。</summary>
    private bool TryFillExistingFolderChild(string dir)
    {
        foreach (var frame in Workspace.Children.OfType<MdiWindow>()
                     .OrderByDescending(f => Panel.GetZIndex(f)))
        {
            if (frame.InnerContent is FolderCompareView view && view.HasEmptySlot)
            {
                Panel.SetZIndex(frame, ++_zTop);
                return view.TryAcceptFolder(dir);
            }
        }
        return false;
    }
}
