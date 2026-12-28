using System.Windows;
using System.Windows.Controls;
using Screenshooter.Capture;
using Screenshooter.Models;
using CaptureMode = Screenshooter.Capture.CaptureMode;

namespace Screenshooter.Views;

/// <summary>インターバル撮影の、撮り方と間隔を選ぶ。</summary>
public sealed class IntervalDialog : DialogBase
{
    private static readonly int[] SecondChoices = [2, 3, 5, 10];
    private static readonly int[] MinuteChoices = [0, 1, 3, 5, 10];

    private readonly RadioButton _region = new() { Content = "矩形" }, _window = new() { Content = "ウィンドウ", Margin = new Thickness(16, 0, 0, 0) };
    private readonly ComboBox _seconds = new() { Width = 130 }, _minutes = new() { Width = 130 };

    public CaptureMode Mode => _window.IsChecked == true ? CaptureMode.Window : CaptureMode.Region;
    public int Seconds => SecondChoices[Math.Max(0, _seconds.SelectedIndex)];
    /// <summary>撮り続ける分数。0 は指定なし。</summary>
    public int Minutes => MinuteChoices[Math.Max(0, _minutes.SelectedIndex)];

    public IntervalDialog(Window owner, AppSettings settings) : base(owner, "一定間隔で撮影", 460)
    {
        _region.IsChecked = settings.IntervalMode == CaptureMode.Region;
        _window.IsChecked = settings.IntervalMode == CaptureMode.Window;
        Body.Children.Add(Label("撮るもの"));
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { _region, _window } });

        foreach (int s in SecondChoices) _seconds.Items.Add($"{s} 秒ごと");
        foreach (int m in MinuteChoices) _minutes.Items.Add(m == 0 ? "指定なし" : $"{m} 分間");
        _seconds.SelectedIndex = Array.IndexOf(SecondChoices, settings.IntervalSeconds) is >= 0 and var i ? i : Array.IndexOf(SecondChoices, 3);
        _minutes.SelectedIndex = Math.Max(0, Array.IndexOf(MinuteChoices, settings.IntervalMinutes));
        var left = new StackPanel { Children = { Label("間隔"), _seconds } };
        var right = new StackPanel { Margin = new Thickness(20, 0, 0, 0), Children = { Label("撮影する時間"), _minutes } };
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 16, 0, 0), Children = { left, right } });

        Body.Children.Add(Note($"右下の表示をクリックするか、{IntervalRecorder.MaxShots}枚に達すると終わります。追加する画像は、終わってから選べます。"));
        Body.Children.Add(Note("撮影中は、画面に出したものがそのまま写ります。パスワードなどを出す前に、いったん終了してください。"));
        OkButton.Content = "範囲を選ぶ";
    }

    protected override bool Accept() => true;

    internal void Remember(AppSettings settings) => (settings.IntervalMode, settings.IntervalSeconds, settings.IntervalMinutes) = (Mode, Seconds, Minutes);
}
