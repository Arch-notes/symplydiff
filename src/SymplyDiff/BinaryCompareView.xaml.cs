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
using Microsoft.Win32;

namespace SymplyDiff;

/// <summary>相違行かどうか → 背景色（相違=淡赤、一致=透明）。</summary>
public sealed class BinaryRowBrushConverter : IValueConverter
{
    private static readonly Brush Differ = new SolidColorBrush(Color.FromRgb(0xFF, 0xCD, 0xD2));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Differ : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// バイナリ解析モード（DF 相当）。2つのファイルをバイト列として読み、
/// 16バイト／行の16進ダンプで左右に並べて相違行を色付けする。
/// </summary>
public partial class BinaryCompareView : UserControl
{
    private List<BinaryRow> _rows = new List<BinaryRow>();
    private List<int> _diffRows = new List<int>();
    private byte[] _leftBytes = Array.Empty<byte>();
    private byte[] _rightBytes = Array.Empty<byte>();

    public BinaryCompareView()
    {
        InitializeComponent();
        DesignSettings.LoadFrom(AppSettings.Load());
        RowsList.FontFamily = DesignSettings.FontFamily;
        RowsList.FontSize = DesignSettings.FontSize;
    }

    /// <summary>シェル／ファイル比較から左右ファイルを指定して即比較する。</summary>
    public void OpenPair(string leftFile, string rightFile)
    {
        LeftPathBox.Text = leftFile;
        RightPathBox.Text = rightFile;
        CompareBinary();
    }

    private void OpenLeft_Click(object sender, RoutedEventArgs e) => PickFile(LeftPathBox);
    private void OpenRight_Click(object sender, RoutedEventArgs e) => PickFile(RightPathBox);

    private static void PickFile(TextBox box)
    {
        var dlg = new OpenFileDialog();
        if (dlg.ShowDialog() == true) box.Text = dlg.FileName;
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
        CompareBinary();
    }

    private void View_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _compareCts is not null)
        {
            // 長い比較の中止（DF の ESC 相当）
            _compareCts.Cancel();
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            // 最新化: ファイルを読み直して再比較（比較ボタンと同じ）
            CompareBinary();
            e.Handled = true;
        }
    }

    private async void CompareBinary()
    {
        if (_compareCts is not null) return; // 比較中は新しい比較を始めない
        var left = LeftPathBox.Text.Trim();
        var right = RightPathBox.Text.Trim();
        if (!File.Exists(left) || !File.Exists(right))
        {
            StatusText.Text = "左右両方のファイルを指定してください";
            return;
        }
        _compareCts = new CancellationTokenSource();
        var token = _compareCts.Token;
        BinaryCompareGoButton.Content = "中止";
        StatusText.Text = "比較中...（ESC または「中止」で中止できます）";
        try
        {
            var result = await Task.Run(() =>
            {
                var lb = File.ReadAllBytes(left);
                var rb = File.ReadAllBytes(right);
                var rows = BinaryCompare.Compare(lb, rb, token);
                var summary = BinaryCompare.Summarize(lb, rb, rows);
                return (lb, rb, rows, summary);
            });
            _leftBytes = result.lb;
            _rightBytes = result.rb;
            _rows = result.rows;
            _diffRows = _rows.Select((r, i) => (r, i))
                .Where(t => t.r.Differs).Select(t => t.i).ToList();
            RowsList.ItemsSource = _rows;

            var summary = result.summary;
            var sizeInfo = $"左 {_leftBytes.Length:N0} バイト / 右 {_rightBytes.Length:N0} バイト";
            StatusText.Text = summary.DifferentBytes == 0
                ? $"同一の内容です（{sizeInfo}）"
                : $"相違 {summary.DifferentBytes:N0} バイト（{summary.DifferentRows:N0} 行）" +
                  $"、最初の相違は 0x{summary.FirstDifference:X}（{sizeInfo}）";
            if (_diffRows.Count > 0) JumpToDiff(0);
            AppSettings.RecordHistory("Binary", left, right);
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
            BinaryCompareGoButton.Content = "比較";
        }
    }

    private void JumpToDiff(int index)
    {
        if (_diffRows.Count == 0) return;
        int rowIndex = _diffRows[((index % _diffRows.Count) + _diffRows.Count) % _diffRows.Count];
        RowsList.SelectedIndex = rowIndex;
        RowsList.ScrollIntoView(_rows[rowIndex]);
    }

    private void MoveDiff(int delta)
    {
        if (_diffRows.Count == 0) return;
        int current = RowsList.SelectedIndex;
        int pos = _diffRows.FindIndex(i => i > current);
        if (delta < 0)
        {
            pos = _diffRows.FindLastIndex(i => i < current);
            if (pos < 0) pos = _diffRows.Count - 1;
        }
        else if (pos < 0) pos = 0;
        JumpToDiff(pos);
    }

    private void NextDiff_Click(object sender, RoutedEventArgs e) => MoveDiff(+1);
    private void PrevDiff_Click(object sender, RoutedEventArgs e) => MoveDiff(-1);

    private void RowsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RowsList.SelectedItem is BinaryRow row && row.Differs)
        {
            var offsets = BinaryCompare.DifferentOffsets(row);
            StatusText.Text =
                $"選択行 0x{row.Offset:X} の相違オフセット: " +
                string.Join(", ", offsets.Select(o => $"0x{o:X}"));
        }
    }

    private void View_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void View_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] items) return;
        // 処理済みを立てないと Drop がシェルへ伝播し、ファイル比較側でも開いてしまう
        e.Handled = true;
        var files = items.Where(File.Exists).ToArray();
        if (files.Length >= 2)
            OpenPair(files[0], files[1]);
        else if (files.Length == 1)
        {
            if (string.IsNullOrWhiteSpace(LeftPathBox.Text)) LeftPathBox.Text = files[0];
            else RightPathBox.Text = files[0];
        }
        e.Handled = true;
    }
}
