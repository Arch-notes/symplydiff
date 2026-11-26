using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SymplyDiff;

/// <summary>
/// MDI 子ウィンドウの枠（DF の MDI 子と同じく、親ウィンドウの内側で動く）。
/// タイトルバーでドラッグ移動、右上の ✕ で閉じる。中身は任意の UserControl。
/// </summary>
public sealed class MdiWindow : UserControl
{
    private readonly TextBlock _titleText;
    private Point _dragStart;
    private double _startLeft;
    private double _startTop;
    private bool _dragging;

    public event Action? CloseRequested;
    public event Action? Activated;

    /// <summary>この枠の中身（コンストラクタで渡された UserControl）。</summary>
    public UIElement InnerContent { get; }

    public string Title
    {
        get => _titleText.Text;
        set => _titleText.Text = value;
    }

    public MdiWindow(string title, UIElement content)
    {
        InnerContent = content;
        _titleText = new TextBlock
        {
            Text = title,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 4, 0),
            FontWeight = FontWeights.SemiBold,
        };
        var closeButton = new Button
        {
            Content = "✕",
            Width = 28,
            Margin = new Thickness(0, 2, 4, 2),
        };
        closeButton.SetValue(AutomationProperties.AutomationIdProperty, "MdiCloseButton");
        closeButton.Click += (_, _) => CloseRequested?.Invoke();

        var titleBar = new Grid
        {
            Background = new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)),
        };
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        titleBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        Grid.SetColumn(_titleText, 0);
        Grid.SetColumn(closeButton, 1);
        titleBar.Children.Add(_titleText);
        titleBar.Children.Add(closeButton);
        titleBar.MouseLeftButtonDown += TitleBar_MouseLeftButtonDown;
        titleBar.MouseMove += TitleBar_MouseMove;
        titleBar.MouseLeftButtonUp += TitleBar_MouseLeftButtonUp;

        var dock = new DockPanel();
        DockPanel.SetDock(titleBar, Dock.Top);
        dock.Children.Add(titleBar);
        var presenter = new ContentPresenter { Content = content };
        dock.Children.Add(presenter);

        Content = new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
            BorderThickness = new Thickness(1),
            Background = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0)),
            Child = dock,
        };

        MouseDown += (_, _) => Activated?.Invoke();
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Activated?.Invoke();
        if (Parent is not Canvas) return;
        _dragging = true;
        _dragStart = e.GetPosition(Parent as UIElement);
        _startLeft = Canvas.GetLeft(this);
        _startTop = Canvas.GetTop(this);
        if (double.IsNaN(_startLeft)) _startLeft = 0;
        if (double.IsNaN(_startTop)) _startTop = 0;
        (sender as UIElement)?.CaptureMouse();
        e.Handled = true;
    }

    private void TitleBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging || Parent is not Canvas canvas) return;
        var pos = e.GetPosition(canvas);
        double left = _startLeft + (pos.X - _dragStart.X);
        double top = _startTop + (pos.Y - _dragStart.Y);
        Canvas.SetLeft(this, Math.Max(0, Math.Min(left, Math.Max(0, canvas.ActualWidth - 80))));
        Canvas.SetTop(this, Math.Max(0, Math.Min(top, Math.Max(0, canvas.ActualHeight - 40))));
    }

    private void TitleBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _dragging = false;
        (sender as UIElement)?.ReleaseMouseCapture();
    }
}
