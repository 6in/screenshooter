using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Screenshooter.Views;

/// <summary>一覧の項目を、ドラッグか Alt+上下キーで並べ替えられるようにする。</summary>
internal sealed class ListReorder<T> where T : class
{
    private readonly ListBox _list;
    private readonly ObservableCollection<T> _items;
    private readonly Func<bool> _enabled;
    private readonly Action _changed;
    private T? _pressed;
    private Point _start;
    private bool _dragging, _moved;

    /// <param name="enabled">今、並べ替えてよいか。</param>
    /// <param name="changed">並べ替えが終わったときに呼ぶ。</param>
    public ListReorder(ListBox list, ObservableCollection<T> items, Func<bool> enabled, Action changed)
    {
        (_list, _items, _enabled, _changed) = (list, items, enabled, changed);
        list.PreviewMouseLeftButtonDown += (_, e) => Press(ItemAt(e.OriginalSource as DependencyObject), e.GetPosition(list));
        list.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed) { Release(); return; }
            // 一覧が通りがかりの項目を選択しないよう、ここで止める
            if (Move(e.GetPosition(list))) { Mouse.Capture(list, CaptureMode.SubTree); e.Handled = true; }
        };
        list.PreviewMouseLeftButtonUp += (_, e) => { if (Release()) { list.ReleaseMouseCapture(); e.Handled = true; } };
        list.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt || e.SystemKey is not (Key.Up or Key.Down)) return;
            e.Handled = true;
            Shift(e.SystemKey == Key.Up ? -1 : 1);
        };
    }

    internal void Press(T? item, Point at)
    {
        (_pressed, _start) = (item, at);
        _dragging = _moved = false;
    }

    /// <summary>ドラッグ中なら true。</summary>
    internal bool Move(Point at)
    {
        if (_pressed == null || !_items.Contains(_pressed)) return false;
        if (!_dragging && Math.Abs(at.Y - _start.Y) < 8) return false;
        if (!_dragging && !_enabled()) { _pressed = null; return false; }
        _dragging = true;
        _list.Cursor = Cursors.SizeNS;

        // 端の近くでは、隠れている項目まで送る
        if (FindScroll(_list) is { } scroll)
        {
            if (at.Y < 14) scroll.LineUp();
            else if (at.Y > _list.ActualHeight - 14) scroll.LineDown();
        }
        int from = _items.IndexOf(_pressed), to = IndexAt(at.Y);
        if (to >= 0 && to != from)
        {
            _items.Move(from, to);
            _moved = true;
            _list.UpdateLayout();
        }
        return true;
    }

    /// <summary>ドラッグを終える。ドラッグしていたら true。</summary>
    internal bool Release()
    {
        bool was = _dragging, moved = _moved;
        _pressed = null;
        _dragging = _moved = false;
        if (was) _list.ClearValue(FrameworkElement.CursorProperty);
        if (moved) _changed();
        return was;
    }

    /// <summary>選択中の項目を1つ動かす。</summary>
    internal void Shift(int step)
    {
        if (_list.SelectedItem is not T item || !_enabled()) return;
        int from = _items.IndexOf(item), to = from + step;
        if (from < 0 || to < 0 || to >= _items.Count) return;
        _items.Move(from, to);
        _list.ScrollIntoView(item);
        _changed();
    }

    /// <summary>その高さにある項目の番号。上下にはみ出したら、見えている端の項目。</summary>
    private int IndexAt(double y)
    {
        int first = -1, last = -1;
        for (int i = 0; i < _items.Count; i++)
        {
            if (_list.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem { IsVisible: true } box) continue;
            double top = box.TranslatePoint(new Point(), _list).Y;
            if (top + box.ActualHeight <= 0 || top >= _list.ActualHeight) continue;
            if (first < 0) first = i;
            last = i;
            if (y < top + box.ActualHeight) return i;
        }
        return y <= 0 ? first : last;
    }

    private static T? ItemAt(DependencyObject? d)
    {
        // チェックや入力欄の操作は、並べ替えとして扱わない
        for (; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase or TextBox or System.Windows.Controls.Primitives.ScrollBar) return null;
            if (d is ListBoxItem box) return box.DataContext as T;
        }
        return null;
    }

    private static ScrollViewer? FindScroll(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if ((child as ScrollViewer ?? FindScroll(child)) is { } found) return found;
        }
        return null;
    }
}
