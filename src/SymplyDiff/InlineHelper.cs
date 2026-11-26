using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using SymplyDiff.Core;

namespace SymplyDiff;

/// <summary>TextBlock に Inline の列をバインドするための添付プロパティ。</summary>
public static class InlineHelper
{
    public static readonly DependencyProperty InlinesProperty =
        DependencyProperty.RegisterAttached(
            "Inlines", typeof(IEnumerable<Inline>), typeof(InlineHelper),
            new PropertyMetadata(null, OnInlinesChanged));

    public static void SetInlines(DependencyObject d, IEnumerable<Inline> value) =>
        d.SetValue(InlinesProperty, value);

    public static IEnumerable<Inline> GetInlines(DependencyObject d) =>
        (IEnumerable<Inline>)d.GetValue(InlinesProperty);

    private static void OnInlinesChanged(
        DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock tb) return;
        tb.Inlines.Clear();
        if (e.NewValue is IEnumerable<Inline> inlines)
            foreach (var inline in inlines)
                tb.Inlines.Add(inline);
    }
}

/// <summary>
/// 行内 diff（CharDiff の CharOp 列）から表示用 Inline 列を作る。
/// 変更行以外は ops = null で渡し、全文を1つの Run にする。
/// </summary>
public static class InlineBuilder
{
    private static readonly Brush LeftHighlight = Frozen(0xFF, 0xD5, 0x4F);
    private static readonly Brush RightHighlight = Frozen(0x4D, 0xD0, 0xE1);

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static List<Inline> Build(string? text, List<CharOp>? ops, bool leftSide)
    {
        var result = new List<Inline>();
        int column = 0;
        if (ops is null)
        {
            if (!string.IsNullOrEmpty(text))
                result.Add(new Run(ExpandTabs(text, ref column)));
            return result;
        }
        var highlight = leftSide ? LeftHighlight : RightHighlight;
        foreach (var op in ops)
        {
            if (leftSide && op.Kind == DiffKind.Insert) continue;
            if (!leftSide && op.Kind == DiffKind.Delete) continue;
            var run = new Run(ExpandTabs(op.Text, ref column));
            if (op.Kind != DiffKind.Equal) run.Background = highlight;
            result.Add(run);
        }
        return result;
    }

    /// <summary>
    /// タブをデザイン設定のタブ幅でスペースに展開する（表示専用、比較には影響しない）。
    /// 桁位置は文字数で数えるため、等幅フォント前提の近似になる。
    /// </summary>
    private static string ExpandTabs(string text, ref int column)
    {
        if (!text.Contains('\t'))
        {
            column += text.Length;
            return text;
        }
        int width = Math.Max(1, DesignSettings.TabWidth);
        var sb = new StringBuilder(text.Length + 8);
        foreach (var ch in text)
        {
            if (ch == '\t')
            {
                int spaces = width - (column % width);
                sb.Append(' ', spaces);
                column += spaces;
            }
            else
            {
                sb.Append(ch);
                column++;
            }
        }
        return sb.ToString();
    }
}

/// <summary>
/// AlignedRow から、その行の片側分の Inline 列を作るコンバーター。
/// ConverterParameter は "Old"（左）または "New"（右）。
/// </summary>
public sealed class InlineTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter,
        System.Globalization.CultureInfo culture)
    {
        if (value is not AlignedRow row)
            return Array.Empty<Inline>();
        bool leftSide = (parameter as string) != "New";
        var text = leftSide ? row.OldText : row.NewText;
        if (row.Kind != RowKind.Changed)
            return InlineBuilder.Build(text, null, leftSide);
        var ops = CharDiff.Compute(row.OldText ?? "", row.NewText ?? "");
        return InlineBuilder.Build(text, ops, leftSide);
    }

    public object ConvertBack(object value, Type targetType, object parameter,
        System.Globalization.CultureInfo culture) =>
        throw new NotSupportedException();
}
