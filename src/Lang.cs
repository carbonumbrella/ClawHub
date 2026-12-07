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
            ["CloseTip"] = ("Закрыть", "Close"),
            ["SecProfile"] = ("ПРОФИЛЬ СНА", "SLEEP PROFILE"),
            ["TipProfile"] = (
                "Быстрое переключение готовых наборов. Портативный: от сети автосон и гибернация отключены, от батареи сон через 10 мин и гибернация через 3 ч, кнопка питания переводит в сон, сеть во сне и таймеры отключены. Гибернация: кнопка и таймер на батарее уводят сразу в гибернацию без сна. Сон везде: автосон через 10 мин и гибернация через 30 мин в обоих режимах.",
                "Quick switching between presets. Portable: AC auto sleep and hibernate off, DC sleep after 10 min and hibernate after 3 h, power button sleeps, standby network and wake timers off. Hibernate: power button and battery idle go directly to hibernate. Always Sleep: 10 min sleep and 30 min hibernate on both AC and battery."),
            ["ProfPortable"] = ("Портативный", "Portable"),
            ["ProfHibernate"] = ("Гибернация", "Hibernate"),
            ["ProfSleepAll"] = ("Сон везде", "Always Sleep"),
            ["ProfCustom"] = ("Свой", "Custom"),

            ["SecTimers"] = ("ТАЙМЕРЫ АВТОПЕРЕХОДА", "IDLE TIMERS"),
            ["TipTimers"] = (
                "Настраивают автоматический переход в сон и гибернацию отдельно для работы от батареи и от сети. Отключенная сеть и таймеры не дают консоли просыпаться в чехле, а гибернация полностью обесточивает устройство.",
                "Configures automatic sleep and hibernation timeouts separately for battery and AC power. Disconnected standby and disabled wake timers keep the handheld asleep in a case before hibernation powers it off."),
            ["SrcDc"] = ("От батареи", "On Battery"),
            ["SrcAc"] = ("От сети", "On AC"),
            ["SleepAfter"] = ("Автосон", "Auto sleep"),
            ["HibAfter"] = ("Гибернация после сна", "Hibernate after sleep"),
            ["Off"] = ("Выкл", "Off"),
            ["M5"] = ("5 м", "5m"),
            ["M10"] = ("10 м", "10m"),
            ["M30"] = ("30 м", "30m"),
            ["H1"] = ("1 ч", "1h"),
            ["H2"] = ("2 ч", "2h"),
            ["H3"] = ("3 ч", "3h"),

            ["SecProtection"] = ("ЗАЩИТА И ПРИЛОЖЕНИЕ", "PROTECTION & APP"),
            ["BtnTitle"] = ("Кнопка питания", "Power button"),
            ["TipBtn"] = (
                "Действие при коротком нажатии физической кнопки питания: Сон (Modern Standby) или мгновенная Гибернация.",
                "Action on short press of the physical power button: Sleep (Modern Standby) or immediate Hibernate."),
            ["BtnSleep"] = ("Сон", "Sleep"),
            ["BtnHib"] = ("Гибернация", "Hibernate"),

            ["NetTitle"] = ("Сеть во сне", "Network in standby"),
            ["TipNet"] = (
                "Управляет параметром CONNECTIVITYINSTANDBY. Когда выключено (рекомендуется), Windows переводит Modern Standby в автономный режим и не будит Wi-Fi в чехле для фоновых проверок.",
                "Controls CONNECTIVITYINSTANDBY. When off (recommended), Windows enters Disconnected Standby and does not wake Wi-Fi in a case for background activity."),

            ["RtcTitle"] = ("Таймеры пробуждения", "Wake timers"),
            ["TipRtc"] = (
                "Управляет параметром RTCWAKE. Когда выключено (рекомендуется), запланированные задания Windows и приложений не могут будить устройство по таймеру.",
                "Controls RTCWAKE. When off (recommended), Windows and app scheduled tasks cannot wake the device with timers."),

            ["HybTitle"] = ("Гибридный сон", "Hybrid sleep"),
            ["TipHyb"] = (
                "Управляет параметром HYBRIDSLEEP. На устройствах Modern Standby (без S3) его включение перенаправляет программные вызовы сна сразу в гибернацию, поэтому его лучше держать выключенным.",
                "Controls HYBRIDSLEEP. On Modern Standby systems (no S3), enabling it routes software suspend calls straight to Hibernate, so keep it off."),

            ["AutostartTitle"] = ("Проверять при входе в Windows", "Check on Windows logon"),
            ["TipAutostart"] = (
                "Создает задачу планировщика без прав администратора (--check). При запуске Windows тихо восстанавливает сбитые параметры схемы питания, а если появились новые устройства или задачи с правом пробуждения, открывает окно и предлагает отключить их.",
                "Creates a standard logon task (--check, no admin required). At startup it silently restores drifted power settings and opens the window to offer disabling any new wake-armed devices or WakeToRun tasks."),
            ["AutostartSub"] = (
                "Восстанавливает настройки и следит за новыми источниками пробуждения",
                "Restores settings and watches for new wake sources"),

            ["LangTitle"] = ("Язык", "Language"),
            ["TipLang"] = (
                "Авто выбирает язык Windows (русский для русской системы, английский для остальных).",
                "Auto follows the Windows display language (Russian on Russian Windows, English otherwise)."),
            ["LangAuto"] = ("Авто", "Auto"),

            ["WakeAlertTitle"] = ("Обнаружены источники пробуждения", "Wake sources detected"),
            ["DisableWake"] = ("Отключить (UAC)", "Disable (UAC)"),
            ["IgnoreWake"] = ("Скрыть", "Ignore"),
            ["ExportPs1"] = ("Экспорт .ps1", "Export .ps1"),
            ["Refresh"] = ("Обновить", "Refresh"),

            ["DescPortable"] = (
                "От сети сон и гибернация отключены. От батареи: сон через 10 мин, гибернация через 3 ч. Кнопка: Сон.",
                "On AC: sleep and hibernate disabled. On battery: sleep after 10 min, hibernate after 3 h. Button: Sleep."),
            ["DescHibernate"] = (
                "Кнопка и простой от батареи (10 мин) уводят сразу в гибернацию без Modern Standby.",
                "Power button and battery idle (10 min) go straight to Hibernate without Modern Standby."),
            ["DescSleepAll"] = (
                "Сон через 10 мин и гибернация через 30 мин как от сети, так и от батареи. Кнопка: Сон.",
                "Sleep after 10 min and hibernate after 30 min on both AC and battery. Button: Sleep."),
            ["DescCustom"] = (
                "Пользовательская комбинация таймеров или флагов защиты.",
                "Custom combination of timers or protection flags."),

            ["SecWakeLog"] = ("ЖУРНАЛ ПРОБУЖДЕНИЙ", "WAKE LOG"),
            ["TipWakeLog"] = (
                "Данные последних событий Kernel-Power 507 и Power-Troubleshooter 1. Пробуждения SoC во сне (DRIPS): краткие выходы процессора из глубокого сна внутри Modern Standby. Ниже отдельно показываются настоящие пробуждения системы по таймерам или устройствам за последние 24 часа с именем приложения, процесса или устройства.",
                "Data from Kernel-Power 507 and Power-Troubleshooter 1. SoC wakeups (DRIPS): brief CPU exits from deep sleep inside Modern Standby. Below it lists any real OS wakeups caused by timers or devices in the last 24 hours with the app, process, or device name."),
            ["WakeLogSummaryFmt"] = ("Сон ({0}): {1} · HwDrips {2}% · SoC: {3} (активность {4:0.0} с)", "Sleep ({0}): {1} · HwDrips {2}% · SoC: {3} (active {4:0.0} s)"),
            ["WakeLogClean"] = ("Пробуждений по таймерам и устройствам за 24ч: 0", "Timer and device wakeups (24h): 0"),
            ["WakeLogAlertHdrFmt"] = ("Пробуждения по таймерам и устройствам за 24ч: {0}", "Timer and device wakeups (24h): {0}"),
            ["WakeKindTimer"] = ("Таймер", "Timer"),
            ["WakeKindDevice"] = ("Устройство", "Device"),

            ["TaskDesc"] = ("Проверка настроек сна и таймеров пробуждения ClawSleep", "ClawSleep sleep policy and wake timer check"),
            ["HdrAc"] = ("Сеть", "AC"),
            ["HdrDc"] = ("Батарея", "Battery"),
            ["LastSleepFmt"] = ("Последний сон: {0}, HwDrips {1}%", "Last sleep: {0}, HwDrips {1}%"),
            ["NoSleepLog"] = ("Журнал сна Kernel-Power 507 пуст", "No Kernel-Power 507 sleep records yet"),
            ["Saved"] = ("Настройки применены", "Settings applied"),
            ["Exported"] = ("Скрипт сохранен: {0}", "Exported: {0}"),
            ["WakeDisabled"] = ("Источники пробуждения отключены", "Wake sources disabled"),
            ["WakeIgnored"] = ("Список скрыт до появления новых источников", "Current sources hidden until new ones appear"),
            ["DevPrefix"] = ("Устройство", "Device"),
            ["TaskPrefix"] = ("Задача", "Task"),
            ["PreviewHeader"] = ("Сеть · 71% · Портативный", "AC · 71% · Portable"),
            ["PreviewFooter"] = ("Последний сон: 10м 57с, HwDrips 96%", "Last sleep: 10m 57s, HwDrips 96%")
        };
    }
}

