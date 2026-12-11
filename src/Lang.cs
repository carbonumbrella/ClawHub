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

        static readonly (string Ru, string En) SleepGuidance = (
            "ClawHub помогает сократить число пробуждений, ограничивая разрешённые источники пробуждения. Windows может выполнять фоновые задачи с погашенным экраном. Если портативка проснётся, может включиться вентилятор.\n\n" +
            "Портативку можно оставить в режиме сна на открытой поверхности, где вентиляционные отверстия свободны. Для переноски в закрытом кейсе безопаснее гибернация.",
            "ClawHub helps reduce wake-ups by limiting which sources can wake the device. Windows can run background tasks with the screen off. If the handheld wakes up, the fan may turn on.\n\n" +
            "You can leave the handheld in sleep mode on an open surface with its vents clear. Hibernate before carrying it in a closed case.");

        static readonly (string Ru, string En) HibernateMenuPath = (
            "Если кнопка питания настроена на сон, выберите «Пуск» → «Выключение» → «Гибернация».",
            "If the power button is set to Sleep, select Start → Power → Hibernate.");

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
            ["SecTimers"] = ("ТАЙМЕРЫ ПРОСТОЯ", "IDLE TIMERS"),
            ["SrcDc"] = ("От батареи", "On battery"),
            ["SrcAc"] = ("От сети", "Plugged in"),
            ["SleepAfter"] = ("Сон при простое", "Sleep after"),
            ["AdaptiveHelp"] = ("Windows следит за расходом батареи, пока устройство находится в режиме сна. Если расход достигнет указанного процента в течение выбранного периода, Windows может перевести устройство в гибернацию, чтобы сохранить заряд.\n\nНапример, при значении 5% за 12 часов переход может произойти раньше, если за это время будет израсходовано 5% батареи.\n\nНастройка действует при питании от батареи. Windows также может перевести устройство в гибернацию по другим причинам, например при низком заряде.\n\n«Вернуть исходные» восстанавливает значения, которые были установлены в текущей схеме питания до первого изменения этой настройки через ClawHub. Если сохранённых значений нет, кнопка недоступна.", "Windows monitors battery drain while the device sleeps. If drain reaches the selected percentage within the chosen interval, Windows may hibernate the device to preserve its charge.\n\nFor example, at 5% over 12 hours, hibernation may happen earlier if 5% is used before the interval ends.\n\nThis setting applies on battery. Windows may also hibernate for other reasons, such as low battery.\n\nRestore original returns the values in the current power plan to those before the first change through ClawHub. The button is unavailable if no values were saved."),
            ["AdaptiveTitle"] = ("Защита батареи во сне", "Battery protection during sleep"),
            ["AdaptivePercentLabel"] = ("% за", "% in"),
            ["AdaptiveHoursLabel"] = ("ч", "h"),
            ["AdaptiveApply"] = ("Применить", "Apply"),
            ["AdaptiveRestore"] = ("Вернуть исходные", "Restore original"),
            ["AdaptiveUnavailable"] = ("Настройки недоступны. Проверьте доступ к схеме питания и файлу резервной копии.", "Settings unavailable. Check access to the power plan and backup file."),
            ["AdaptiveChanged"] = ("Схема питания или её значения изменились. Проверьте обновлённые настройки.", "Power settings changed. Review the updated values."),
            ["AdaptiveMissing"] = ("Исходные значения для этой схемы не сохранены.", "No original values saved for this plan."),
            ["AdaptiveRange"] = ("Выберите от 1 до 100% и от 1 до 24 часов.", "Choose 1 to 100% and 1 to 24 hours."),
            ["AdaptiveFailed"] = ("Изменения не применены. Прежние значения сохранены.", "Changes failed. Previous values are intact."),
            ["AdaptiveRollback"] = ("Не удалось подтвердить возврат прежних значений. Проверьте схему питания.", "Could not verify rollback. Check your power plan."),
            ["HibBudget"] = ("превышен допустимый расход батареи во сне", "standby battery budget exceeded"),
            ["HibTimerReason"] = ("истёк таймер гибернации", "hibernation timer expired"),
            ["HibBattery"] = ("по сигналу батареи", "battery event"),
            ["HibApi"] = ("по запросу приложения", "application request"),
            ["HibButton"] = ("кнопка питания или крышка", "button or lid"),
            ["HibUnknown"] = ("причина не определена", "unknown reason"),
            ["HibTransition"] = ("Переход в гибернацию в {0:HH:mm} ({1}).", "Hibernated at {0:HH:mm} ({1})."),
            ["HibDuration"] = ("В гибернации {0}", "Hibernation time {0}"),
            ["HibCharge"] = ("Заряд за время сна {0:F1}% → {1:F1}%", "Charge during sleep {0:F1}% → {1:F1}%"),
            ["HibAfter"] = ("Гибернация после сна", "Hibernate after"),
            ["TipHibernate"] = (
                "Таймер гибернации начинает отсчёт после засыпания.\n\n" + SleepGuidance.Ru + " " + HibernateMenuPath.Ru,
                "The hibernation timer starts when the device goes to sleep.\n\n" + SleepGuidance.En + " " + HibernateMenuPath.En),
            ["Off"] = ("Выкл", "Off"),
            ["M5"] = ("5 м", "5m"),
            ["M10"] = ("10 м", "10m"),
            ["M30"] = ("30 м", "30m"),
            ["H1"] = ("1 ч", "1h"),
            ["H2"] = ("2 ч", "2h"),
            ["H3"] = ("3 ч", "3h"),

            ["SecWakeLog"] = ("ПОСЛЕДНИЙ СОН", "LAST SLEEP"),
            ["TipLastSleep"] = (
                "Последний сон длится от входа в режим ожидания до полного пробуждения. ClawHub объединяет связанные сессии Windows и показывает их число.\n\n" +
                "Аппаратный сон (DRIPS) показывает, сколько времени устройство провело в глубоком энергосберегающем режиме и какую долю сна это заняло.\n\n" +
                "«Что мешало сну?» показывает время вне глубокого сна, расход заряда и активные компоненты, если Windows записала эти данные. Компоненты могут работать одновременно, поэтому их время нельзя складывать.",
                "Last sleep covers the time from entering standby to fully waking up. ClawHub combines linked Windows sessions and shows their count.\n\n" +
                "Hardware sleep (DRIPS) shows how long the device spent in its deepest power-saving state and what share of sleep that represents.\n\n" +
                "What interrupted sleep? shows time outside deep sleep, battery use, and active components when Windows recorded those details. Components can be active at the same time, so their times should be read individually."),
            ["NoSleepLog"] = ("Нет данных о последнем сне.", "No recent sleep session data."),
            ["SleepDripsCount"] = ("Входы в глубокий режим ({0} за последний сон) возможны и при погашенном экране.",
                "Deep sleep entries ({0} during the last sleep) can occur with the screen off."),
            ["SleepStudyButton"] = ("Что мешало сну?", "What interrupted sleep?"),
            ["SleepStudyTitle"] = ("Активность во время сна", "Activity during sleep"),
            ["SleepStudyPeriod"] = ("Сон с {0} до {1}", "Sleep period {0} to {1}"),
            ["SleepStudyOutside"] = ("Вне глубокого сна суммарно {0}.", "Total time outside deep sleep: {0}."),
            ["SleepStudyBattery"] = ("Расход заряда {0}% ({1} мВт·ч).", "Battery used: {0}% ({1} mWh)."),
            ["SleepStudyActive"] = ("Активные компоненты по данным Windows", "Components Windows recorded as active"),
            ["SleepStudyItem"] = ("• {0} · {1}", "• {0} · {1}"),
            ["SleepStudyDetail"] = ("  В том числе {0} · {1}", "  Including {0} · {1}"),
            ["SleepStudyPartial"] = ("Windows записала подробности только для части этого сна.", "Windows recorded details for only part of this sleep."),
            ["SleepStudyNoDetails"] = ("Windows не записала, какие компоненты были активны во время этого сна.", "Windows did not record which components were active during this sleep."),
            ["SleepStudyCancelled"] = ("Для отчёта Windows нужны права администратора. Запрос был отменён.", "Windows requires administrator permission for the report. The request was cancelled."),
            ["SleepStudyTimedOut"] = ("Windows не закончила формировать отчёт вовремя. Попробуйте ещё раз.", "Windows did not finish generating the report in time. Try again."),
            ["SleepStudyFailed"] = ("Не удалось получить отчёт о сне от Windows.", "Could not get the sleep report from Windows."),
            ["SleepStudyPcie"] = ("Порт PCI Express", "PCI Express port"),
            ["SleepStudyNvme"] = ("контроллер SSD (NVMe)", "SSD controller (NVMe)"),
            ["SleepStudyPowerPhase"] = ("Фаза энергосбережения Windows", "Windows low-power phase"),
            ["SleepStudySensors"] = ("Датчики Intel", "Intel sensors"),
            ["LessThanTenthSecond"] = ("менее 0,1 с", "less than 0.1s"),

            ["SecPowerBtn"] = ("КНОПКА ПИТАНИЯ И ЗАЩИТА", "POWER BUTTON & PROTECTION"),
            ["PowerBtnAction"] = ("Действие кнопки питания", "Power button action"),
            ["SleepWelcomeTitle"] = ("Сон и гибернация", "Sleep and hibernation"),
            ["SleepWelcomeMessage"] = (
                SleepGuidance.Ru + " Если пункт добавлен, выберите «Пуск» → «Выключение» → «Гибернация».",
                SleepGuidance.En + " If the menu item is available, select Start → Power → Hibernate."),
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
            ["EnableHib"] = ("Включить гибернацию", "Enable hibernation"),
            ["HibDisabledHint"] = ("Включите гибернацию, чтобы настроить таймер, назначить её на кнопку питания или добавить в меню «Пуск».",
                "Enable hibernation to set a timer, assign it to the power button, or add it to the Start menu."),
            ["HibernateEnableTitle"] = ("Включить гибернацию?", "Enable hibernation?"),
            ["HibernateEnableConfirm"] = (
                "Windows создаст или увеличит файл гибернации. Файл занимает место на диске, пока гибернация включена.\n{0}\n\n" +
                "{1}\n\nПосле включения можно настроить таймер, назначить гибернацию на кнопку питания или добавить её в меню «Пуск».",
                "Windows will create or enlarge the hibernation file. The file uses disk space while hibernation is enabled.\n{0}\n\n" +
                "{1}\n\nOnce enabled, you can set a timer, assign hibernation to the power button, or add it to the Start menu."),
            ["HibernateDiskFree"] = ("На системном диске ({0}) свободно {1:0.0} ГБ.", "Free space on the system drive ({0}) is {1:0.0} GB."),
            ["HibernateDiskUnknown"] = ("Не удалось определить свободное место на системном диске.", "Could not determine the free space on the system drive."),
            ["HibernateUseHint"] = SleepGuidance,
            ["HibernateMenuHint"] = ("Добавьте «Гибернацию» в меню питания Windows для ручного перехода.",
                "Add Hibernate to the Windows power menu to use it manually."),
            ["ShowHibernateMenu"] = ("Добавить в меню «Пуск»", "Add to the Start menu"),
            ["HibernateMenuTitle"] = ("Добавить «Гибернацию» в меню «Пуск»?", "Add Hibernate to the Start menu?"),
            ["HibernateMenuConfirm"] = HibernateMenuPath,
            ["HibernateMenuAccept"] = ("Добавить пункт", "Add menu item"),
            ["HibernateMenuBlocked"] = ("Политика Windows скрывает «Гибернацию» в меню «Пуск».",
                "Windows policy hides Hibernate from the Start menu."),
            ["HibernateSetupFailed"] = ("Windows не смогла включить гибернацию. Проверьте свободное место на системном диске.",
                "Windows could not enable hibernation. Check the free space on the system drive."),
            ["HibernateMenuFailed"] = ("Windows не смогла добавить «Гибернацию» в меню питания.",
                "Windows could not add Hibernate to the power menu."),

            ["SecWakeSrc"] = ("ИСТОЧНИКИ ПРОБУЖДЕНИЯ", "WAKE SOURCES"),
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
