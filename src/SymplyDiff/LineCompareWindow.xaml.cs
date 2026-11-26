using System.Windows;
using System.Windows.Controls;
using SymplyDiff.Core;

namespace SymplyDiff;

/// <summary>
/// 変更行をダブルクリックしたときに開く行比較ダイアログ（DF の「行比較」相当）。
/// 左右の行を上下に並べ、行内の差異部分を文字単位でハイライトする。
/// </summary>
public partial class LineCompareWindow : Window
{
    public LineCompareWindow(AlignedRow row)
    {
        InitializeComponent();

        LeftLabel.Text = $"左: {row.OldLineNumber}";
        RightLabel.Text = $"右: {row.NewLineNumber}";

        var ops = CharDiff.Compute(row.OldText ?? "", row.NewText ?? "");
        foreach (var inline in InlineBuilder.Build(row.OldText, ops, leftSide: true))
            LeftTextBlock.Inlines.Add(inline);
        foreach (var inline in InlineBuilder.Build(row.NewText, ops, leftSide: false))
            RightTextBlock.Inlines.Add(inline);

        // 上下の横スクロールを同期させる。長い行でも文字位置が揃ったまま見比べられるように。
        LeftScroller.ScrollChanged += (_, _) => SyncScroll(LeftScroller, RightScroller);
        RightScroller.ScrollChanged += (_, _) => SyncScroll(RightScroller, LeftScroller);
    }

    private bool _syncing;

    private void SyncScroll(ScrollViewer from, ScrollViewer to)
    {
        if (_syncing || from.HorizontalOffset == to.HorizontalOffset)
            return;
        _syncing = true;
        try
        {
            to.ScrollToHorizontalOffset(from.HorizontalOffset);
        }
        finally
        {
            _syncing = false;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => Close();
}
