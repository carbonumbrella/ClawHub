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
        public ThemePreference ThemeMode { get; set; } = ThemePreference.Light;
        public bool MinimizeToTray { get; set; } = true;
        public bool Autostart { get; set; } = false;

        // ArcSync (VRR)
        public bool VrrCheckOnLogon { get; set; } = true;
        public string VrrExpectedMode { get; set; } = "full";
        public bool VrrExpectedLfc { get; set; } = true;

        internal VrrMode ExpectedVrrMode => VrrExpectedMode switch
        {
            "stock" => VrrMode.Stock,
            "off" or "off-low" or "off60" => VrrMode.Off,
            _ => VrrMode.Full
        };

        internal uint GetExpectedRefreshRate(uint max, uint lower, bool has60) => VrrExpectedMode switch
        {
            "off-low" when lower > 0 => lower,
            "off60" when has60 => 60,
            _ => max
        };

        // Sleep
        public int IdleHibernateBatterySeconds { get; set; }
        public int IdleHibernateAcSeconds { get; set; }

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

        internal static HubSettings LoadForStartup()
        {
            lock (_ioLock)
            {
                if (File.Exists(FilePath)) return Load();
                var migrated = ImportLegacy(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
                if (migrated == null) return new HubSettings();
                try { migrated.Save(); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return migrated;
            }
        }

        internal static HubSettings? ImportLegacy(string roaming, string local)
        {
            var result = new HubSettings();
            bool imported = false;
            string backup = Path.Combine(roaming, "ClawHub", "legacy-backup");
            var legacyJson = new JsonSerializerOptions(Json) { PropertyNameCaseInsensitive = true };

            T? ReadLegacy<T>(params string[] paths) where T : class
            {
                foreach (string path in paths)
                {
                    try
                    {
                        if (File.Exists(path) && JsonSerializer.Deserialize<T>(File.ReadAllText(path), legacyJson) is T settings)
                            return settings;
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (JsonException) { }
                }
                return null;
            }

            var vrr = ReadLegacy<ArcSyncConfig>(Path.Combine(roaming, "ArcSyncSwitch", "config.json"),
                Path.Combine(backup, "ArcSyncSwitch-roaming", "config.json"), Path.Combine(backup, "ArcSyncSwitch", "config.json"));
            if (vrr != null)
            {
                result.VrrExpectedMode = vrr.Mode switch { VrrMode.Stock => "stock", VrrMode.Off => "off", _ => "full" };
                result.VrrExpectedLfc = vrr.LfcEnabled;
                result.Language = vrr.Language;
                imported = true;
            }

            var lighting = ReadLegacy<LegacyAmbilight>(Path.Combine(roaming, "ClawAmbilight", "settings.json"),
                Path.Combine(backup, "ClawAmbilight-roaming", "settings.json"), Path.Combine(backup, "ClawAmbilight", "settings.json"));
            if (lighting != null)
            {
                lighting.StaticLeft ??= lighting.StaticColor;
                lighting.StaticRight ??= lighting.StaticColor;
                lighting.ButtonsColor ??= lighting.StaticRight;
                result.Ambilight = lighting;
                if (Lang.Normalize(result.Language) == "auto") result.Language = lighting.Language;
                imported = true;
            }

            foreach (string directory in new[]
            {
                Path.Combine(local, "Programs", "kbdhaptic"), Path.Combine(local, "kbdhaptic"),
                Path.Combine(backup, "kbdhaptic-programs"), Path.Combine(backup, "kbdhaptic-local")
            })
            {
                string ini = Path.Combine(directory, "kbdhaptic.ini");
                try
                {
                    if (!File.Exists(ini)) continue;
                    bool recognized = false;
                    foreach (string line in File.ReadAllLines(ini))
                    {
                        string[] pair = line.Split(';', 2)[0].Split('=', 2, StringSplitOptions.TrimEntries);
                        if (pair.Length != 2) continue;
                        bool enabled = pair[1].ToLowerInvariant() is "true" or "1" or "yes" or "on";
                        switch (pair[0].ToLowerInvariant())
                        {
                            case "enabled": result.HapticsEnabled = enabled; break;
                            case "gamepadbuttonsinexplorer":
                            case "gamepadenterinexplorer": result.ExplorerNavEnabled = enabled; break;
                            case "autorotate": result.AutoRotateEnabled = enabled; break;
                            case "clickintensity" when int.TryParse(pair[1], out int intensity):
                                result.HapticStrength = intensity < 28 ? 0 : intensity < 48 ? 1 : 2;
                                break;
                            case "language":
                                if (Lang.Normalize(result.Language) == "auto") result.Language = pair[1];
                                break;
                            default: continue;
                        }
                        recognized = true;
                    }
                    if (recognized) { imported = true; break; }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }

            return imported ? Normalize(result) : null;
        }

        private sealed class LegacyAmbilight : AmbilightSettings
        {
            public LegacyAmbilight()
            {
                Enabled = true;
                StaticLeft = StaticRight = ButtonsColor = null;
            }

            public string Language { get; set; } = "auto";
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
            s.IdleHibernateBatterySeconds = IdleHibernation.ValidDelay(s.IdleHibernateBatterySeconds);
            s.IdleHibernateAcSeconds = IdleHibernation.ValidDelay(s.IdleHibernateAcSeconds);
            s.Ambilight ??= new AmbilightSettings();
            s.Ambilight.Clamp();
            return s;
        }
    }
}
