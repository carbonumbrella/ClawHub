using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;

namespace ClawHub
{
    static class Lang
    {
        public static string Preference { get; private set; } = "auto";
        public static bool IsRu { get; private set; } = DetectOsRu();
        public static CultureInfo Culture => CultureInfo.GetCultureInfo(IsRu ? "ru-RU" : "en-US");

        public static string Normalize(string? pref)
        {
            if (string.Equals(pref, "ru", StringComparison.OrdinalIgnoreCase)) return "ru";
            if (string.Equals(pref, "en", StringComparison.OrdinalIgnoreCase)) return "en";
            return "auto";
        }

        static bool DetectOsRu()
        {
            CultureInfo.CurrentUICulture.ClearCachedData();
            return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase);
        }

        public static bool Apply(ResourceDictionary? res, string? pref)
        {
            string norm = Normalize(pref);
            bool nextRu = norm == "ru" || (norm == "auto" && DetectOsRu());
            bool changed = nextRu != IsRu || norm != Preference;
            Preference = norm;
            IsRu = nextRu;
            if (res != null)
            {
                foreach (var kv in Strings)
                    res["Str_" + kv.Key] = nextRu ? kv.Value.Ru : kv.Value.En;
            }
            return changed;
        }

        public static string S(string key) =>
            Strings.TryGetValue(key, out var pair) ? (IsRu ? pair.Ru : pair.En) : key;

        public static string F(string key, params object[] args) =>
            string.Format(Culture, S(key), args);

