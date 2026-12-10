using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ClawHub
{
    public sealed class ColorPicker : Grid
    {
        public event Action<string>? ColorChanged;
        public event Action<string>? ColorCommitted;

        private static readonly string[] Presets =
        [
            "#FFFFFF", "#FF3C28", "#FF9500", "#F59E0B", "#E6FF00", "#1EDC00",
            "#107C10", "#0AB9E6", "#3E7BFA", "#A855F7", "#AF52DE", "#FF3278"
        ];
        private const double PaletteWidth = 264, PaletteHeight = 156, HueHeight = 30, HueTrackHeight = 14;

        private readonly Button _trigger = new() { Width = 160 };
        private readonly TextBlock _caption = new() { FontSize = 12, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _hexLabel = new() { FontSize = 10, FontFamily = new FontFamily("Cascadia Mono, Consolas") };
        private readonly SolidColorBrush _sample = new(Colors.White);
        private readonly TextBox _hexBox = new()
        {
            Width = 106, Height = 36, VerticalContentAlignment = VerticalAlignment.Center,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 14, BorderThickness = new Thickness(0),
            MaxLength = 7, CharacterCasing = CharacterCasing.Upper
        };
        private readonly Button _done = new() { MinWidth = 86 };
        private readonly Popup _popup = new()
        {
            StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 6
        };
        private readonly Rectangle _svHue = new() { RadiusX = 10, RadiusY = 10 };
        private readonly Ellipse _svMark = new() { Width = 16, Height = 16, StrokeThickness = 2, IsHitTestVisible = false };
        private readonly Ellipse _hueMark = new()
        {
            Width = 18, Height = 18, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false
        };
        private double _h, _s, _v = 1;
        private bool _updating;

        public string Hex { get; private set; } = "#FFFFFF";
        internal FrameworkElement? GamepadPopup => _popup.IsOpen ? _popup.Child as FrameworkElement : null;
        public string Caption
        {
            get => _caption.Text;
            set
            {
                _caption.Text = value;
                AutomationProperties.SetName(_trigger, $"{value} {Hex}");
            }
        }

        /// <summary>Detaches the popup content for offscreen rendering.</summary>
        public UIElement TakePopupContent() { var child = (UIElement)_popup.Child; _popup.Child = null; return child; }

        public ColorPicker()
        {
            _trigger.SetResourceReference(FrameworkElement.StyleProperty, "ColorTrigger");
            _hexLabel.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            var summary = new DockPanel { LastChildFill = true };
            var sample = Sample(24);
            sample.Margin = new Thickness(0, 0, 9, 0);
            summary.Children.Add(sample);
            var chevron = new Path
            {
                Width = 10, Height = 6, Data = Geometry.Parse("M 0,0 L 5,5 10,0"),
                StrokeThickness = 1.4, VerticalAlignment = VerticalAlignment.Center
            };
            chevron.SetResourceReference(Shape.StrokeProperty, "Sub");
            DockPanel.SetDock(chevron, Dock.Right);
            summary.Children.Add(chevron);
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            labels.Children.Add(_caption);
            labels.Children.Add(_hexLabel);
            summary.Children.Add(labels);
            _trigger.Content = summary;
            Children.Add(_trigger);

            _hexBox.SetResourceReference(Control.BackgroundProperty, "Ghost");
            _hexBox.SetResourceReference(Control.ForegroundProperty, "Fg");
            _hexBox.SetResourceReference(TextBoxBase.CaretBrushProperty, "Fg");
            AutomationProperties.SetName(_hexBox, "HEX");
            _hexBox.Template = RoundBoxTemplate();
            _hexBox.TextChanged += (_, _) =>
            {
                if (_updating || !TryParse(_hexBox.Text, out var color)) return;
                SetFromColor(color, notify: true, updateText: false);
                ColorCommitted?.Invoke(Hex);
            };
            _hexBox.LostKeyboardFocus += (_, _) => SyncHexText();

            _popup.PlacementTarget = _trigger;
            _popup.PopupAnimation = SystemParameters.ClientAreaAnimation ? PopupAnimation.Fade : PopupAnimation.None;
            _popup.Child = BuildPopup();
            Children.Add(_popup);
            _trigger.Click += (_, _) => _popup.IsOpen = true;
            _popup.Opened += (_, _) => _done.Focus();
            IsVisibleChanged += (_, _) => { if (!IsVisible) _popup.IsOpen = false; };
            IsEnabledChanged += (_, _) => { if (!IsEnabled) _popup.IsOpen = false; };

            SetFromColor(Colors.White, notify: false, updateText: true);
        }

        public void SetHex(string? hex)
        {
            if (!string.Equals(hex, Hex, StringComparison.OrdinalIgnoreCase) && TryParse(hex, out var color))
                SetFromColor(color, notify: false, updateText: !_hexBox.IsKeyboardFocusWithin);
        }

        private Border Sample(double size)
        {
            var sample = new Border
            {
                Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(7), Background = _sample, BorderThickness = new Thickness(1)
            };
            sample.SetResourceReference(Border.BorderBrushProperty, "Border");
            return sample;
        }

        private UIElement BuildPopup()
        {
            var root = new Border
            {
                Margin = new Thickness(6, 0, 6, 8), CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14), BorderThickness = new Thickness(1),
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.3 }
            };
            root.SetResourceReference(Border.BackgroundProperty, "Bg");
            root.SetResourceReference(Border.BorderBrushProperty, "Border");
            KeyboardNavigation.SetTabNavigation(root, KeyboardNavigationMode.Cycle);
            KeyboardNavigation.SetDirectionalNavigation(root, KeyboardNavigationMode.Contained);
            root.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                ClosePopup();
            };
            var stack = new StackPanel { Width = PaletteWidth };
            var title = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 11) };
            title.SetResourceReference(TextBlock.TextProperty, "Str_ColorPickerTitle");
            title.SetResourceReference(TextBlock.ForegroundProperty, "Fg");
            stack.Children.Add(title);

            var sv = new Grid { Height = PaletteHeight, Cursor = Cursors.Cross, ClipToBounds = true };
            sv.Children.Add(_svHue);
            sv.Children.Add(new Rectangle
            {
                RadiusX = 10, RadiusY = 10,
                Fill = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0)
            });
            sv.Children.Add(new Rectangle
            {
                RadiusX = 10, RadiusY = 10,
                Fill = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90)
            });
            var svCanvas = new Canvas { IsHitTestVisible = false };
            svCanvas.Children.Add(_svMark);
            sv.Children.Add(svCanvas);
            ConnectPicker(sv, point =>
            {
                _s = Math.Clamp(point.X / PaletteWidth, 0, 1);
                _v = 1 - Math.Clamp(point.Y / PaletteHeight, 0, 1);
                FromHsv();
            });
            stack.Children.Add(sv);

            var hueStops = new GradientStopCollection();
            for (int i = 0; i <= 6; i++) hueStops.Add(new GradientStop(HsvToColor(i * 60 % 360, 1, 1), i / 6.0));
            var hue = new Grid { Height = HueHeight, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            hue.Children.Add(new Rectangle
            {
                RadiusX = 7, RadiusY = 7, Height = HueTrackHeight, VerticalAlignment = VerticalAlignment.Center,
                Fill = new LinearGradientBrush(hueStops, 0)
            });
            var hueCanvas = new Canvas { IsHitTestVisible = false };
            hueCanvas.Children.Add(_hueMark);
            hue.Children.Add(hueCanvas);
            ConnectPicker(hue, point =>
            {
                _h = Math.Clamp((point.X - 9) / (PaletteWidth - 18), 0, 0.9999) * 360;
                FromHsv();
            });
            stack.Children.Add(hue);

            var presets = new UniformGrid { Rows = 2, Columns = 6, Margin = new Thickness(0, 3, 0, 10) };
            foreach (string hex in Presets)
            {
                TryParse(hex, out var color);
                var dot = new Button
                {
                    Width = 34, Height = 34, Margin = new Thickness(0, 0, 0, 4),
                    Background = new SolidColorBrush(color), ToolTip = hex
                };
                dot.SetResourceReference(FrameworkElement.StyleProperty, "SwatchBtn");
                AutomationProperties.SetName(dot, hex);
                dot.Click += (_, _) =>
                {
                    SetFromColor(color, notify: true, updateText: true);
                    ColorCommitted?.Invoke(Hex);
                };
                presets.Children.Add(dot);
            }
            stack.Children.Add(presets);

            var footer = new DockPanel { LastChildFill = false };
            var current = Sample(26);
            current.Margin = new Thickness(0, 0, 8, 0);
            footer.Children.Add(current);
            footer.Children.Add(_hexBox);
            _done.SetResourceReference(FrameworkElement.StyleProperty, "Flat");
            _done.SetResourceReference(ContentControl.ContentProperty, "Str_DialogSuccess");
            _done.Click += (_, _) => ClosePopup();
            DockPanel.SetDock(_done, Dock.Right);
            footer.Children.Add(_done);
            stack.Children.Add(footer);
            root.Child = stack;
            return root;
        }

        private void ClosePopup()
        {
            _popup.IsOpen = false;
            _trigger.Focus();
        }

        private void ConnectPicker(Grid surface, Action<Point> select)
        {
            surface.MouseLeftButtonDown += (_, e) =>
            {
                if (!surface.CaptureMouse()) return;
                e.Handled = true;
                select(e.GetPosition(surface));
            };
            surface.MouseMove += (_, e) =>
            {
                if (surface.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                    select(e.GetPosition(surface));
            };
            surface.MouseLeftButtonUp += (_, e) =>
            {
                if (!surface.IsMouseCaptured) return;
                e.Handled = true;
                select(e.GetPosition(surface));
                surface.ReleaseMouseCapture();
            };
            surface.LostMouseCapture += (_, _) => ColorCommitted?.Invoke(Hex);

            TouchDevice? activeTouch = null;
            surface.TouchDown += (_, e) =>
            {
                e.Handled = true;
                if (activeTouch != null || !e.TouchDevice.Capture(surface)) return;
                activeTouch = e.TouchDevice;
                select(e.GetTouchPoint(surface).Position);
            };
            surface.TouchMove += (_, e) =>
            {
                if (e.TouchDevice != activeTouch) return;
                e.Handled = true;
                select(e.GetTouchPoint(surface).Position);
            };
            surface.TouchUp += (_, e) =>
            {
                if (e.TouchDevice != activeTouch) return;
                e.Handled = true;
                select(e.GetTouchPoint(surface).Position);
                e.TouchDevice.Capture(null);
            };
            surface.LostTouchCapture += (_, e) =>
            {
                if (e.TouchDevice != activeTouch) return;
                activeTouch = null;
                ColorCommitted?.Invoke(Hex);
            };
        }

        private void FromHsv() => Apply(HsvToColor(_h, _s, _v), notify: true, updateText: true);

        private void SetFromColor(Color color, bool notify, bool updateText)
        {
            ColorToHsv(color, out double hue, out _s, out _v);
            if (_s > 0.001 && _v > 0.001) _h = hue;
            Apply(color, notify, updateText);
        }

        private void Apply(Color color, bool notify, bool updateText)
        {
            Hex = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
            _sample.Color = color;
            _hexLabel.Text = Hex;
            AutomationProperties.SetName(_trigger, $"{Caption} {Hex}");
            _svHue.Fill = new SolidColorBrush(HsvToColor(_h, 1, 1));
            Canvas.SetLeft(_svMark, Math.Clamp(_s * PaletteWidth - 8, 0, PaletteWidth - 16));
            Canvas.SetTop(_svMark, Math.Clamp((1 - _v) * PaletteHeight - 8, 0, PaletteHeight - 16));
            Canvas.SetLeft(_hueMark, _h / 360 * (PaletteWidth - 18));
            Canvas.SetTop(_hueMark, (HueHeight - 18) / 2);
            _hueMark.Fill = _svHue.Fill;
            _svMark.Stroke = _v > 0.55 && _s < 0.45 ? Brushes.Black : Brushes.White;
            if (updateText) SyncHexText();
            if (notify) ColorChanged?.Invoke(Hex);
        }

        private void SyncHexText()
        {
            if (string.Equals(_hexBox.Text, Hex, StringComparison.Ordinal)) return;
            _updating = true;
            _hexBox.Text = Hex;
            _updating = false;
        }


        static bool TryParse(string? s, out Color c)
        {
            c = Colors.White;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().TrimStart('#');
            if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, null, out int v)) return false;
            c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        static Color HsvToColor(double h, double s, double v)
        {
            double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
            (double r, double g, double b) = (h % 360) switch
            {
                < 60 => (c, x, 0d), < 120 => (x, c, 0d), < 180 => (0d, c, x),
                < 240 => (0d, x, c), < 300 => (x, 0d, c), _ => (c, 0d, x),
            };
            return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
        }

        static void ColorToHsv(Color col, out double h, out double s, out double v)
        {
            double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
            double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
            h = d == 0 ? 0 : max == r ? 60 * ((g - b) / d % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
            if (h < 0) h += 360;
            s = max == 0 ? 0 : d / max;
            v = max;
        }

        static ControlTemplate RoundBoxTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Background")
                { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            var host = new FrameworkElementFactory(typeof(ScrollViewer)) { Name = "PART_ContentHost" };
            host.SetValue(MarginProperty, new Thickness(6, 0, 6, 0));
            host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(host);
            return new ControlTemplate(typeof(TextBox)) { VisualTree = border };
        }
    }
}
