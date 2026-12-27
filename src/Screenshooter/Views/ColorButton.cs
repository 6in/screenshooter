using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Screenshooter.Services;
using Forms = System.Windows.Forms;

namespace Screenshooter.Views;

/// <summary>現在の色を表示し、押すと色の一覧を開くボタン。</summary>
public sealed class ColorButton : Button
{
    private static readonly string[] Palette =
    [
        "#FFE53935", "#FFFB8C00", "#FFFDD835", "#FF43A047", "#FF00ACC1", "#FF1E6FEB",
        "#FF8E24AA", "#FFD81B60", "#FF000000", "#FF616161", "#FFBDBDBD", "#FFFFFFFF",
    ];

    private readonly Border _swatch = new()
    {
        Width = 22, Height = 16, CornerRadius = new CornerRadius(3),
        BorderBrush = new SolidColorBrush(Color.FromArgb(90, 0, 0, 0)), BorderThickness = new Thickness(1),
    };
    private readonly Popup _popup;
    private string? _color;

    public bool AllowNone { get; set; }
    public event Action<string?>? Picked;

    public ColorButton()
    {
        SetResourceReference(StyleProperty, typeof(Button));
        Content = _swatch;
        Padding = new Thickness(6, 5, 6, 5);
        _popup = new Popup { PlacementTarget = this, StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom };
        Click += (_, _) => { _popup.Child = BuildPalette(); _popup.IsOpen = true; };
    }

    public string? SelectedColor
    {
        get => _color;
        set
        {
            _color = value;
            _swatch.Background = value == null ? NoneBrush() : new SolidColorBrush(DocumentRenderer.ParseColor(value));
        }
    }

    private Border BuildPalette()
    {
        var grid = new UniformGrid { Columns = 6 };
        foreach (var c in Palette) grid.Children.Add(Swatch(new SolidColorBrush(DocumentRenderer.ParseColor(c)), c, c));
        var panel = new StackPanel { Children = { grid } };
        if (AllowNone)
        {
            var none = new Button { Content = "塗りなし", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(2, 6, 2, 0) };
            none.Click += (_, _) => Pick(null);
            panel.Children.Add(none);
        }
        var more = new Button { Content = "その他の色…", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(2, 6, 2, 0) };
        more.Click += (_, _) => PickCustom();
        panel.Children.Add(more);
        return new Border
        {
            Background = Brushes.White, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8), Child = panel,
        };
    }

    private Button Swatch(Brush brush, string color, string tip)
    {
        var b = new Button
        {
            Padding = new Thickness(3), Margin = new Thickness(1), ToolTip = tip,
            Content = new Border
            {
                Width = 22, Height = 22, CornerRadius = new CornerRadius(4), Background = brush,
                BorderBrush = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), BorderThickness = new Thickness(1),
            },
        };
        b.Click += (_, _) => Pick(color);
        return b;
    }

    private void PickCustom()
    {
        _popup.IsOpen = false;
        var c = DocumentRenderer.ParseColor(_color ?? "#FFFFFFFF");
        using var dialog = new Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        if (dialog.ShowDialog() == Forms.DialogResult.OK)
            Pick($"#FF{dialog.Color.R:X2}{dialog.Color.G:X2}{dialog.Color.B:X2}");
    }

    private void Pick(string? color)
    {
        _popup.IsOpen = false;
        SelectedColor = color;
        Picked?.Invoke(color);
    }

    /// <summary>「塗りなし」を表す、白地に赤い斜線。</summary>
    private static Brush NoneBrush()
    {
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.White, null, new RectangleGeometry(new Rect(0, 0, 22, 16))));
        g.Children.Add(new GeometryDrawing(null, new Pen(Brushes.Red, 1.5), new LineGeometry(new Point(0, 16), new Point(22, 0))));
        return new DrawingBrush(g);
    }
}
