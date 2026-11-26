using System.Windows.Media;

namespace SymplyDiff;

/// <summary>
/// デザイン設定の実行時ホルダー。AppSettings の値を Brush 等に変換して保持し、
/// コンバーターや行内テキスト生成から参照する。LoadFrom で差し替える。
/// </summary>
public static class DesignSettings
{
    public static Brush ChangedLeft { get; private set; } = Frozen(0xFF, 0xF5, 0x9D);
    public static Brush ChangedRight { get; private set; } = Frozen(0xB2, 0xEB, 0xF2);
    public static Brush Added { get; private set; } = Frozen(0xC8, 0xE6, 0xC9);
    public static Brush Removed { get; private set; } = Frozen(0xFF, 0xCD, 0xD2);
    public static Brush Moved { get; private set; } = Frozen(0xD1, 0xC4, 0xE9);
    public static Brush Absent { get; private set; } = Frozen(0xE0, 0xE0, 0xE0);
    public static int TabWidth { get; private set; } = 4;
    public static FontFamily FontFamily { get; private set; } =
        new("Consolas, 'MS Gothic', monospace");
    public static double FontSize { get; private set; } = 13;

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>"#RRGGBB" 形式を Brush にする。解釈できなければ fallback。</summary>
    public static Brush ParseBrush(string? hex, Brush fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(hex) &&
                ColorConverter.ConvertFromString(hex.Trim()) is Color color)
            {
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                return brush;
            }
        }
        catch
        {
            // 壊れた色指定は既定色で続行する
        }
        return fallback;
    }

    public static bool IsValidColor(string? hex)
    {
        try
        {
            return !string.IsNullOrWhiteSpace(hex) &&
                   ColorConverter.ConvertFromString(hex.Trim()) is Color;
        }
        catch
        {
            return false;
        }
    }

    public static void LoadFrom(AppSettings s)
    {
        ChangedLeft = ParseBrush(s.ColorDiffLeft, ChangedLeft);
        ChangedRight = ParseBrush(s.ColorDiffRight, ChangedRight);
        Added = ParseBrush(s.ColorAdded, Added);
        Removed = ParseBrush(s.ColorRemoved, Removed);
        Moved = ParseBrush(s.ColorMoved, Moved);
        Absent = ParseBrush(s.ColorAbsent, Absent);
        TabWidth = Math.Min(16, Math.Max(1, s.DesignTabWidth));
        if (!string.IsNullOrWhiteSpace(s.DesignFontFamily))
            FontFamily = new FontFamily(s.DesignFontFamily);
        if (s.DesignFontSize is >= 8 and <= 40)
            FontSize = s.DesignFontSize;
    }
}
