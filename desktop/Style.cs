using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Input;

namespace ForkGauge {
    sealed class Weave : FrameworkElement {
        protected override void OnRender(DrawingContext drawing) {
            double width = ActualWidth, height = ActualHeight;
            if (width < 1 || height < 1) return;
            drawing.PushClip(new RectangleGeometry(new Rect(RenderSize), 16, 16));
            for (int line = 0; line < 23; line++) {
                double ratio = line / 22.0;
                var curve = new StreamGeometry();
                using (var context = curve.Open()) {
                    context.BeginFigure(new Point(width * .53, height + 18), false, false);
                    context.BezierTo(new Point(width * .81, height * (.8 - ratio * 1.34)),
                        new Point(width * .82, height * (1.6 - ratio * .62)),
                        new Point(width + 10, height * (.48 - ratio * .75)), true, false);
                }
                drawing.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(
                    (byte)(45 + line * 4), 130, 247, 205)), 1.1), curve);
            }
            drawing.Pop();
        }
    }

    partial class Desk {
        const string Ink = "#18272D", Sub = "#4D5D65", Muted = "#586870", Green = "#116B58",
            Sea = "#E2F1EB", Wash = "#F2F4F6", Line = "#DDE3E8", White = "#FFFFFF",
            Warn = "#995313", Pale = "#FFF0D9", Navy = "#112E33", Mint = "#9AEDD0", RailFill = "#E9EDF1";
        static readonly FontFamily Face = new FontFamily("Segoe UI, Microsoft YaHei UI");
        static readonly ControlTemplate ButtonSkin = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
              xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
                <Border x:Name='surface' CornerRadius='8' Background='{TemplateBinding Background}'
                    BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'
                    Padding='{TemplateBinding Padding}' SnapsToDevicePixels='True'>
                   <ContentPresenter VerticalAlignment='Center' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'/>
                </Border>
                <ControlTemplate.Triggers>
                   <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='surface' Property='Opacity' Value='.78'/></Trigger>
                   <Trigger Property='IsPressed' Value='True'><Setter TargetName='surface' Property='Opacity' Value='.58'/></Trigger>
                   <Trigger Property='IsEnabled' Value='False'><Setter TargetName='surface' Property='Opacity' Value='.55'/></Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>");
        static SolidColorBrush Paint(string hex) {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            return brush;
        }
        static TextBlock Type(string text, double size = 14, string color = Ink, bool bold = false) {
            return new TextBlock { Text = text, FontFamily = Face, FontSize = size, Foreground = Paint(color),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center, LineHeight = Math.Ceiling(size * 1.48) };
        }
        static StackPanel Stack(params UIElement[] items) {
            var panel = new StackPanel();
            foreach (var item in items) if (item != null) panel.Children.Add(item);
            return panel;
        }
        static StackPanel Row(params UIElement[] items) {
            var panel = Stack(items);
            panel.Orientation = Orientation.Horizontal;
            return panel;
        }
        static FrameworkElement Pad(FrameworkElement element, double left = 0, double top = 0,
            double right = 0, double bottom = 0) {
            element.Margin = new Thickness(left, top, right, bottom);
            return element;
        }
        static Border Box(UIElement content, string fill = White, double padding = 16, double corner = 10, string stroke = Line) {
            return new Border { Background = Paint(fill), Padding = new Thickness(padding), CornerRadius = new CornerRadius(corner),
                BorderThickness = new Thickness(stroke == null ? 0 : 1), BorderBrush = stroke == null ? null : Paint(stroke),
                Child = content };
        }
        static DockPanel Ends(UIElement main, UIElement end) {
            var panel = new DockPanel();
            DockPanel.SetDock(end, Dock.Right);
            panel.Children.Add(end);
            panel.Children.Add(main);
            return panel;
        }
        static Grid Columns(params UIElement[] items) {
            var panel = new Grid();
            foreach (var item in items) {
                if (panel.Children.Count > 0) panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
                panel.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(item, panel.ColumnDefinitions.Count - 1);
                panel.Children.Add(item);
            }
            return panel;
        }
        static new Border Tag(string text, string fill = Sea, string color = Green) {
            var badge = Box(Type(text, 12, color, true), fill, 0, 7, null);
            badge.Padding = new Thickness(10, 4, 10, 4);
            badge.VerticalAlignment = VerticalAlignment.Center;
            badge.HorizontalAlignment = HorizontalAlignment.Left;
            return badge;
        }
        static TextBlock Symbol(string code, string color, double size = 16) {
            var symbol = Type(code, size, color);
            symbol.FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");
            return symbol;
        }
        static Button ButtonFor(string text, Action action, string fill = Green, string color = White,
            string glyph = null, bool border = false) {
            var body = Row(glyph == null ? null : Pad(Symbol(glyph, color), 0, 0, 8), Type(text, 13, color, true));
            var button = new Button { Content = body, Background = Paint(fill), Template = ButtonSkin,
                BorderThickness = new Thickness(border ? 1 : 0), BorderBrush = Paint(Line), Padding = new Thickness(15, 8, 15, 8),
                Cursor = Cursors.Hand, HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(button, text);
            button.Click += (sender, args) => action();
            return button;
        }
        static Button Secondary(string title, Action action) { return ButtonFor(title, action, White, Green, null, true); }
        static FrameworkElement Section(string title, string description) {
            return Pad(Stack(Type(title, 17, Ink, true), Pad(Type(description, 13, Sub), 0, 4)), 0, 0, 0, 11);
        }
        static Border Metric(string caption, string value, string hint, string glyph) {
            return Box(Stack(Ends(Type(caption, 13, Sub), Symbol(glyph, Green, 17)),
                Pad(Type(value, 26, Ink, true), 0, 5), Type(hint, 12, Muted)));
        }
        static TextBox Entry(string label, string content) {
            var field = new TextBox { Text = content, Foreground = Paint(Ink), FontSize = 15,
                FontFamily = Face, Background = Paint(Wash), BorderThickness = new Thickness(0),
                Padding = new Thickness(8, 7, 8, 7), MaxLength = 16, VerticalContentAlignment = VerticalAlignment.Center };
            System.Windows.Automation.AutomationProperties.SetName(field, label);
            return field;
        }
        static FrameworkElement Field(string label, TextBox entry) {
            return Stack(Pad(Type(label, 13, Sub), 0, 0, 0, 6), Box(entry, Wash, 0, 6));
        }
        static FrameworkElement Segments(string[] labels, int selected, Action<int> change) {
            var options = labels.Select((label, index) => {
                var button = ButtonFor(label, () => change(index), index == selected ? Green : White,
                    index == selected ? White : Sub, null, index != selected);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                return button;
            });
            return Columns(options.ToArray());
        }
        static FrameworkElement Note(string message, bool alert = false) {
            return Box(Type(message, 13, alert ? Warn : Sub), alert ? Pale : "#E9F0F1", 13, 9, null);
        }
    }
}
