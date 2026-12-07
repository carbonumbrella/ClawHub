using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClawHub
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            Theme.Apply(Resources, false);

            if (e.Args.Length >= 2 && e.Args[0] == "--render")
            {
                RenderAllTabs(e.Args[1]);
                Shutdown(0);
                return;
            }

            var win = new MainWindow();
            MainWindow = win;
            win.Show();
        }

        private static void RenderAllTabs(string outDir)
        {
            Directory.CreateDirectory(outDir);
            var win = new MainWindow();
            var root = (FrameworkElement)win.Content;
            win.Content = null;

            var holder = new Border
            {
                Child = root,
                Width = 840,
                Height = 600
            };
            holder.SetResourceReference(Border.BackgroundProperty, "Bg");
            holder.SetResourceReference(TextElement.ForegroundProperty, "Fg");
            holder.SetValue(TextElement.FontFamilyProperty, new FontFamily("Segoe UI Variable Text, Segoe UI"));
            holder.SetValue(TextElement.FontSizeProperty, 13.0);

            for (int i = 0; i < win.TabCount; i++)
            {
                win.SelectTab(i);
                holder.Measure(new Size(840, 600));
                holder.Arrange(new Rect(0, 0, 840, 600));
                holder.UpdateLayout();

                int w = (int)Math.Ceiling(840 * 1.5);
                int h = (int)Math.Ceiling(600 * 1.5);
                var rtb = new RenderTargetBitmap(w, h, 144, 144, PixelFormats.Pbgra32);
                rtb.Render(holder);
                var enc = new JpegBitmapEncoder { QualityLevel = 92 };
                enc.Frames.Add(BitmapFrame.Create(rtb));
                using var fs = File.Create(Path.Combine(outDir, $"tab{i}.jpg"));
                enc.Save(fs);
            }
        }
    }
}
