using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace TaspaMix;

/// Тёмная тема как в Mac-версии и помощники для сборки интерфейса кодом
public static class Theme
{
    public static Color C(uint hex, byte a = 255) => Color.FromArgb(a, (byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);
    public static SolidColorBrush B(uint hex, byte a = 255) { var b = new SolidColorBrush(C(hex, a)); b.Freeze(); return b; }

    public static readonly SolidColorBrush Bg = B(0x0D1B24), Panel = B(0x132530), Raised = B(0x1A3240), Border = B(0x26414F),
        Text = B(0xE8F1F5), Muted = B(0x8FA7B3), Accent = B(0x2BB3D9), AccentDim = B(0x0E5A72), Live = B(0xE0453A),
        Gold = B(0xE8B54A), Green = B(0x43C46B), Field = B(0x0A161D), Selected = B(0x1D4D61), Black = B(0x000000);

    public static readonly SolidColorBrush[] PadColors =
    {
        B(0x1A3240), B(0x0E6F86), B(0x8C2B2B), B(0x5B3A8C), B(0x2E7D46), B(0x8A2F6E), B(0x4A5560)
    };
    public static readonly string[] PadColorNames = { "Обычный", "Бирюзовый", "Красный", "Фиолетовый", "Зелёный", "Пурпурный", "Серый" };

    public static void Apply(Application app)
    {
        var r = app.Resources;
        r[SystemColors.WindowBrushKey] = Panel;
        r[SystemColors.ControlBrushKey] = Raised;
        r[SystemColors.ControlTextBrushKey] = Text;
        r[SystemColors.WindowTextBrushKey] = Text;
        r[SystemColors.HighlightBrushKey] = Selected;
        r[SystemColors.HighlightTextBrushKey] = Text;
        r[SystemColors.InactiveSelectionHighlightBrushKey] = Selected;
        r[SystemColors.InactiveSelectionHighlightTextBrushKey] = Text;
        r[SystemColors.MenuBrushKey] = Panel;
        r[SystemColors.MenuTextBrushKey] = Text;

        var tb = new Style(typeof(TextBlock));
        tb.Setters.Add(new Setter(TextBlock.ForegroundProperty, Text));
        tb.Setters.Add(new Setter(TextBlock.FontFamilyProperty, new FontFamily("Segoe UI")));
        r[typeof(TextBlock)] = tb;

        var box = new Style(typeof(TextBox));
        box.Setters.Add(new Setter(Control.BackgroundProperty, Field));
        box.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        box.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
        box.Setters.Add(new Setter(TextBox.CaretBrushProperty, Text));
        box.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(5, 3, 5, 3)));
        r[typeof(TextBox)] = box;

        var cm = new Style(typeof(ContextMenu));
        cm.Setters.Add(new Setter(Control.BackgroundProperty, Panel));
        cm.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        cm.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
        r[typeof(ContextMenu)] = cm;
        var mi = new Style(typeof(MenuItem));
        mi.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        mi.Setters.Add(new Setter(Control.BackgroundProperty, Panel));
        r[typeof(MenuItem)] = mi;

