using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using static TaspaMix.Loc;

namespace TaspaMix;

/// Волна трека с позицией, отметками начала/конца; клик — перемотка
public sealed class WaveView : FrameworkElement
{
    public string Path;
    public double Position, Duration, StartAt, EndAt;
    public Action<double> Seek;

    public WaveView()
    {
        Cursor = Cursors.Hand;
        MouseLeftButtonDown += (_, e) =>
        {
            if (Duration <= 0) return;
            Seek?.Invoke(Math.Clamp(e.GetPosition(this).X / Math.Max(1, ActualWidth), 0, 1) * Duration);
        };
        Waveform.Ready += p => { if (p == Path) InvalidateVisual(); };
    }

    public void Update(string path, double pos, double dur, double start, double end)
    {
        Path = path; Position = pos; Duration = dur; StartAt = start; EndAt = end;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Theme.Field, null, new Rect(0, 0, w, h), 6, 6);
        var info = Waveform.Get(Path);
        double frac = Duration > 0 ? Math.Clamp(Position / Duration, 0, 1) : 0;
        if (info != null && info.Peaks.Length > 0)
        {
            int n = info.Peaks.Length;
            double bw = w / n;
            var played = Theme.Accent; var rest = Theme.B(0x3D6070);
            for (int i = 0; i < n; i++)
            {
                double x = i * bw, a = Math.Max(1, info.Peaks[i] * (h - 6));
                dc.DrawRectangle(x / w <= frac ? played : rest, null, new Rect(x, (h - a) / 2, Math.Max(1, bw - 0.3), a));
            }
        }
        if (Duration > 0)
        {
            var dim = Theme.B(0x000000, 150);
            if (StartAt > 0.05) dc.DrawRectangle(dim, null, new Rect(0, 0, w * StartAt / Duration, h));
            if (EndAt > 0 && EndAt < Duration) dc.DrawRectangle(dim, null, new Rect(w * EndAt / Duration, 0, w - w * EndAt / Duration, h));
            dc.DrawRectangle(Brushes.White, null, new Rect(frac * w - 1, 0, 2, h));
        }
    }
}

/// Индикатор уровня
public sealed class LevelMeter : FrameworkElement
{
    public double Level;
    public bool Clip;
    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRoundedRectangle(Theme.Field, null, new Rect(0, 0, w, h), 3, 3);
        double v = Math.Clamp(Level, 0, 1);
        var b = v > 0.95 ? Theme.Live : v > 0.75 ? Theme.Gold : Theme.Green;
        dc.DrawRoundedRectangle(b, null, new Rect(0, 0, w * v, h), 3, 3);
    }
}

/// Монитор эфира: живая копия окна вывода; клики по слайду проходят в показ
public static class ProgramMonitor
{
    public static FrameworkElement Create(VideoController v, bool clickable)
    {
        var rect = new System.Windows.Shapes.Rectangle { Width = VideoController.W, Height = VideoController.H, Fill = new VisualBrush(v.ProgramRoot) { Stretch = Stretch.Fill } };
        if (clickable)
        {
            rect.MouseLeftButtonDown += (_, e) => v.ClickProgram(e.GetPosition(rect));
            rect.MouseMove += (_, e) =>
            {
                var n = v.ToSlide(e.GetPosition(rect));
                rect.Cursor = n is Point p && v.SlideHitTest?.Invoke(p) == true ? Cursors.Hand : Cursors.Arrow;
            };
        }
        return new Border { Background = Brushes.Black, Child = new Viewbox { Stretch = Stretch.Uniform, Child = rect } };
    }
}

/// Строка таблицы треков
public sealed class TrackRow
{
    public int No { get; set; }
    public string Title { get; set; }
    public string Folder { get; set; }
    public string Dur { get; set; }
    public string Path { get; set; }
    public string Mark { get; set; }
}

public static class Lists
{
    public static ListView TrackList(out GridView grid)
    {
        grid = new GridView();
        var lv = new ListView
        {
            Background = Theme.Field, Foreground = Theme.Text, BorderBrush = Theme.Border, SelectionMode = SelectionMode.Extended,
            AllowDrop = true, View = grid, FontSize = 13
        };
        VirtualizingPanel.SetIsVirtualizing(lv, true);
        VirtualizingPanel.SetVirtualizationMode(lv, VirtualizationMode.Recycling);
        var header = new Style(typeof(GridViewColumnHeader));
        header.Setters.Add(new Setter(Control.BackgroundProperty, Theme.Panel));
        header.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Muted));
        header.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.Border));
        header.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 3, 6, 3)));
        grid.ColumnHeaderContainerStyle = header;
        var item = new Style(typeof(ListViewItem));
        item.Setters.Add(new Setter(Control.ForegroundProperty, Theme.Text));
        item.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(2, 3, 2, 3)));
        item.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
        lv.ItemContainerStyle = item;
        return lv;
    }

    public static GridViewColumn Col(string header, string prop, double width) =>
        new() { Header = header, Width = width, DisplayMemberBinding = new System.Windows.Data.Binding(prop) };
}
