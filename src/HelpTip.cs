using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ClawHub
{
    // Small touch-friendly "?" button next to a block or setting; tap/click toggles a themed explanation popup.
    public sealed class HelpTip : Border
    {
        public static readonly DependencyProperty TextProperty =
            DependencyProperty.Register(nameof(Text), typeof(string), typeof(HelpTip), new PropertyMetadata(""));

        public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }

        readonly Popup _popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom };

        public HelpTip()
        {
            Width = Height = 18;
            CornerRadius = new CornerRadius(9);
            Margin = new Thickness(7, 0, 0, 0);
            VerticalAlignment = VerticalAlignment.Center;
            Cursor = Cursors.Hand;
            SetResourceReference(BackgroundProperty, "Ghost");
            var q = new TextBlock
            {
                Text = "?",
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                LineHeight = 14,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(0, 0, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            q.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
            Child = q;
            _popup.PlacementTarget = this;
            MouseLeftButtonUp += (_, e) =>
            {
                if (!_popup.IsOpen) Build();
                _popup.IsOpen = !_popup.IsOpen;
                e.Handled = true;
            };
        }

        Brush Res(string key, Brush fallback) => TryFindResource(key) as Brush ?? fallback;

        void Build()
        {
            var body = new TextBlock
            {
                Text = Text,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 360,
                FontSize = 12.5,
                LineHeight = 18,
                Foreground = Res("Fg", Brushes.White)
            };
            var card = new Border
            {
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 12),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 6, 12, 12),
                Child = body,
                Background = Res("Card", new SolidColorBrush(Color.FromRgb(0x2E, 0x2E, 0x35))),
                BorderBrush = Res("Border", Brushes.Gray),
                Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.35 }
            };
            card.MouseLeftButtonUp += (_, _) => _popup.IsOpen = false;
            _popup.Child = card;
        }
    }
}

