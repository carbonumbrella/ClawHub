using System.Diagnostics;
using System.Windows;

namespace ClawHub
{
    public partial class MainWindow : Window
    {
        private bool _dark = true;

        public MainWindow()
        {
            InitializeComponent();
            RefreshDisplayStatus();
            RefreshSleepStatus();
        }

        private void RefreshDisplayStatus()
        {
            try
            {
                var snap = ArcSyncEngine.Query();
                string modeStr = snap.DetectedMode switch
                {
                    VrrMode.Full => "48..120 Гц (EXCELLENT)",
                    VrrMode.Stock => "60..120 Гц (Заводской)",
                    VrrMode.Off => "Выкл",
                    _ => "Неизвестно"
                };
                string lfcStr = snap.LfcEnabled ? "Вкл" : "Выкл";
                TxtVrrStatus.Text = $"Текущий режим: {modeStr} | LFC: {lfcStr} | Диапазон: {snap.ActiveMinHz:F0}..{snap.ActiveMaxHz:F0} Гц";
                Vrr48.IsChecked = snap.DetectedMode == VrrMode.Full;
                Vrr60.IsChecked = snap.DetectedMode == VrrMode.Stock;
                VrrOff.IsChecked = snap.DetectedMode == VrrMode.Off;
                ChkLfc.IsChecked = snap.LfcEnabled;
            }
            catch
            {
                TxtVrrStatus.Text = "Не удалось опросить драйвер Intel Graphics (ControlLib).";
                Vrr48.IsChecked = true;
            }

            TxtResStatus.Text = DisplayEngine.IsCustomResolutionInstalled()
                ? "Статус EDID_OVERRIDE: 1600x1000 и 1536x960 установлены"
                : "Статус EDID_OVERRIDE: не установлено (штатные разрешения)";
        }

        private void RefreshSleepStatus()
        {
            var snap = SleepEngine.Query();
            var detected = SleepEngine.DetectProfile(snap.Live);
            ProfPortable.IsChecked = detected == SleepProfile.Portable;
            ProfHibernate.IsChecked = detected == SleepProfile.HibernateOnly;
            ProfAlways.IsChecked = detected == SleepProfile.SleepEverywhere;
            ProfCustom.IsChecked = detected == SleepProfile.Custom;
            var hib = SleepEngine.IsHibernateEnabled() ? "включена" : "отключена";
            TxtSleepStatus.Text = $"Гибернация: {hib} | Батарея: сон {snap.Live.DcSleepSec / 60} м, гибернация {snap.Live.DcHibSec / 60} м";
            if (snap.LastSleep != null && snap.LastSleep.Available)
            {
                var pct = snap.LastSleep.SleepSec > 0 ? snap.LastSleep.HwDripsSec * 100.0 / snap.LastSleep.SleepSec : 0;
                TxtLastSleep.Text = $"Последний сон: HwDrips {pct:F1}%, переходов SoC: {snap.LastSleep.DripsTransitions}";
            }
        }

        private void ApplySleepProfile(SleepProfile profile)
        {
            var (ok, err) = SleepEngine.Apply(SleepEngine.Preset(profile));
            if (!ok) MessageBox.Show(err ?? "Ошибка", "ClawHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshSleepStatus();
        }

        private void BtnSleepPortable_Click(object sender, RoutedEventArgs e) => ApplySleepProfile(SleepProfile.Portable);
        private void BtnSleepHibernate_Click(object sender, RoutedEventArgs e) => ApplySleepProfile(SleepProfile.HibernateOnly);
        private void BtnSleepAlways_Click(object sender, RoutedEventArgs e) => ApplySleepProfile(SleepProfile.SleepEverywhere);

        private void BtnSleepRestore_Click(object sender, RoutedEventArgs e)
        {
            var psi = new ProcessStartInfo("powercfg.exe", "/restoredefaultschemes")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };
            try
            {
                using var p = Process.Start(psi);
                p?.WaitForExit(10000);
            }
            catch { }
            RefreshSleepStatus();
        }

