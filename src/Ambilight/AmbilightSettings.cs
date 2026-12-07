using System;
using System.IO;

namespace ClawHub
{
    public enum LightMode { Ambient, Vibrant, Static, Buttons }
    public enum BrightnessSource { Display, Manual }
    public enum BatteryPolicy { Normal, Eco, Off }

    public sealed class AmbilightSettings
    {
        public bool Enabled { get; set; } = false;
        public LightMode Mode { get; set; } = LightMode.Ambient;
        public BrightnessSource BrightnessSource { get; set; } = BrightnessSource.Display;
        public int Brightness { get; set; } = 100;
        public double Saturation { get; set; } = 1.8;
        public double Smoothness { get; set; } = 0.08;
        public int Fps { get; set; } = 30;
        public string StaticColor { get; set; } = "#3E7BFA";
        public string? StaticLeft { get; set; } = "#3E7BFA";
        public string? StaticRight { get; set; } = "#3E7BFA";
        public string? ButtonsColor { get; set; } = "#3E7BFA";
        public BatteryPolicy OnBattery { get; set; } = BatteryPolicy.Eco;

        public const string JoyConBlue = "#0AB9E6", JoyConRed = "#FF3C28";

        public void Clamp()
        {
            Brightness = Math.Clamp(Brightness, 0, 100);
            Saturation = Math.Clamp(Saturation, 0.5, 3.0);
            Smoothness = Math.Clamp(Smoothness, 0.02, 1.0);
            Fps = Math.Clamp(Fps, 5, 60);
            StaticLeft ??= StaticColor;
            StaticRight ??= StaticColor;
            ButtonsColor ??= StaticRight;
        }

        public AmbilightSettings Clone() => (AmbilightSettings)MemberwiseClone();
    }

    static class AmbilightLog
    {
        static readonly object Gate = new();
        public static void Write(string msg)
        {
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(HubSettings.Dir);
                    string path = Path.Combine(HubSettings.Dir, "ambilight.log");
                    if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
                    File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff}  {msg}\n");
                }
            }
            catch { }
        }
    }
}
