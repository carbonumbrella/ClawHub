using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClawHub
{
    public enum ThemePreference { Auto, Dark, Light }

    public sealed class HubSettings
    {
        public static readonly string Dir =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ClawHub");
        public static readonly string FilePath = Path.Combine(Dir, "settings.json");
        public static event Action? Saved;
        private static readonly object _ioLock = new();

        public string Language { get; set; } = "auto";
        public ThemePreference ThemeMode { get; set; } = ThemePreference.Auto;
        public bool MinimizeToTray { get; set; } = true;
        public bool Autostart { get; set; } = false;

        // ArcSync (VRR)
        public bool VrrCheckOnLogon { get; set; } = true;
        public string VrrExpectedMode { get; set; } = "full";
        public bool VrrExpectedLfc { get; set; } = true;

        // Sleep
        public bool SleepCheckOnLogon { get; set; } = true;

        // Input (kbdhaptic)
        public bool HapticsEnabled { get; set; } = false;
        public int HapticStrength { get; set; } = 1; // 0=soft, 1=medium, 2=strong
        public bool ExplorerNavEnabled { get; set; } = false;
        public bool DesktopNavEnabled { get; set; } = false;
        public bool AutoRotateEnabled { get; set; } = false;

        // Ambilight
        public AmbilightSettings Ambilight { get; set; } = new();

        static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };

        public static HubSettings Load()
        {
            lock (_ioLock)
            {
                if (!File.Exists(FilePath)) return Normalize(new HubSettings());
                for (int attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        using var fs = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                        using var sr = new StreamReader(fs);
                        var s = JsonSerializer.Deserialize<HubSettings>(sr.ReadToEnd(), Json) ?? new HubSettings();
                        return Normalize(s);
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        System.Threading.Thread.Sleep(50);
                    }
                    catch
                    {
                        break;
                    }
                }
                return Normalize(new HubSettings());
            }
        }

        public void Save()
        {
            lock (_ioLock)
            {
                Saved?.Invoke();
                Directory.CreateDirectory(Dir);
                string tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                File.Move(tmp, FilePath, true);
            }
        }

        static HubSettings Normalize(HubSettings s)
        {
            s.Language = Lang.Normalize(s.Language);
            s.HapticStrength = Math.Clamp(s.HapticStrength, 0, 2);
            s.Ambilight ??= new AmbilightSettings();
            s.Ambilight.Clamp();
            return s;
        }
    }
}
