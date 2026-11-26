using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SymplyDiff;

/// <summary>
/// 設定ダイアログ（DF のオプション設定に倣ったタブ型）。
/// 「比較」タブ＝ファイル比較・フォルダ比較のオプション、「エディタ」タブ＝外部エディタ。
/// OK で渡された AppSettings に書き戻す（保存は呼び出し側）。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;

        IgnoreWhitespaceBox.IsChecked = settings.IgnoreWhitespace;
        IgnoreCaseBox.IsChecked = settings.IgnoreCase;
        IgnoreTabSpaceBox.IsChecked = settings.IgnoreTabSpace;
        CompareNewlinesBox.IsChecked = settings.CompareNewlines;
        DetectMovesBox.IsChecked = settings.DetectMoves;
        CommentMarkersBox.Text = settings.CommentMarkers;
        LineLeftStartBox.Text = settings.LineRangeLeftStart.ToString();
        LineLeftEndBox.Text = settings.LineRangeLeftEnd.ToString();
        LineRightStartBox.Text = settings.LineRangeRightStart.ToString();
        LineRightEndBox.Text = settings.LineRangeRightEnd.ToString();
        ColumnStartBox.Text = settings.ColumnStart.ToString();
        ColumnEndBox.Text = settings.ColumnEnd.ToString();
        FolderContentBox.IsChecked = settings.FolderContentCompare;
        FolderRecursiveBox.IsChecked = settings.FolderRecursive;
        FolderModifiedBox.IsChecked = settings.FolderCompareModified;
        FolderExtensionsBox.Text = settings.FolderExtensions;
        ExternalEditorBox.Text = settings.ExternalEditor;
        FontFamilyBox.Text = settings.DesignFontFamily;
        FontSizeBox.Text = settings.DesignFontSize.ToString();
        TabWidthBox.Text = settings.DesignTabWidth.ToString();
        SetColor(ColorDiffLBox, ColorDiffLPreview, settings.ColorDiffLeft);
        SetColor(ColorDiffRBox, ColorDiffRPreview, settings.ColorDiffRight);
        SetColor(ColorAddedBox, ColorAddedPreview, settings.ColorAdded);
        SetColor(ColorRemovedBox, ColorRemovedPreview, settings.ColorRemoved);
        SetColor(ColorMovedBox, ColorMovedPreview, settings.ColorMoved);
        SetColor(ColorAbsentBox, ColorAbsentPreview, settings.ColorAbsent);
    }

    private static void SetColor(TextBox box, Border preview, string value)
    {
        box.Text = value;
        preview.Background = DesignSettings.ParseBrush(value, Brushes.Transparent);
    }

    private void ColorBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox box || box.Tag is not string previewName) return;
        if (FindName(previewName) is Border preview &&
            DesignSettings.IsValidColor(box.Text))
            preview.Background = DesignSettings.ParseBrush(box.Text, preview.Background);
    }

    private static string ValidColorOr(string text, string fallback) =>
        DesignSettings.IsValidColor(text) ? text.Trim() : fallback;

    private static int ParseInt(string text) =>
        int.TryParse(text.Trim(), out var v) && v > 0 ? v : 0;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        _settings.IgnoreWhitespace = IgnoreWhitespaceBox.IsChecked == true;
        _settings.IgnoreCase = IgnoreCaseBox.IsChecked == true;
        _settings.IgnoreTabSpace = IgnoreTabSpaceBox.IsChecked == true;
        _settings.CompareNewlines = CompareNewlinesBox.IsChecked == true;
        _settings.DetectMoves = DetectMovesBox.IsChecked == true;
        _settings.CommentMarkers = CommentMarkersBox.Text.Trim();
        _settings.LineRangeLeftStart = ParseInt(LineLeftStartBox.Text);
        _settings.LineRangeLeftEnd = ParseInt(LineLeftEndBox.Text);
        _settings.LineRangeRightStart = ParseInt(LineRightStartBox.Text);
        _settings.LineRangeRightEnd = ParseInt(LineRightEndBox.Text);
        _settings.ColumnStart = ParseInt(ColumnStartBox.Text);
        _settings.ColumnEnd = ParseInt(ColumnEndBox.Text);
        _settings.FolderContentCompare = FolderContentBox.IsChecked == true;
        _settings.FolderRecursive = FolderRecursiveBox.IsChecked == true;
        _settings.FolderCompareModified = FolderModifiedBox.IsChecked == true;
        _settings.FolderExtensions = FolderExtensionsBox.Text.Trim();
        _settings.ExternalEditor = ExternalEditorBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(FontFamilyBox.Text))
            _settings.DesignFontFamily = FontFamilyBox.Text.Trim();
        if (double.TryParse(FontSizeBox.Text.Trim(), out var fontSize))
            _settings.DesignFontSize = Math.Min(40, Math.Max(8, fontSize));
        if (int.TryParse(TabWidthBox.Text.Trim(), out var tabWidth))
            _settings.DesignTabWidth = Math.Min(16, Math.Max(1, tabWidth));
        _settings.ColorDiffLeft = ValidColorOr(ColorDiffLBox.Text, _settings.ColorDiffLeft);
        _settings.ColorDiffRight = ValidColorOr(ColorDiffRBox.Text, _settings.ColorDiffRight);
        _settings.ColorAdded = ValidColorOr(ColorAddedBox.Text, _settings.ColorAdded);
        _settings.ColorRemoved = ValidColorOr(ColorRemovedBox.Text, _settings.ColorRemoved);
        _settings.ColorMoved = ValidColorOr(ColorMovedBox.Text, _settings.ColorMoved);
        _settings.ColorAbsent = ValidColorOr(ColorAbsentBox.Text, _settings.ColorAbsent);
        DialogResult = true;
    }

    private void PresetNotepad_Click(object sender, RoutedEventArgs e) =>
        ExternalEditorBox.Text = "notepad.exe %P";

    private void PresetVsCode_Click(object sender, RoutedEventArgs e) =>
        ExternalEditorBox.Text = "code -g \"%P:%L\"";

    private void PresetHidemaru_Click(object sender, RoutedEventArgs e) =>
        ExternalEditorBox.Text = "Hidemaru.exe /j%L \"%P\"";

    private void PresetSakura_Click(object sender, RoutedEventArgs e) =>
        ExternalEditorBox.Text = "sakura.exe \"%P\" -Y=%L";
}
