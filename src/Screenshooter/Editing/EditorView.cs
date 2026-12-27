using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Screenshooter.Models;
using Screenshooter.Services;

namespace Screenshooter.Editing;

/// <summary>スクロール・拡大縮小・文字入力を含む編集領域。</summary>
public sealed class EditorView : ContentControl
{
    private readonly ScrollViewer _scroll;
    private readonly Canvas _overlay = new() { ClipToBounds = false };
    private TextBox? _textBox;
    private ShapeItem? _editing;
    private Point _textAt;

    public EditorCanvas Canvas { get; } = new();
    public event Action? ZoomChanged;
    /// <summary>画像の外側がクリックされ、選択を解除した。</summary>
    public event Action? OutsideClicked;

    public EditorView()
    {
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, UseLayoutRounding = true };
        host.Children.Add(Canvas);
        host.Children.Add(_overlay);
        _scroll = new ScrollViewer
        {
            Content = host,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Focusable = false,
        };
        var area = new Border { Background = new SolidColorBrush(Color.FromRgb(0xE4, 0xE7, 0xEC)), Child = _scroll };
        area.MouseLeftButtonDown += (_, e) => { e.Handled = true; ClickOutside(); };
        Content = area;
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        _scroll.SizeChanged += (_, _) => UpdateZoom();
        _scroll.PreviewMouseWheel += OnWheel;
        Canvas.TextEditRequested += BeginText;
        Canvas.OutsideClicked += ClickOutside;
    }

    public EditorSession? Session
    {
        get => Canvas.Session;
        set
        {
            if (Canvas.Session == value) return;
            CommitText();
            if (Canvas.Session != null) Canvas.Session.Changed -= UpdateZoom;
            Canvas.Session = value;
            if (value != null) value.Changed += UpdateZoom;
            UpdateZoom();
        }
    }

    /// <summary>今見えている範囲の中心（元画像の座標）。</summary>
    public Point VisibleCenter()
    {
        var c = Session!.Doc.CropRect;
        var center = Canvas.ToImage(_scroll.TranslatePoint(new Point(_scroll.ViewportWidth / 2, _scroll.ViewportHeight / 2), Canvas));
        return new Point(Math.Clamp(center.X, c.X, c.X + c.Width), Math.Clamp(center.Y, c.Y, c.Y + c.Height));
    }

    private void ClickOutside()
    {
        if (Session == null) return;
        CommitText();
        Canvas.Focus();
        Session.Selected = null;
        OutsideClicked?.Invoke();
    }

    // ---- 拡大縮小 ----

    public void SetZoom(double? zoom)
    {
        if (Session == null) return;
        Session.Zoom = zoom is { } z ? Math.Clamp(z, 0.05, 8) : null;
        UpdateZoom();
    }

    private void UpdateZoom()
    {
        if (Session == null) return;
        double zoom = Session.Zoom ?? FitZoom();
        if (Math.Abs(zoom - Canvas.Zoom) > 1e-6)
        {
            CommitText();
            Canvas.Zoom = zoom;
        }
        ZoomChanged?.Invoke();
    }

    private double FitZoom()
    {
        var d = Session!.Doc;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double w = (_scroll.ActualWidth - EditorCanvas.Pad * 2 - 2) * dpi, h = (_scroll.ActualHeight - EditorCanvas.Pad * 2 - 2) * dpi;
        if (w <= 0 || h <= 0) return 1;
        return Math.Clamp(Math.Min(w / d.FinalWidth, h / d.FinalHeight), 0.02, 1);
    }

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (Session == null) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            // カーソル下の位置が動かないようにスクロールを合わせる
            var image = Canvas.ToImage(e.GetPosition(Canvas));
            var at = e.GetPosition(_scroll);
            SetZoom(Canvas.Zoom * (e.Delta > 0 ? 1.2 : 1 / 1.2));
            _scroll.UpdateLayout();
            var now = Canvas.TranslatePoint(Canvas.ToView(image), _scroll);
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset + now.X - at.X);
            _scroll.ScrollToVerticalOffset(_scroll.VerticalOffset + now.Y - at.Y);
        }
        else if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            e.Handled = true;
            _scroll.ScrollToHorizontalOffset(_scroll.HorizontalOffset - e.Delta);
        }
    }

    // ---- 文字入力 ----

    private void BeginText(ShapeItem? existing, Point at)
    {
        CommitText();
        if (Session == null) return;
        var style = existing ?? Canvas.ShapeStyle;
        _editing = existing;
        _textAt = existing != null ? new Point(existing.X1, existing.Y1) : at;
        Session.Selected = existing;
        Canvas.HiddenShapeId = existing?.Id;
        Canvas.InvalidateVisual();

        double k = Canvas.ViewScaleY;
        var color = DocumentRenderer.ParseColor(style.Stroke);
        bool light = ImageProcessor.Luminance(color.R, color.G, color.B) > 170;
        var box = new TextBox
        {
            Template = PlainTemplate(),
            Text = existing?.Text ?? "",
            AcceptsReturn = true,
            FontFamily = new FontFamily(style.FontFamily),
            FontSize = Math.Max(1, style.FontSize * k),
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(color),
            CaretBrush = new SolidColorBrush(color),
            Background = light ? new SolidColorBrush(Color.FromArgb(200, 40, 44, 52)) : new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(31, 111, 235)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2),
            MinWidth = 40,
            MinHeight = 0,
        };
        var v = Canvas.ToView(_textAt);
        System.Windows.Controls.Canvas.SetLeft(box, v.X - 5); // 枠・余白・TextBox 内部の余白の分だけ戻す
        System.Windows.Controls.Canvas.SetTop(box, v.Y - 3);
        box.LostKeyboardFocus += (_, _) => { if (_textBox == box) CommitText(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; CloseTextBox(); Canvas.Focus(); }
            else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; CommitText(); Canvas.Focus(); }
        };
        _textBox = box;
        _overlay.Children.Add(box);
        // クリック処理の途中なので、キャンバスがフォーカスを得た後に移す
        Dispatcher.BeginInvoke(() => { if (_textBox == box) { box.Focus(); box.CaretIndex = box.Text.Length; } });
    }

    /// <summary>入力中の文字があれば確定する。</summary>
    public void CommitText()
    {
        if (_textBox is not { } box || Session is not { } session) return;
        var text = box.Text.Replace("\r\n", "\n").TrimEnd();
        var editing = _editing;
        CloseTextBox();

        if (editing != null)
        {
            // 入力中に元に戻す操作などで差し替わっていたら、現在の図形を使う
            var target = session.Doc.Shapes.Find(s => s.Id == editing.Id);
            if (target == null) return;
            if (text.Length == 0)
            {
                session.Selected = target;
                session.DeleteSelected();
            }
            else session.Edit(() => target.Text = text);
        }
        else if (text.Length > 0)
        {
            var s = Canvas.NewShape(ShapeKind.Text);
            s.X1 = s.X2 = _textAt.X;
            s.Y1 = s.Y2 = _textAt.Y;
            s.Text = text;
            session.AddShape(s);
        }
    }

    private void CloseTextBox()
    {
        var box = _textBox;
        _textBox = null;
        _editing = null;
        Canvas.HiddenShapeId = null;
        if (box != null) _overlay.Children.Remove(box);
        Canvas.InvalidateVisual();
    }

    private static ControlTemplate PlainTemplate() => (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="TextBox">
          <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}"
                  BorderThickness="{TemplateBinding BorderThickness}">
            <ScrollViewer x:Name="PART_ContentHost" Margin="{TemplateBinding Padding}"
                          HorizontalScrollBarVisibility="Hidden" VerticalScrollBarVisibility="Hidden" Focusable="False"/>
          </Border>
        </ControlTemplate>
        """);
}
