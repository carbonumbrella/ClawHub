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
            ["DialogSuccess"] = ("Готово", "Done"),
            ["DialogError"] = ("Не удалось выполнить", "Operation failed"),
            ["DialogResetTitle"] = ("Сброс схем питания", "Reset power plans"),
            ["DialogCancel"] = ("Отмена", "Cancel"),
            ["DialogReset"] = ("Сбросить", "Reset"),
            ["DialogOk"] = ("ОК", "OK"),
            ["DialogGotIt"] = ("Понятно", "Got it"),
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
            ["ResNothingToRemove"] = ("Дополнительные разрешения ClawHub на текущем дисплее не найдены.", "ClawHub custom resolutions were not found on the current display."),
            ["ResDisplayChanged"] = ("Параметры дисплея изменились до начала операции. Повторите попытку.", "The display settings changed before the operation started. Try again."),
            ["ResEdidAccessFailed"] = ("Не удалось прочитать или сохранить параметры дисплея.", "Could not read or save the display settings."),
            ["ResVerifyFailed"] = ("Не удалось подтвердить изменения в параметрах дисплея.", "Could not verify the changes to the display settings."),
            ["ResUacCancelled"] = ("Операция отменена в запросе прав администратора.", "The administrator prompt was cancelled."),
            ["ColorMissing"] = ("Не найден встроенный цветовой профиль.", "Embedded color profile not found."),
            ["ColorApplyOk"] = ("Калиброванный профиль 6500 K установлен и выбран по умолчанию.", "The calibrated 6500 K profile is installed and set as the display default."),
            ["ColorRemoveOk"] = ("Калиброванный профиль 6500K удален.", "Calibrated 6500K color profile removed."),
            ["UacFail"] = ("Не удалось запустить операцию с правами администратора.", "Failed to start elevated operation."),
            ["TimeoutErr"] = ("Превышено время ожидания операции.", "Operation timed out."),
            ["ExitCodeErr"] = ("Ошибка выполнения (код {0}).", "Execution error (code {0})."),

            // Tab 0: Display & VRR
            ["SecVrr"] = ("INTEL ARC SYNC (VRR) И LFC", "INTEL ARC SYNC (VRR) & LFC"),
            ["TipVrr"] = (
                "Режим «Полный» использует весь диапазон VRR, который поддерживает экран. «Сток» включает профиль совместимости Intel. Активный диапазон ClawHub считывает из драйвера.\n\n" +
                "Ступенька у нижней границы VRR. У Intel Arc движение может дёргаться даже при стабильной частоте кадров. Например, при диапазоне 60–120 Гц это заметно около 60 FPS, а при 72–144 Гц — около 72 FPS. Если в режиме «Полный» эта частота кадров попадает внутрь расширенного диапазона, экран напрямую подстраивается под кадры игры. Это помогает убрать рывки и сделать движение плавнее.\n\n" +
                "LFC повторяет кадры, когда FPS падает ниже нижней границы VRR. В некоторых играх, например Forza Horizon 6, отключение LFC может сделать движение на экране плавнее даже при частоте около 40 FPS.\n\n" +
                "Режимы «Выкл.» отключают VRR и задают фиксированную частоту. Вторая кнопка предлагает половину максимальной частоты или 60 Гц, если такой режим доступен в Windows. Эти режимы полезны при FPS выше диапазона VRR или при вертикальной синхронизации (VSync) с лимитом FPS.\n\n" +
                "Для равномерного вывода с VSync выберите лимит, который игра стабильно держит и на который частота экрана делится без остатка. Тогда каждый кадр остаётся на экране одинаковое число обновлений.",
                "Full uses the entire VRR range supported by the display. Stock enables Intel's compatibility profile. ClawHub reads the active range from the driver.\n\n" +
                "Stutter near the lower limit of VRR. Intel Arc can stutter even at a steady frame rate. For example, this can happen around 60 FPS with a 60–120 Hz range or around 72 FPS with a 72–144 Hz range. If Full brings that frame rate within the wider VRR range, the display can sync directly with the game's frames. This can reduce stutter and make motion smoother.\n\n" +
                "LFC repeats frames when FPS drops below the lower limit of VRR. In some games, such as Forza Horizon 6, turning off LFC can make motion look smoother even at around 40 FPS.\n\n" +
                "Off modes disable VRR and set a fixed refresh rate. The second button offers half the maximum refresh rate or 60 Hz, depending on which modes Windows supports. These modes are useful above the VRR range or when using vertical sync (VSync) with a frame rate cap.\n\n" +
                "For even frame pacing with VSync, choose a cap the game can maintain and that divides evenly into the refresh rate. Each frame then stays on screen for the same number of refreshes."),
            ["VrrVSyncLimits"] = ("При {0} Гц подойдут {1} FPS.", "At {0} Hz, use {1} FPS."),
            ["VrrFull"] = ("Полный", "Full"),
            ["VrrStock"] = ("Сток", "Stock"),
            ["VrrOff"] = ("Выкл", "Off"),
            ["VrrRefreshModesChanged"] = ("Доступные частоты экрана изменились. Выберите режим ещё раз.",
                "The available refresh rates changed. Select a mode again."),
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
            ["SrcDc"] = ("От батареи", "On battery"),
            ["SrcAc"] = ("От сети", "Plugged in"),
            ["HibernateModeTitle"] = ("Гибернация", "Hibernation"),
            ["HibernateModeSection"] = ("ГИБЕРНАЦИЯ", "HIBERNATION"),
            ["HibernateModeApply"] = ("Настроить прямую гибернацию", "Set up direct hibernation"),
            ["HibernateModeRestore"] = ("Вернуть прежние настройки", "Restore previous settings"),
            ["RestoreWindowsPower"] = ("Восстановить стандартные настройки питания Windows", "Restore Windows power defaults"),
            ["RestoreWindowsPowerAccept"] = ("Восстановить", "Restore"),
            ["RestoreWindowsPowerConfirm"] = ("В текущей схеме будут восстановлены стандартные действия кнопок, таймер дисплея и параметры сна и гибернации. Это может снова включить обычный сон. Таймер прямой гибернации ClawHub будет выключен. Другие схемы питания останутся на месте.", "Restore the Windows defaults for the power buttons, display timeout, and sleep and hibernation settings in the active plan. This may turn ordinary sleep back on. ClawHub's direct idle-hibernation timer will be turned off. Other power plans will be kept."),
            ["RestoreWindowsPowerFailed"] = ("Не удалось восстановить стандартные настройки питания Windows.", "Could not restore the Windows power defaults."),
            ["RestoreWindowsPowerRollbackFailed"] = ("Сброс не завершён, и не удалось вернуть все прежние значения. Проверьте параметры питания Windows.", "The reset did not finish, and some prior values could not be restored. Check the Windows power settings."),
            ["HibernateModeAccept"] = ("Применить режим", "Apply mode"),
            ["HibernateModeOff"] = ("Настройте кнопку питания на гибернацию, чтобы можно было убрать Claw в кейс и позже продолжить с того же места.", "Set the power button to hibernate so you can put your Claw away and later continue where you left off."),
            ["HibernateModeOn"] = ("Кнопка питания и меню «Пуск» переводят Claw сразу в гибернацию. Автоматический сон выключен. Таймер дисплея сохранён.", "The power button and Start menu go straight to hibernation. Automatic sleep is off. The display timeout is preserved."),
            ["HibernateModeConfiguredInWindows"] = ("Гибернация уже настроена в Windows. Она доступна по кнопке питания и в меню «Пуск». Автоматический сон выключен.", "Hibernation is already set up in Windows. Use the power button or the Start menu. Automatic sleep is off."),
            ["HibernateModeStatusUnavailable"] = ("Не удалось прочитать настройки питания Windows.", "Could not read the Windows power settings."),
            ["DisplayIdleTimer"] = ("Выключать экран через", "Turn off display after"),
            ["DirectHibernateIdleTimer"] = ("Гибернация при бездействии", "Hibernate when idle"),
            ["DirectHibernateTimerHint"] = ("Переход сразу в гибернацию. Таймер работает, пока ClawHub запущен, в том числе в трее.", "Enters hibernation directly. This timer works while ClawHub is running, including in the tray."),
            ["DirectHibernateTimerBlocked"] = ("Для прямой гибернации по таймеру включите полную гибернацию и отключите автоматический сон для выбранного питания.", "To hibernate directly on a timer, enable full hibernation and turn off automatic sleep for the selected power source."),
            ["HibernateTimersReadFailed"] = ("Не удалось прочитать таймеры питания Windows.", "Could not read the Windows power timers."),
            ["HibernateTimersChanged"] = ("Схема питания или таймер экрана изменились. Проверьте текущие значения и повторите.", "The power plan or display timeout changed. Review the current values and try again."),
            ["HibernateTimersWriteFailed"] = ("Windows не подтвердила изменение таймера экрана.", "Windows did not confirm the display timeout change."),
            ["HibernateTimersRollbackFailed"] = ("Не удалось вернуть прежний таймер экрана. Проверьте текущее значение.", "Could not restore the previous display timeout. Check the current value."),
            ["HibernateTimerCurrentValue"] = ("Текущее значение: {0}", "Current value: {0}"),
            ["TimerOneMinute"] = ("1 м", "1 m"),
            ["TimerThreeMinutes"] = ("3 м", "3 m"),
            ["TimerFifteenMinutes"] = ("15 м", "15 m"),
            ["HibernateModeOther"] = ("Выбрана другая схема питания. Режим гибернации был настроен для прежней схемы.", "A different power plan is active. Hibernation mode was set up for the previous plan."),
            ["HibernateModeChanged"] = ("Сохранены прежние настройки, но текущая схема отличается от режима гибернации. Можно восстановить значения, изменённые ClawHub.", "The previous settings are saved, but the system no longer matches hibernation mode. You can restore values changed by ClawHub."),
            ["HibernateModeConfirm"] = ("ClawHub включит полную гибернацию при необходимости, назначит её кнопкам питания и сна и добавит пункт «Гибернация» в меню «Пуск». Автоматический сон по бездействию будет отключён, таймер дисплея сохранится. Пункт «Сон» будет скрыт, если это разрешено настройками Windows.\n\nДля полной гибернации Windows может создать или увеличить файл на системном диске. {0}", "ClawHub will enable full hibernation if needed, assign it to the power and sleep buttons, and show Hibernate in Start. Idle sleep will be disabled and the display timeout will be preserved. Sleep will be hidden if Windows settings allow it.\n\nWindows may create or enlarge a hibernation file on the system drive. {0}"),
            ["HibernateModeRestoreConfirm"] = ("ClawHub вернёт прежние значения, которые изменил этот режим. Другие настройки схемы и дисплея сохранятся.", "ClawHub will restore the previous values changed by this mode. Other power plan and display settings will be preserved."),
            ["HibernateModeRecoveryNeeded"] = ("Не удалось завершить операцию. Резервная копия сохранена. Повторите через «Вернуть прежние настройки».", "The operation could not finish. The backup is intact. Retry with Restore previous settings."),
            ["HibernateModeFailed"] = ("Не удалось применить режим гибернации.", "Could not apply hibernation mode."),
            ["Off"] = ("Выкл", "Off"),
            ["M5"] = ("5 м", "5m"),
            ["M10"] = ("10 м", "10m"),
            ["M30"] = ("30 м", "30m"),
            ["H1"] = ("1 ч", "1h"),
            ["H2"] = ("2 ч", "2h"),
            ["H3"] = ("3 ч", "3h"),

            ["LessThanTenthSecond"] = ("менее 0,1 с", "less than 0.1s"),

            ["HibernateDiskFree"] = ("На системном диске ({0}) свободно {1:0.0} ГБ.", "Free space on the system drive ({0}) is {1:0.0} GB."),
            ["HibernateDiskUnknown"] = ("Не удалось определить свободное место на системном диске.", "Could not determine the free space on the system drive."),
            ["HibernateMenuBlocked"] = ("Политика Windows скрывает «Гибернацию» в меню «Пуск».",
                "Windows policy hides Hibernate from the Start menu."),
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