        private void BtnTheme_Click(object sender, RoutedEventArgs e)
        {
            _dark = !_dark;
            Theme.Apply(Application.Current.Resources, !_dark);
        }

        private void BtnLang_Click(object sender, RoutedEventArgs e)
        {
            // Language switch hook
        }

        private void BtnOptimizeGitHub_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(new ProcessStartInfo("https://github.com/carbonumbrella/optimize-handheld") { UseShellExecute = true });
        }

        private void BtnVrrApply_Click(object sender, RoutedEventArgs e)
        {
            VrrMode mode = Vrr48.IsChecked == true ? VrrMode.Full : Vrr60.IsChecked == true ? VrrMode.Stock : VrrMode.Off;
            var (ok, msg, _) = ArcSyncEngine.Apply(mode, ChkLfc.IsChecked == true);
            ShowResult((ok, msg));
            RefreshDisplayStatus();
        }

        private void BtnVrrDefault_Click(object sender, RoutedEventArgs e)
        {
            var (ok, msg, _) = ArcSyncEngine.Apply(VrrMode.Stock, true);
            ShowResult((ok, msg));
            RefreshDisplayStatus();
        }

        private void BtnResInstall_Click(object sender, RoutedEventArgs e)
        {
            ShowResult(DisplayEngine.InstallCustomResolutions());
            RefreshDisplayStatus();
        }

        private void BtnResRemove_Click(object sender, RoutedEventArgs e)
        {
            ShowResult(DisplayEngine.RemoveCustomResolutions());
            RefreshDisplayStatus();
        }
        private void BtnColorApply_Click(object sender, RoutedEventArgs e) => ShowResult(DisplayEngine.ApplyColorProfile6500K());
        private void BtnColorRestore_Click(object sender, RoutedEventArgs e) => ShowResult(DisplayEngine.RestoreColorProfile());

        private void BtnAmbilightStart_Click(object sender, RoutedEventArgs e) => MessageBox.Show(AmbilightEngine.Start("Мягкий"), "ClawHub");
        private void BtnAmbilightStop_Click(object sender, RoutedEventArgs e) => MessageBox.Show(AmbilightEngine.StopAndRestore(), "ClawHub");

        private void BtnInputEnable_Click(object sender, RoutedEventArgs e) => MessageBox.Show(InputEngine.EnableAll(), "ClawHub");
        private void BtnInputDisable_Click(object sender, RoutedEventArgs e) => MessageBox.Show(InputEngine.DisableAll(), "ClawHub");

        private static void ShowResult((bool Ok, string Message) res)
        {
            MessageBox.Show(res.Message, "ClawHub", MessageBoxButton.OK, res.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        private void TitleBar_MouseDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (e.ChangedButton == System.Windows.Input.MouseButton.Left) DragMove();
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private void NavTab_Checked(object sender, RoutedEventArgs e)
        {
            if (sender is System.Windows.Controls.RadioButton rb && int.TryParse(rb.Tag?.ToString(), out int idx))
                SelectTab(idx);
        }

        public void SelectTab(int index)
        {
            if (Panel0 == null) return;
            Panel0.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            Panel1.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;
            Panel2.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
            Panel3.Visibility = index == 3 ? Visibility.Visible : Visibility.Collapsed;
            Panel4.Visibility = index == 4 ? Visibility.Visible : Visibility.Collapsed;

            if (index == 0 && NavTab0 != null) NavTab0.IsChecked = true;
            if (index == 1 && NavTab1 != null) NavTab1.IsChecked = true;
            if (index == 2 && NavTab2 != null) NavTab2.IsChecked = true;
            if (index == 3 && NavTab3 != null) NavTab3.IsChecked = true;
            if (index == 4 && NavTab4 != null) NavTab4.IsChecked = true;
        }

        public int TabCount => 5;
    }
}
