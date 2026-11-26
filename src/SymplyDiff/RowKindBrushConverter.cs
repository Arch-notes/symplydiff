using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using SymplyDiff.Core;

namespace SymplyDiff;

/// <summary>行の種類 → 背景色（デザイン設定の色を使う）。</summary>
public sealed class RowKindBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is RowKind kind
            ? kind switch
            {
                RowKind.Changed => DesignSettings.ChangedLeft,
                RowKind.Added => DesignSettings.Added,
                RowKind.Removed => DesignSettings.Removed,
                RowKind.MovedFrom or RowKind.MovedTo => DesignSettings.Moved,
                _ => Brushes.White,
            }
            : Brushes.White;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>
/// 行の種類 → 左右それぞれの背景色（DF 風：変更行は左が黄、右が水色）。
/// ConverterParameter は "L"（左）または "R"（右）。
/// </summary>
public sealed class SideBrushConverter : IValueConverter
{
    private static readonly Brush Transparent = Brushes.Transparent;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not RowKind kind) return Transparent;
        bool left = (parameter as string) != "R";
        return kind switch
        {
            RowKind.Changed => left ? DesignSettings.ChangedLeft : DesignSettings.ChangedRight,
            RowKind.Added => left ? DesignSettings.Absent : DesignSettings.Added,
            RowKind.Removed => left ? DesignSettings.Removed : DesignSettings.Absent,
            RowKind.MovedFrom => left ? DesignSettings.Moved : DesignSettings.Absent,
            RowKind.MovedTo => left ? DesignSettings.Absent : DesignSettings.Moved,
            _ => Transparent,
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