        static readonly Dictionary<string, (string Ru, string En)> Strings = new()
        {
            // Shell & Tray
            ["ThemeBtn"] = ("Тема", "Theme"),
            ["LangBtnAuto"] = ("Язык: Авто", "Lang: Auto"),
            ["LangBtnRu"] = ("Язык: RU", "Lang: RU"),
            ["LangBtnEn"] = ("Язык: EN", "Lang: EN"),
            ["CloseTip"] = ("Закрыть", "Close"),
            ["TraySettings"] = ("Настройки", "Settings"),
            ["TrayExit"] = ("Выход", "Exit"),
            ["Tab0"] = ("Экран и VRR", "Display & VRR"),
            ["Tab1"] = ("Сон и питание", "Sleep & Power"),
            ["Tab2"] = ("Подсветка", "Ambilight"),
            ["Tab3"] = ("Ввод и система", "Input & System"),

            // Engine error & status strings
            ["ErrNoActiveDisplay"] = ("Активный внутренний дисплей не найден.", "No active internal display found."),
            ["ErrNoAdapter"] = ("Видеоадаптер Intel не найден.", "Intel display adapter not found."),
            ["ErrNoArcDisplay"] = ("Дисплей Intel Arc Sync не обнаружен.", "Intel Arc Sync display not detected."),
            ["ResInstallOk"] = ("Разрешения 1600x1000 и 1536x960 установлены (EDID_OVERRIDE).", "Resolutions 1600x1000 and 1536x960 installed (EDID_OVERRIDE)."),
            ["ResRemoveOk"] = ("Кастомные разрешения удалены (EDID_OVERRIDE очищен).", "Custom resolutions removed (EDID_OVERRIDE cleared)."),
            ["ColorMissing"] = ("Не найден встроенный цветовой профиль.", "Embedded color profile not found."),
            ["ColorApplyOk"] = ("Профиль PN8007QB1_2_cal.icm установлен в систему. Выберите его по умолчанию в окне «Управление цветом».", "PN8007QB1_2_cal.icm installed. Set it as default in Color Management."),
            ["ColorRemoveOk"] = ("Профиль 6500K удален.", "6500K color profile removed."),
            ["UacFail"] = ("Не удалось запустить PowerShell с правами администратора.", "Failed to start elevated PowerShell."),
            ["TimeoutErr"] = ("Превышено время ожидания операции.", "Operation timed out."),
            ["ExitCodeErr"] = ("Ошибка выполнения (код {0}).", "Execution error (code {0})."),

            // Tab 0: Display & VRR
            ["SecVrr"] = ("INTEL ARC SYNC (VRR) И LFC", "INTEL ARC SYNC (VRR) & LFC"),
            ["TipVrr"] = (
                "Управляет нижней границей адаптивной частоты (48..120 Гц вместо заводских 60..120 Гц) и компенсацией низкого FPS (LFC) напрямую через Intel ControlLib.",
                "Controls the adaptive refresh rate floor (48..120 Hz vs stock 60..120 Hz) and Low Framerate Compensation (LFC) via Intel ControlLib."),
            ["VrrFull"] = ("48..120 Гц", "48..120 Hz"),
            ["VrrStock"] = ("60..120 Гц", "60..120 Hz"),
            ["VrrOff"] = ("Выкл", "Off"),
            ["LfcTitle"] = ("LFC (Low Framerate Compensation)", "LFC (Low Framerate Compensation)"),
            ["LfcSub"] = ("Сглаживание при падении FPS ниже границы VRR", "Smooth frame pacing below the VRR floor"),
            ["VrrCheckLogon"] = ("Проверять и восстанавливать VRR при входе", "Verify and restore VRR at logon"),
            ["BtnApplyVrr"] = ("Применить VRR", "Apply VRR"),
            ["BtnDefaultVrr"] = ("Заводской", "Stock"),

            ["SecRes"] = ("РАЗРЕШЕНИЯ 16:10 (EDID)", "16:10 RESOLUTIONS (EDID)"),
            ["TipRes"] = (
                "Динамически читает EDID активной панели, добавляет 1600x1000 (1.20x) и 1536x960 (1.25x) с сохранением VRR 48..120 Гц и перезапускает видеодрайвер.",
                "Dynamically patches the active display EDID to add 1600x1000 (1.20x) and 1536x960 (1.25x) while keeping 48..120 Hz VRR, then restarts the GPU driver."),
            ["BtnResInstall"] = ("Установить (UAC)", "Install (UAC)"),
            ["BtnResRemove"] = ("Удалить (UAC)", "Remove (UAC)"),

            ["SecColor"] = ("ЦВЕТОВОЙ ПРОФИЛЬ 6500K (D65)", "6500K COLOR PROFILE (D65)"),
            ["ColorTitle"] = ("Калиброванный профиль (.icm)", "Calibrated display profile (.icm)"),
            ["ColorSub"] = ("Точка белого 6500K вместо ~7850K", "6500K white point instead of ~7850K"),
            ["BtnColorApply"] = ("Установить", "Install"),
            ["BtnColorRemove"] = ("Удалить", "Remove"),

            ["SecRotate"] = ("АВТОПОВОРОТ ЭКРАНА", "SCREEN AUTO-ROTATE"),
            ["TipRotate"] = (
                "Читает датчик SimpleOrientationSensor напрямую (Windows 11 не использует его сам на MSI Claw) и синхронизируется с замком поворота Windows.",
                "Reads SimpleOrientationSensor directly and respects the Windows auto-rotation lock."),
            ["RotateTitle"] = ("Автоповорот экрана (WinRT)", "Screen auto-rotate (WinRT)"),

            // Tab 1: Sleep & Power
            ["SecProfile"] = ("ПРОФИЛЬ СНА", "SLEEP PROFILE"),
            ["TipProfile"] = (
                "Портативный: от сети автосон выкл, от батареи сон 10 мин / гибернация 3 ч, кнопка питания -> сон, сеть во сне и RTC выкл. Гибернация: уводит сразу в гибернацию. Сон везде: 10 м / 30 м в обоих режимах.",
                "Portable: AC auto sleep off, DC sleep 10m / hibernate 3h, power button -> sleep, standby network and RTC off. Hibernate: direct hibernate. Always Sleep: 10m / 30m in both modes."),
            ["ProfPortable"] = ("Портатив", "Portable"),
            ["ProfHibernate"] = ("Гиберн.", "Hibernate"),
            ["ProfSleepAll"] = ("Сон везде", "Always"),
            ["ProfCustom"] = ("Свой", "Custom"),

            ["SecTimers"] = ("ТАЙМЕРЫ ПРОСТОЯ", "IDLE TIMERS"),
            ["SrcDc"] = ("От батареи", "On battery"),
            ["SrcAc"] = ("От сети", "Plugged in"),
            ["SleepAfter"] = ("Сон при простое", "Sleep after"),
            ["HibAfter"] = ("Гибернация после сна", "Hibernate after"),
            ["Off"] = ("Выкл", "Off"),
            ["M5"] = ("5 м", "5m"),
            ["M10"] = ("10 м", "10m"),
            ["M30"] = ("30 м", "30m"),
            ["H1"] = ("1 ч", "1h"),
            ["H2"] = ("2 ч", "2h"),
            ["H3"] = ("3 ч", "3h"),

            ["SecWakeLog"] = ("ПОСЛЕДНИЙ СОН (KERNEL-POWER 507)", "LAST SLEEP (KERNEL-POWER 507)"),
            ["NoSleepLog"] = ("Нет данных о последнем сне.", "No recent sleep session data."),

            ["SecPowerBtn"] = ("КНОПКА ПИТАНИЯ И ЗАЩИТА", "POWER BUTTON & PROTECTION"),
            ["BtnSleep"] = ("Кнопка: Сон", "Button: Sleep"),
            ["BtnHib"] = ("Кнопка: Гиберн.", "Button: Hibernate"),
            ["StandbyNet"] = ("Сеть во сне (Modern Standby)", "Network in standby"),
            ["RtcWake"] = ("Таймеры пробуждения (RTC)", "Wake timers (RTC)"),
            ["HybridSleep"] = ("Гибридный спящий режим", "Hybrid sleep"),
            ["SleepCheckLogon"] = ("Проверять профиль сна при входе", "Verify sleep profile at logon"),
            ["EnableHib"] = ("Включить гибернацию Windows (UAC)", "Enable Windows Hibernate (UAC)"),

            ["SecWakeSrc"] = ("ИСТОЧНИКИ ПРОБУЖДЕНИЯ", "WAKE SOURCES"),
            ["BtnWakeDisable"] = ("Отключить (UAC)", "Disable (UAC)"),
            ["BtnWakeHide"] = ("Скрыть", "Hide"),
            ["BtnWakeUnhide"] = ("Вернуть", "Unhide"),
            ["BtnExportPs1"] = ("Экспорт .ps1", "Export .ps1"),
            ["BtnSleepReset"] = ("Сброс Windows (UAC)", "Reset Windows (UAC)"),

            // Tab 2: Ambilight
            ["SecAmbState"] = ("ПОДСВЕТКА КОНТРОЛЛЕРА (CLAWAMBILIGHT)", "CONTROLLER BACKLIGHT (CLAWAMBILIGHT)"),
            ["AmbEnable"] = ("Включить динамическую подсветку", "Enable dynamic backlight"),
            ["AmbEnableSub"] = ("Захват DXGI Desktop Duplication и HID 0x0F в RAM контроллера", "DXGI capture & HID 0x0F controller RAM updates"),
            ["AmbModeLabel"] = ("Режим подсветки", "Lighting mode"),
            ["ModeAmbient"] = ("Мягкий", "Ambient"),
            ["ModeVibrant"] = ("Яркий", "Vibrant"),
            ["ModeStatic"] = ("Свой цвет", "Static"),
            ["ModeButtons"] = ("Кнопки ABXY", "ABXY only"),
            ["BtnJoyCon"] = ("Joy-Con", "Joy-Con"),
            ["PickLeft"] = ("Левый стик", "Left stick"),
            ["PickRight"] = ("Правый + ABXY", "Right + ABXY"),
            ["PickButtons"] = ("Цвет кнопок", "Buttons color"),

            ["SecAmbTune"] = ("ЯРКОСТЬ И ПОЛИТИКА БАТАРЕИ", "BRIGHTNESS & BATTERY POLICY"),
            ["SecFps"] = ("Частота захвата", "Capture rate"),
            ["SecSat"] = ("Насыщенность", "Saturation"),
            ["SecSmooth"] = ("Плавность", "Smoothness"),
            ["BrightFollow"] = ("Как экран", "Follow display"),
            ["BrightManual"] = ("Вручную", "Manual"),
            ["BatNormal"] = ("Обычный", "Normal"),
            ["BatEco"] = ("Эко (10 FPS)", "Eco (10 FPS)"),
            ["BatOff"] = ("Выкл от АКБ", "Off on battery"),

            // Tab 3: Input & System
            ["SecInput"] = ("ВВОД И ВИБРООТКЛИК (KBDHAPTIC)", "INPUT & HAPTICS (KBDHAPTIC)"),
            ["HapticsTitle"] = ("Виброотклик экранной клавиатуры (XInput)", "Touch keyboard haptics (XInput)"),
            ["HapticsSub"] = ("Короткий тактильный импульс при нажатиях через IFrameworkInputPane", "Short haptic pulse on touch keyboard taps"),
            ["HapticStrength"] = ("Сила импульса", "Pulse strength"),
            ["StrSoft"] = ("Мягкий", "Soft"),
            ["StrMed"] = ("Средний", "Medium"),
            ["StrStrong"] = ("Сильный", "Strong"),
            ["BtnTestPulse"] = ("Тест", "Test"),
            ["NavTitle"] = ("Навигация в Проводнике геймпадом", "Explorer gamepad navigation"),
            ["NavSub"] = ("A: открыть, B: назад, Y: вверх, X: контекстное меню", "A: open, B: back, Y: up, X: context menu"),

            ["SecOpt"] = ("ОПТИМИЗАЦИЯ WINDOWS 11", "WINDOWS 11 OPTIMIZATION"),
            ["OptSub"] = ("Скрипт optimize-handheld рекомендуется запускать после крупных обновлений Windows 11.", "Run optimize-handheld after major Windows 11 updates."),
            ["BtnOptGh"] = ("Открыть optimize-handheld на GitHub", "Open optimize-handheld on GitHub"),

            ["SecHub"] = ("CLAWHUB И МИГРАЦИЯ УТИЛИТ", "CLAWHUB & MIGRATION"),
            ["AutostartTitle"] = ("Запускать ClawHub при входе (--tray)", "Start ClawHub at logon (--tray)"),
            ["TrayCloseTitle"] = ("Сворачивать в трей при закрытии окна", "Minimize to tray on close"),
            ["TrayCloseSub"] = ("Меню трея: только Настройки и Выход", "Minimal tray menu: Settings & Exit"),
            ["BtnScanLegacy"] = ("Проверить отдельные утилиты", "Scan standalone apps"),
            ["BtnStopLegacy"] = ("Остановить и отключить автозапуск", "Stop & disable autostart"),
        };
    }
}