        var cb = new Style(typeof(CheckBox));
        cb.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        r[typeof(CheckBox)] = cb;
        var tt = new Style(typeof(ToolTip));
        tt.Setters.Add(new Setter(Control.BackgroundProperty, Raised));
        tt.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        r[typeof(ToolTip)] = tt;
        var lb = new Style(typeof(ListBox));
        lb.Setters.Add(new Setter(Control.BackgroundProperty, Field));
        lb.Setters.Add(new Setter(Control.ForegroundProperty, Text));
        lb.Setters.Add(new Setter(Control.BorderBrushProperty, Border));
        r[typeof(ListBox)] = lb;
        var co = new Style(typeof(ComboBox));
        co.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
        r[typeof(ComboBox)] = co;
        var sc = new Style(typeof(ScrollViewer));
        r[typeof(ScrollViewer)] = sc;
    }

    // MARK: Помощники

    public static TextBlock T(string text, double size = 12, Brush color = null, FontWeight? weight = null, TextWrapping wrap = TextWrapping.NoWrap) =>
        new() { Text = text, FontSize = size, Foreground = color ?? Text, FontWeight = weight ?? FontWeights.Normal, TextWrapping = wrap, VerticalAlignment = VerticalAlignment.Center, TextTrimming = wrap == TextWrapping.NoWrap ? TextTrimming.CharacterEllipsis : TextTrimming.None };

    public static TextBlock Caps(string text, Brush color = null) => T(text, 11, color ?? Muted, FontWeights.Bold);

    /// Плоская кнопка с закруглением
    public static Button Btn(object content, Action click, Brush bg = null, Brush fg = null, double size = 12, string tip = null, Thickness? pad = null, bool bold = false)
    {
        var b = new Button
        {
            Content = content is string s ? T(s, size, fg ?? Text, bold ? FontWeights.Bold : FontWeights.SemiBold) : content,
            Background = bg ?? Raised,
            Foreground = fg ?? Text,
            BorderBrush = Border,
            Padding = pad ?? new Thickness(10, 5, 10, 5),
            Cursor = Cursors.Hand,
            Focusable = false,
            ToolTip = tip,
            Template = ButtonTemplate(),
        };
        if (click != null) b.Click += (_, _) => click();
        return b;
    }

    static ControlTemplate btnTemplate;
    public static ControlTemplate ButtonTemplate()
    {
        if (btnTemplate != null) return btnTemplate;
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(System.Windows.Controls.Border)) { Name = "bd" };
        bd.SetValue(System.Windows.Controls.Border.CornerRadiusProperty, new CornerRadius(6));
        bd.SetBinding(System.Windows.Controls.Border.BackgroundProperty, new System.Windows.Data.Binding("Background") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetBinding(System.Windows.Controls.Border.BorderBrushProperty, new System.Windows.Data.Binding("BorderBrush") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        bd.SetValue(System.Windows.Controls.Border.BorderThicknessProperty, new Thickness(1));
        bd.SetBinding(System.Windows.Controls.Border.PaddingProperty, new System.Windows.Data.Binding("Padding") { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var cp = new FrameworkElementFactory(typeof(ContentPresenter));
        cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(cp);
        t.VisualTree = bd;
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(UIElement.OpacityProperty, 0.85));
        t.Triggers.Add(hover);
        var press = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        press.Setters.Add(new Setter(UIElement.OpacityProperty, 0.65));
        t.Triggers.Add(press);
        var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.4));
        t.Triggers.Add(dis);
        btnTemplate = t;
        return t;
    }

    public static System.Windows.Controls.Border Card(UIElement child, Thickness? pad = null, Brush bg = null) =>
        new() { Child = child, Background = bg ?? Panel, BorderBrush = Border, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = pad ?? new Thickness(10) };

    public static StackPanel Row(double gap, params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] == null) continue;
            if (i > 0 && items[i] is FrameworkElement fe) fe.Margin = new Thickness(gap, fe.Margin.Top, fe.Margin.Right, fe.Margin.Bottom);
            p.Children.Add(items[i]);
        }
        return p;
    }

    public static StackPanel Col(double gap, params UIElement[] items)
    {
        var p = new StackPanel();
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] == null) continue;
            if (i > 0 && items[i] is FrameworkElement fe) fe.Margin = new Thickness(fe.Margin.Left, gap, fe.Margin.Right, fe.Margin.Bottom);
            p.Children.Add(items[i]);
        }
        return p;
    }

    public static Grid Cols(params (UIElement el, GridLength w)[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = items[i].w });
            if (items[i].el == null) continue;
            Grid.SetColumn(items[i].el, i);
            g.Children.Add(items[i].el);
        }
        return g;
    }

    public static Grid Rows(params (UIElement el, GridLength h)[] items)
    {
        var g = new Grid();
        for (int i = 0; i < items.Length; i++)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = items[i].h });
            if (items[i].el == null) continue;
            Grid.SetRow(items[i].el, i);
            g.Children.Add(items[i].el);
        }
        return g;
    }

    public static GridLength Star(double v = 1) => new(v, GridUnitType.Star);
    public static GridLength Px(double v) => new(v);
    public static readonly GridLength Auto = GridLength.Auto;

    public static Slider Slider(double min, double max, double value, Action<double> changed, double width = 120)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = width, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        s.ValueChanged += (_, e) => changed(e.NewValue);
        return s;
    }

    public static CheckBox Check(string text, bool value, Action<bool> changed)
    {
        var c = new CheckBox { Content = T(text, 12, wrap: TextWrapping.Wrap), IsChecked = value, Foreground = Text, Focusable = false, VerticalContentAlignment = VerticalAlignment.Center };
        c.Checked += (_, _) => changed(true);
        c.Unchecked += (_, _) => changed(false);
        return c;
    }

    public static MenuItem Item(string header, Action click, bool enabled = true, bool isChecked = false)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled, IsChecked = isChecked };
        if (click != null) m.Click += (_, _) => click();
        return m;
    }

    public static Window Dialog(string title, UIElement content, double width = 420)
    {
        var w = new Window
        {
            Title = title, Content = content, Width = width, SizeToContent = SizeToContent.Height, Background = Panel,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = Application.Current?.MainWindow
        };
        return w;
    }

    /// Спросить строку (переименование и т. п.)
    public static string Ask(string title, string initial)
    {
        var box = new TextBox { Text = initial ?? "", FontSize = 14, MinWidth = 300 };
        string result = null;
        Window w = null;
        var ok = Btn(Loc.L("Сохранить"), () => { result = box.Text; w.Close(); }, Accent, Brushes.White);
        var cancel = Btn(Loc.L("Отмена"), () => w.Close());
        var row = Row(8, cancel, ok); row.HorizontalAlignment = HorizontalAlignment.Right;
        w = Dialog(title, new StackPanel { Margin = new Thickness(16), Children = { T(title, 13, weight: FontWeights.Bold), new System.Windows.Controls.Border { Height = 10 }, box, new System.Windows.Controls.Border { Height = 14 }, row } });
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { result = box.Text; w.Close(); } };
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.ShowDialog();
        return result;
    }
}
