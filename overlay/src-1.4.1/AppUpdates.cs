using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace DFOverlay
{
    internal sealed partial class OverlayWindow
    {
        static readonly Version CurrentBuild = Assembly.GetExecutingAssembly().GetName().Version;
        const string ReleasesPage = "https://github.com/vladislavkalendzan2-create/delta-force/releases/latest";
        Border releaseBanner;
        TextBlock releaseText, releaseStatus;
        Button installRelease, checkRelease;
        DispatcherTimer releaseTimer;
        ReleaseUpdate availableRelease;
        Version notifiedVersion;
        bool checkingRelease, installingRelease;
        string lastReleaseStatus = "";

        void AddUpdateBanner()
        {
            var actions = new DockPanel();
            installRelease = ActionButton("Обновить приложение", null);
            installRelease.Click += async delegate { await InstallRelease(); };
            installRelease.Margin = new Thickness(9, 0, 0, 0);
            DockPanel.SetDock(installRelease, Dock.Right);
            actions.Children.Add(installRelease);
            releaseText = Label("", accent, 11, true);
            releaseText.VerticalAlignment = VerticalAlignment.Center;
            actions.Children.Add(releaseText);
            releaseBanner = new Border
            {
                Background = surface, BorderBrush = borderBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(7, 4, 6, 4),
                Margin = new Thickness(11, 5, 11, 1), Child = actions, Visibility = Visibility.Collapsed
            };
            DockPanel.SetDock(releaseBanner, Dock.Top);
            layout.Children.Add(releaseBanner);
        }

        void AddUpdateSettings(StackPanel content)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
            panel.Children.Add(SectionTitle("Обновления приложения"));
            panel.Children.Add(Label("Установлена версия " + CurrentBuild.ToString(3), muted, 11));
            releaseStatus = Label("", accent, 11);
            releaseStatus.Margin = new Thickness(0, 4, 0, 5);
            panel.Children.Add(releaseStatus);
            checkRelease = Breadcrumb("Проверить обновления", null);
            checkRelease.Click += async delegate { await CheckForRelease(true); };
            panel.Children.Add(checkRelease);
            panel.Children.Add(Breadcrumb("Открыть релизы на GitHub", OpenReleasesPage));
            content.Children.Add(panel);
            RefreshReleaseControls();
        }

        void StartReleaseChecks()
        {
            releaseTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(1) };
            releaseTimer.Tick += async delegate { await CheckForRelease(false); };
            releaseTimer.Start();
            Dispatcher.BeginInvoke(new Action(async () => await CheckForRelease(false)), DispatcherPriority.Background);
        }

        void StopReleaseChecks()
        {
            if (releaseTimer != null) releaseTimer.Stop();
        }

        async Task CheckForRelease(bool manual)
        {
            if (closing || checkingRelease || installingRelease) return;
            checkingRelease = true;
            if (manual) lastReleaseStatus = "Проверяю GitHub…";
            RefreshReleaseControls();
            try
            {
                ReleaseUpdate latest = await ReleaseFeed.FindLatestAsync(CurrentBuild);
                if (closing) return;
                availableRelease = latest;
                lastReleaseStatus = latest == null ? "Установлена актуальная версия." : "Доступна версия " + latest.Version.ToString(3) + ".";
                if (latest != null && !latest.Version.Equals(notifiedVersion))
                {
                    notifiedVersion = latest.Version;
                    if (!IsActive && tray != null)
                        tray.ShowBalloonTip(5000, "DELTA FORCE", lastReleaseStatus, Forms.ToolTipIcon.Info);
                }
            }
            catch (Exception)
            {
                if (!closing) lastReleaseStatus = "Не удалось проверить релизы GitHub. Попробуйте ещё раз.";
            }
            finally
            {
                checkingRelease = false;
                if (!closing) RefreshReleaseControls();
            }
        }

        void RefreshReleaseControls()
        {
            releaseBanner.Visibility = availableRelease == null ? Visibility.Collapsed : Visibility.Visible;
            installRelease.IsEnabled = availableRelease != null && !installingRelease && !checkingRelease;
            installRelease.Content = installingRelease ? "Подождите…" : "Обновить приложение";
            if (availableRelease != null)
                releaseText.Text = installingRelease ? "Скачиваю и проверяю…" : "Версия " + availableRelease.Version.ToString(3);
            if (checkRelease != null) checkRelease.IsEnabled = !checkingRelease && !installingRelease;
            if (releaseStatus != null) releaseStatus.Text = lastReleaseStatus;
        }

        async Task InstallRelease()
        {
            if (availableRelease == null || installingRelease || checkingRelease) return;
            ReleaseUpdate release = availableRelease;
            installingRelease = true;
            RefreshReleaseControls();
            string staging = null;
            try
            {
                staging = UpdateInstaller.CreateStagingDirectory();
                string sha = await ReleaseFeed.DownloadExecutableAsync(release, Path.Combine(staging, "replacement.exe"));
                if (closing) return;
                Persist();
                UpdateInstaller.Launch(staging, sha, release.Version);
                staging = null;
                Close();
            }
            catch (UnauthorizedAccessException)
            {
                lastReleaseStatus = "Для обновления нужна папка, в которую можно записывать файлы.";
                status.Text = "Нет доступа к папке оверлея";
            }
            catch (Exception)
            {
                lastReleaseStatus = "Не удалось скачать или установить релиз. Откройте GitHub или повторите попытку.";
                status.Text = "Обновление не выполнено";
            }
            finally
            {
                if (staging != null) UpdateInstaller.ClearStagingDirectory(staging);
                installingRelease = false;
                if (!closing) RefreshReleaseControls();
            }
        }

        void OpenReleasesPage()
        {
            try { Process.Start(new ProcessStartInfo(ReleasesPage) { UseShellExecute = true }); }
            catch (System.ComponentModel.Win32Exception) { status.Text = "Не удалось открыть GitHub"; }
        }
    }
}
