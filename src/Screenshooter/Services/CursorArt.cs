using System.Windows;
using System.Windows.Media;
using Screenshooter.Models;

namespace Screenshooter.Services;

/// <summary>白地に黒い縁のカーソルの絵。キャプチャへの描き込みと、図形のカーソルの両方で使う。</summary>
public static class CursorArt
{
    private static readonly Pen Edge = Line(2.2);
    private static readonly Pen Finger = Line(0.9);
    private static readonly Dictionary<CursorShape, Geometry> Shapes = Enum.GetValues<CursorShape>().ToDictionary(s => s, Create);

    /// <param name="tip">カーソルが指す位置。</param>
    /// <param name="size">大きさ。Windows の標準は 32。</param>
    public static void Draw(DrawingContext dc, CursorShape shape, Point tip, double size)
    {
        dc.PushTransform(new MatrixTransform(size / 32, 0, 0, size / 32, tip.X, tip.Y));
        // 縁をまとめて描いてから中を塗ると、重なった部品が1つの形に見える
        var g = Shapes[shape];
        dc.DrawGeometry(null, Edge, g);
        dc.DrawGeometry(Brushes.White, null, g);
        if (shape == CursorShape.Hand)
            foreach (var x in new[] { 2.1, 5.5, 8.8 }) dc.DrawLine(Finger, new Point(x, 9.5), new Point(x, 13.5));
        dc.Pop();
    }

    public static Rect Bounds(CursorShape shape, Point tip, double size)
    {
        var r = Shapes[shape].GetRenderBounds(Edge);
        r.Scale(size / 32, size / 32);
        r.Offset(tip.X, tip.Y);
        return r;
    }

    /// <summary>指す位置を原点とし、標準の大きさ（32）で表した形。</summary>
    private static Geometry Create(CursorShape shape)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        switch (shape)
        {
            case CursorShape.Hand:
                g.Children.Add(Bar(-1.4, 1, 3.5, 16));
                g.Children.Add(Bar(2.1, 7, 3.4, 10));
                g.Children.Add(Bar(5.5, 7.8, 3.3, 10));
                g.Children.Add(Bar(8.8, 9.2, 3, 9));
                g.Children.Add(new RectangleGeometry(new Rect(-1.4, 11, 13.2, 11.5), 3.5, 3.5));
                var thumb = Bar(-1.6, -9, 3.4, 10);
                thumb.Transform = new TransformGroup { Children = { new RotateTransform(-40), new TranslateTransform(1.2, 18) } };
                g.Children.Add(thumb);
                break;
            case CursorShape.Text:
                g.Children.Add(Geometry.Parse("M-3.5,-9 H3.5 V-7.8 H0.7 V7.8 H3.5 V9 H-3.5 V7.8 H-0.7 V-7.8 H-3.5 Z"));
                break;
            case CursorShape.ResizeHorizontal: g.Children.Add(DoubleArrow(0)); break;
            case CursorShape.ResizeVertical: g.Children.Add(DoubleArrow(90)); break;
            case CursorShape.ResizeDiagonalDown: g.Children.Add(DoubleArrow(45)); break;
            case CursorShape.ResizeDiagonalUp: g.Children.Add(DoubleArrow(-45)); break;
            case CursorShape.Move:
                g.Children.Add(DoubleArrow(0));
                g.Children.Add(DoubleArrow(90));
                break;
            default:
                g.Children.Add(Geometry.Parse("M1,1.8 L1,18 L4.8,14.5 L7.4,20.4 L10.1,19.2 L7.6,13.4 L12.7,13.4 Z"));
                break;
        }
        g.Freeze();
        return g;
    }

    private static RectangleGeometry Bar(double x, double y, double w, double h) => new(new Rect(x, y, w, h), w / 2, w / 2);

    private static Geometry DoubleArrow(double angle)
    {
        var g = Geometry.Parse("M-10.5,0 L-6,-4.5 V-1.1 H6 V-4.5 L10.5,0 L6,4.5 V1.1 H-6 V4.5 Z").Clone();
        g.Transform = new RotateTransform(angle);
        return g;
    }

    private static Pen Line(double width)
    {
        var p = new Pen(Brushes.Black, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        p.Freeze();
        return p;
    }
}
