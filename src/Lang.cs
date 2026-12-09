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
            ["Tab0"] = ("Сон и питание", "Sleep & Power"),
            ["Tab1"] = ("Экран и VRR", "Display & VRR"),
            ["Tab2"] = ("Подсветка", "Ambilight"),
            ["Tab3"] = ("Ввод и система", "Input & System"),

            // Engine error & status strings
            ["ErrNoActiveDisplay"] = ("Активный внутренний дисплей не найден.", "No active internal display found."),
            ["ErrNoAdapter"] = ("Видеоадаптер Intel не найден.", "Intel display adapter not found."),
            ["ErrNoArcDisplay"] = ("Дисплей Intel Arc Sync не обнаружен.", "Intel Arc Sync display not detected."),
            ["PowerUnavailable"] = ("Недоступно", "Unavailable"),
            ["WindowsPolicy"] = ("Задано политикой Windows", "Controlled by Windows policy"),
            ["WindowsManaged"] = ("Под управлением Windows", "Managed by Windows"),
            ["ImportantTimers"] = ("Только важные таймеры", "Important timers only"),
            ["WakeHistory24h"] = ("Пробуждения за 24 ч:", "Wakes in 24h:"),
            ["WakeHistoryUnavailable"] = ("Журнал пробуждений доступен не полностью.", "Wake history is incomplete."),
            ["DialogSuccess"] = ("Готово", "Done"),
            ["DialogError"] = ("Не удалось выполнить", "Operation failed"),
            ["DialogResetTitle"] = ("Сброс схем питания", "Reset power plans"),
            ["DialogCancel"] = ("Отмена", "Cancel"),
            ["DialogReset"] = ("Сбросить", "Reset"),
            ["DialogOk"] = ("ОК", "OK"),
            ["BusyWorking"] = ("Выполняется операция…", "Working…"),
            ["ClawTweaksAdd"] = ("Добавить в ClawTweaks", "Add to ClawTweaks"),
            ["ClawTweaksUndo"] = ("Восстановить оригинал", "Restore original"),
            ["ClawTweaksHelp"] = ("Добавляет 1600×1000 и 1536×960 в список виджета.", "Adds 1600×1000 and 1536×960 to the widget list."),
            ["ClawTweaksNeedsModes"] = ("Сначала установите дополнительные разрешения.", "Install the custom resolutions first."),
            ["ClawTweaksPatched"] = ("Разрешения добавлены. Оригинал помощника сохранён.", "The modes are added and the original helper is backed up."),
            ["ClawTweaksAlreadySupported"] = ("В помощнике уже есть оба разрешения.", "The helper already includes both resolutions."),
            ["ClawTweaksUnsupported"] = ("Эта версия помощника ClawTweaks не поддерживается.", "This version of the ClawTweaks helper is unsupported."),
            ["ClawTweaksMissing"] = ("Помощник ClawTweaks не найден. Откройте виджет и повторите попытку.", "ClawTweaks helper not found. Open the widget and try again."),
            ["ClawTweaksChanged"] = ("Помощник или настройки экрана изменились. Обновите состояние и повторите попытку.", "The helper or display configuration changed. Refresh the status and try again."),
            ["ClawTweaksLocked"] = ("Не удалось остановить или заменить помощник ClawTweaks. Закройте виджет и повторите попытку.", "Could not stop or replace the ClawTweaks helper. Close the widget and try again."),
            ["ClawTweaksConfirm"] = ("ClawHub сохранит исходный файл помощника, добавит два разрешения и перезапустит помощник, если он работает.", "ClawHub will back up the helper, add the two resolutions and restart the helper if it is running."),
            ["ClawTweaksApplyButton"] = ("Добавить", "Add"),
            ["ClawTweaksRemoveTitle"] = ("Удалить дополнительные разрешения", "Remove custom resolutions"),
            ["ClawTweaksRemoveConfirm"] = ("Удалить разрешения и восстановить оригинальный помощник ClawTweaks?", "Remove the resolutions and restore the original ClawTweaks helper?"),
            ["ClawTweaksApplied"] = ("Разрешения добавлены в ClawTweaks. Закройте и снова откройте виджет.", "The resolutions were added to ClawTweaks. Close and reopen the widget."),
            ["ClawTweaksRestored"] = ("Оригинальный помощник ClawTweaks восстановлен.", "The original ClawTweaks helper was restored."),
            ["ClawTweaksNoPatch"] = ("Патч ClawHub для текущей версии помощника не найден.", "There is no ClawHub patch for the current helper."),
            ["ClawTweaksRestartNeeded"] = ("Не удалось запустить помощник. Перезапустите Windows.", "The helper could not be restarted. Restart Windows."),
            ["ResInstallOk"] = ("Дополнительные разрешения записаны. Перезагрузите Windows, чтобы они появились в списке.", "Custom resolutions are configured. Restart Windows to make them available."),
            ["ResRemoveOk"] = ("Штатные параметры восстановлены. Перезагрузите Windows, чтобы обновить список разрешений.", "Stock display settings are restored. Restart Windows to refresh the resolution list."),
            ["ColorMissing"] = ("Не найден встроенный цветовой профиль.", "Embedded color profile not found."),
            ["ColorApplyOk"] = ("Калиброванный профиль 6500 K установлен и выбран по умолчанию.", "The calibrated 6500 K profile is installed and set as the display default."),
            ["ColorRemoveOk"] = ("Калиброванный профиль 6500K удален.", "Calibrated 6500K color profile removed."),
            ["UacFail"] = ("Не удалось запустить операцию с правами администратора.", "Failed to start elevated operation."),
            ["TimeoutErr"] = ("Превышено время ожидания операции.", "Operation timed out."),
            ["ExitCodeErr"] = ("Ошибка выполнения (код {0}).", "Execution error (code {0})."),

            // Tab 0: Display & VRR
            ["SecVrr"] = ("INTEL ARC SYNC (VRR) И LFC", "INTEL ARC SYNC (VRR) & LFC"),
            ["TipVrr"] = (
                "«Полный» использует весь диапазон VRR экрана. «Сток» включает профиль совместимости Intel. Активный диапазон считывается из драйвера. LFC сглаживает движение при падении FPS ниже нижней границы VRR.",
                "Full uses the display's entire VRR range. Stock enables Intel's compatibility profile. The active range comes from the driver. LFC smooths motion when the frame rate falls below the VRR floor."),
            ["VrrFull"] = ("Полный", "Full"),
            ["VrrStock"] = ("Сток", "Stock"),
            ["VrrOff"] = ("Выкл", "Off"),
            ["VrrOff60"] = ("Выкл (60)", "Off (60)"),
            ["LfcTitle"] = ("LFC (Low Framerate Compensation)", "LFC (Low Framerate Compensation)"),
            ["LfcSub"] = ("Сглаживание при падении FPS ниже границы VRR", "Smooth frame pacing below the VRR floor"),
            ["VrrCheckLogon"] = ("Восстанавливать после перезагрузки", "Restore after reboot"),
            ["AutostartHint"] = ("Включает автозапуск ClawHub", "Enables ClawHub autostart"),

            ["SecRes"] = ("ДОПОЛНИТЕЛЬНЫЕ РАЗРЕШЕНИЯ 16:10", "CUSTOM 16:10 RESOLUTIONS"),
            ["TipRes"] = (
                "Добавляет разрешения 1600x1000 (1.20x) и 1536x960 (1.25x) с сохранением VRR 48..120 Гц и перезапускает видеодрайвер.",
                "Adds 1600x1000 (1.20x) and 1536x960 (1.25x) modes while keeping 48..120 Hz VRR, then restarts the graphics driver."),
            ["BtnResInstall"] = ("Установить", "Install"),
            ["BtnResRemove"] = ("Удалить", "Remove"),

            ["SecColor"] = ("ЦВЕТОВОЙ ПРОФИЛЬ 6500K", "6500K COLOR PROFILE"),
            ["ColorTitle"] = ("Калиброванный цветовой профиль", "Calibrated color profile"),
            ["ColorSub"] = ("Точка белого 6500K вместо ~7850K", "6500K white point instead of ~7850K"),
            ["BtnColorApply"] = ("Установить", "Install"),
            ["BtnColorRemove"] = ("Удалить", "Remove"),

            ["SecRotate"] = ("АВТОПОВОРОТ ЭКРАНА", "SCREEN AUTO-ROTATE"),
            ["TipRotate"] = (
                "1. Включите «Автоповорот экрана» в ClawHub. Если Windows запросит разрешение, подтвердите его.\n\n" +
                "2. Откройте быстрые настройки Windows. Если панель задач видна, коснитесь области со значками Wi-Fi, звука и батареи. Если её скрыла игра или полноэкранное приложение, проведите пальцем от края внутрь экрана там, где обычно находятся эти значки.\n\n" +
                "3. Найдите «Блокировка поворота». Выключите её, чтобы экран поворачивался по датчику, или включите, чтобы зафиксировать текущую ориентацию.\n\n" +
                "Если плитки нет, проверьте «Параметры → Система → Дисплей → Масштаб и макет». Если переключателя там тоже нет после первого включения, перезапустите Windows и проверьте ещё раз.",
                "1. Turn on Screen auto-rotate in ClawHub. If Windows asks for permission, confirm it.\n\n" +
                "2. Open Windows Quick Settings. If the taskbar is visible, tap the Wi-Fi, sound, and battery area. If a game or full-screen app is covering it, swipe inward from the screen edge where those icons usually appear.\n\n" +
                "3. Find Rotation lock. Turn it off to let the sensor rotate the screen, or turn it on to keep the current orientation.\n\n" +
                "If the tile is missing, check Settings → System → Display → Scale & layout. If the switch is also missing after first-time setup, restart Windows and check again."),
            ["RotateTitle"] = ("Автоповорот экрана", "Screen auto-rotate"),

            // Tab 1: Sleep & Power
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

            ["SecWakeLog"] = ("ПОСЛЕДНИЙ СОН", "LAST SLEEP"),
            ["TipLastSleep"] = (
                "Последний сон — сколько времени прошло от входа в режим ожидания до полного пробуждения. Если Windows разбила этот период на несколько записей и журнал подтверждает, что ожидание продолжилось, ClawHub объединяет их.\n\n" +
                "Аппаратный сон (DRIPS) — суммарное время в глубоком энергосберегающем режиме. Процент в скобках показывает его долю от всего периода ожидания.\n\n" +
                "Переходы DRIPS — сколько переходов в глубокий энергосберегающий режим зарегистрировала Windows. Они могут происходить при погашенном экране.\n\n" +
                "Сессии Windows — сколько записей ClawHub объединил в один период. Счётчик появляется, если записей две или больше.",
                "Last sleep — the time from entering standby to fully waking up. When Windows splits this period into multiple records and the log confirms that standby continued, ClawHub combines them.\n\n" +
                "Hardware sleep (DRIPS) — total time in the deepest low-power state. The percentage shows its share of the entire standby period.\n\n" +
                "DRIPS transitions — the number of entries into the deepest low-power state recorded by Windows. They can occur with the screen off.\n\n" +
                "Windows sessions — the number of records ClawHub combined into one period. The count appears when two or more records were combined."),
            ["NoSleepLog"] = ("Нет данных о последнем сне.", "No recent sleep session data."),

            ["SecPowerBtn"] = ("КНОПКА ПИТАНИЯ И ЗАЩИТА", "POWER BUTTON & PROTECTION"),
            ["PowerBtnAction"] = ("Действие кнопки питания", "Power button action"),
            ["BtnSleep"] = ("Сон", "Sleep"),
            ["BtnHib"] = ("Гибернация", "Hibernate"),
            ["StandbyNet"] = ("Сеть во сне", "Network in standby"),
            ["TipStandbyNet"] = ("Разрешает сети работать во время сна. Если выключено, Wi-Fi отключается и не разряжает батарею.", "Allows network activity during sleep. Turn off to avoid background battery drain."),
            ["RtcWake"] = ("Пробуждение по таймерам", "Wake timers"),
            ["TipRtcWake"] = ("Разрешает задачам и обновлениям Windows будить консоль из сна по расписанию.", "Allows scheduled Windows tasks and updates to wake the device from sleep."),
            ["HybridSleep"] = ("Гибридный спящий режим", "Hybrid sleep"),
            ["TipHybridSleep"] = ("При переходе в сон дополнительно сохраняет состояние в файл на диске на случай разряда батареи.", "Also saves memory to disk when sleeping in case power is lost."),
            ["SleepCheckLogon"] = ("Восстанавливать после перезагрузки", "Restore after reboot"),
            ["TipSleepCheckLogon"] = ("При входе в Windows проверяет настройки сна и восстанавливает их, если система их сбросила.", "Verifies sleep settings at logon and restores them if Windows resets them."),
            ["EnableHib"] = ("Включить гибернацию Windows", "Enable Windows Hibernate"),
            ["HibDisabledHint"] = ("Гибернация отключена в Windows: включите её, чтобы задать таймер или действие кнопки питания.", "Hibernate is disabled in Windows: enable it to configure timers and power button action."),

            ["SecWakeSrc"] = ("Источники пробуждения", "Wake sources"),
            ["TipWakeSrc"] = ("Показывает устройства и задачи, которым разрешено будить консоль из сна. Кнопка «Отключить» забирает это право, а «Вернуть права» восстанавливает его для отключённых ранее.", "Lists devices and tasks allowed to wake the console from sleep. Disable revokes wake permission; Restore grants it back to previously disabled items."),
            ["BtnWakeDisable"] = ("Отключить", "Disable"),
            ["BtnWakeRestore"] = ("Вернуть права", "Restore"),
            ["BtnSleepReset"] = ("Сбросить схемы питания Windows", "Reset Windows power schemes"),
            ["SleepResetConfirm"] = (
                "Будут сброшены все схемы питания Windows к заводским настройкам (пользовательские схемы могут быть удалены), а проверка сна при входе в систему будет отключена.\n\nПродолжить?",
                "This will reset all Windows power schemes to factory defaults (custom plans may be deleted) and disable sleep restoration at logon.\n\nContinue?"),

            // Tab 2: Ambilight
            ["SecAmbState"] = ("ПОДСВЕТКА КОНТРОЛЛЕРА", "CONTROLLER BACKLIGHT"),
            ["AmbEnable"] = ("Включить динамическую подсветку", "Enable dynamic backlight"),
            ["AmbEnableSub"] = ("Захват цветов экрана и обновление подсветки стиков и кнопок в реальном времени", "Screen color capture and real-time stick and button backlighting"),
            ["AmbUntestedModel"] = ("Подсветка на вашей модели ещё не проверена. Некоторые режимы могут не работать.",
                "Lighting on your model has not been tested. Some modes may not work."),
            ["AmbLedWriteFailed"] = ("Не удалось управлять подсветкой контроллера", "Could not control the controller lighting"),
            ["AmbModeLabel"] = ("Режим подсветки", "Lighting mode"),
            ["ModeAmbient"] = ("Мягкий", "Ambient"),
            ["ModeVibrant"] = ("Яркий", "Vibrant"),
            ["ModeStatic"] = ("Свой цвет", "Static"),
            ["ModeButtons"] = ("Кнопки ABXY", "ABXY only"),
            ["ColorLeftStick"] = ("Левый стик", "Left stick"),
            ["ColorRightStick"] = ("Правый стик", "Right stick"),
            ["AmbButtonsOnly"] = ("Только кнопки", "Buttons only"),
            ["AmbButtonsOnlyTip"] = ("При выключении стики берут сохранённые цвета из режима «Свой цвет».",
                "When off, the sticks use their saved colors from Custom color mode."),
            ["ColorButtons"] = ("Кнопки ABXY", "ABXY buttons"),
            ["ColorPickerTitle"] = ("Цвет подсветки", "Lighting color"),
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
            ["SecInput"] = ("ВВОД И ВИБРООТКЛИК", "INPUT & HAPTICS"),
            ["HapticsTitle"] = ("Виброотклик экранной клавиатуры", "Touch keyboard haptics"),
            ["HapticsSub"] = ("Короткий тактильный отклик геймпада при нажатиях на сенсорной клавиатуре", "Short controller haptic feedback on touch keyboard taps"),
            ["HapticStrength"] = ("Сила импульса", "Pulse strength"),
            ["StrSoft"] = ("Мягкий", "Soft"),
            ["StrMed"] = ("Средний", "Medium"),
            ["StrStrong"] = ("Сильный", "Strong"),
            ["BtnTestPulse"] = ("Тест", "Test"),
            ["NavTitle"] = ("Навигация в Проводнике", "Explorer gamepad navigation"),
            ["NavSub"] = ("A: открыть, B: назад, Y: вверх, X: контекстное меню", "A: open, B: back, Y: up, X: context menu"),
            ["DesktopNavTitle"] = ("Управлять курсором на рабочем столе", "Desktop cursor navigation"),
            ["DesktopNavSub"] = ("Крестовина (D-Pad): выбор значков, A: открыть, B/X/Y: как в Проводнике", "D-Pad: move selection, A: open, B/X/Y: same as Explorer"),

            ["SecOpt"] = ("ОПТИМИЗАЦИЯ WINDOWS 11", "WINDOWS 11 OPTIMIZATION"),
            ["OptSub"] = ("Скрипт optimize-handheld рекомендуется запускать после крупных обновлений Windows 11.", "Run optimize-handheld after major Windows 11 updates."),
            ["BtnOptGh"] = ("Открыть последний релиз на GitHub", "Open the latest release on GitHub"),

            ["SecHub"] = ("ПРИЛОЖЕНИЕ CLAWHUB", "CLAWHUB APP"),
            ["AutostartTitle"] = ("Запускать ClawHub при входе в Windows", "Start ClawHub at Windows logon"),
            ["TrayCloseTitle"] = ("Сворачивать в трей при закрытии окна", "Minimize to tray on close"),
            ["TrayCloseSub"] = ("Меню в трее: Настройки и Выход", "Tray menu: Settings and Exit"),
            ["BtnSetupWizard"] = ("Мастер настройки", "Setup wizard"),
        };
    }
}
