using System.Windows;

namespace SymplyDiff;

/// <summary>行番号ジャンプの入力ダイアログ（対象側と行番号を聞く）。</summary>
public partial class JumpToLineWindow : Window
{
    public int LineNumber { get; private set; }
    public bool IsLeft => LeftRadio.IsChecked == true;

    public JumpToLineWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            LineBox.Focus();
            LineBox.SelectAll();
        };
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (int.TryParse(LineBox.Text.Trim(), out int n) && n > 0)
        {
            LineNumber = n;
            DialogResult = true;
        }
        else
        {
            MessageBox.Show("行番号は1以上の整数で入力してください", "行番号へジャンプ",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
