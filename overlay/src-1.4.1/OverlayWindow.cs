using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("DELTA FORCE Tactical Overlay")]
[assembly: AssemblyVersion("1.5.0.0")]
[assembly: AssemblyFileVersion("1.5.0.0")]

namespace DFOverlay
{
    internal sealed partial class OverlayWindow : Window
    {
        const uint NoRepeat = 0x4000;
        const int MainHotkey = 0x4534;
        const int AlternateHotkey = 0x4535;
        static readonly string CachePath = Path.Combine(Preferences.Folder, "handbook.html");
        static readonly string FavoritesPath = Path.Combine(Preferences.Folder, "favorites.txt");
        readonly Preferences preferences = Preferences.Load();
        readonly HashSet<string> favorites = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Stack<Location> history = new Stack<Location>();
        readonly DockPanel layout = new DockPanel { LastChildFill = true };
        readonly ScrollViewer body = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        readonly TextBox search = new TextBox();
        readonly TextBlock searchHint = new TextBlock { Text = "Быстрый поиск по справочнику…" };
        readonly TextBlock status = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        readonly TextBlock shortcutLabel = new TextBlock();
        readonly ContentControl articleBar = new ContentControl();
        readonly SolidColorBrush background = Brush(23, 23, 26);
        readonly SolidColorBrush chrome = Brush(17, 17, 20);
        readonly SolidColorBrush surface = Brush(37, 36, 41);
        readonly SolidColorBrush readingInk = Brush(247, 243, 241);
        static readonly SolidColorBrush buttonSurface = Brush(37, 36, 41);
        static readonly SolidColorBrush borderBrush = Brush(84, 76, 81);
        static readonly SolidColorBrush accent = Brush(255, 158, 155);
        static readonly SolidColorBrush ink = Brush(247, 243, 241);
        static readonly SolidColorBrush muted = Brush(194, 185, 187);
        static readonly ControlTemplate buttonTemplate = CreateButtonTemplate();
        readonly DispatcherTimer saveTimer;
        readonly Button updateButton;
        readonly Button pinButton;
        readonly Border searchRow;
        List<Entry> materials = new List<Entry>();
        Location current = new Location(Page.Home);
        Expander checkpointExceptions;
        Window pictureViewer;
        Forms.NotifyIcon tray;
        IntPtr windowHandle, previousForeground;
        HwndSource source;
        int registeredId;
        bool searchSync, updating, closing, loaded, hotkeyUnavailable;

        enum Page { Home, Charters, Favorites, Search, Article, Settings }
        sealed class Location
        {
            public readonly Page Page;
            public string Key = "", Query = "";
            public double Offset;
            public bool ShowExceptions;
            public Location(Page page) { Page = page; }
        }

        public OverlayWindow(string[] startupArguments)
        {
            Title = "DELTA FORCE Tactical Overlay " + CurrentBuild.ToString(3);
            Icon = BadgeArt.Value;
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MinWidth = 320;
            MinHeight = 420;
            Width = Math.Max(MinWidth, preferences.Width);
            Height = Math.Max(MinHeight, preferences.Height);
            Topmost = preferences.Pinned;
            ShowInTaskbar = true;
            FontFamily = new FontFamily("Segoe UI");
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.Grayscale);
            AutomationProperties.SetName(search, "Поиск по справочнику");
            Background = Brushes.Transparent;
            UseDarkScrollBars(this);

            var frame = new Border { Background = background, BorderBrush = borderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9), Child = layout };
            var scene = new Grid();
            scene.Children.Add(frame);
            Content = scene;
            var chromeBar = new DockPanel { Background = chrome, LastChildFill = true, Margin = new Thickness(0, 1, 0, 0) };
            var windowActions = new StackPanel { Orientation = Orientation.Horizontal };
            var controls = new Border { Child = windowActions, Background = buttonSurface, BorderBrush = borderBrush,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(2),
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0), UseLayoutRounding = true };
            DockPanel.SetDock(controls, Dock.Right);
            var settings = CaptionButton("\uE713", () => { if (current.Page != Page.Settings) Navigate(new Location(Page.Settings)); }, "Настройки");
            pinButton = CaptionButton("\uE718", TogglePin, "Поверх окон");
            UpdatePinAppearance();
            windowActions.Children.Add(settings);
            windowActions.Children.Add(pinButton);
            windowActions.Children.Add(new Border { Width = 1, Height = 14, Background = borderBrush, Margin = new Thickness(2, 0, 2, 0) });
            windowActions.Children.Add(CaptionButton("\uE921", HideOverlay, "Свернуть в трей"));
            windowActions.Children.Add(CaptionButton("\uE8BB", Close, "Закрыть приложение"));
            chromeBar.Children.Add(controls);
            var logo = new StackPanel { Margin = new Thickness(12, 8, 2, 8), Background = Brushes.Transparent };
            var insignia = new Image { Source = BadgeArt.Value, Width = 38, Height = 38, Margin = new Thickness(12, 4, 0, 4) };
            DockPanel.SetDock(insignia, Dock.Left);
            chromeBar.Children.Add(insignia);
            logo.Children.Add(Label("DELTA FORCE", ink, 17, true));
            logo.Children.Add(Label("Игровой справочник · " + CurrentBuild.ToString(3), muted, 11));
            logo.MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
            chromeBar.Children.Add(logo);
            DockPanel.SetDock(chromeBar, Dock.Top);
            layout.Children.Add(chromeBar);
            AddUpdateBanner();

            search.Background = buttonSurface;
            search.Foreground = ink;
            search.CaretBrush = ink;
            search.BorderThickness = new Thickness(0);
            search.FontSize = 14;
            search.Padding = new Thickness(8, 4, 29, 5);
            search.VerticalContentAlignment = VerticalAlignment.Center;
            search.TextChanged += OnSearchChanged;
            searchHint.Foreground = muted;
            searchHint.IsHitTestVisible = false;
            searchHint.Margin = new Thickness(9, 0, 26, 0);
            searchHint.VerticalAlignment = VerticalAlignment.Center;
            var searchGrid = new Grid();
            searchGrid.Children.Add(search);
            searchGrid.Children.Add(searchHint);
            var clearSearch = Command("×", () => { search.Clear(); search.Focus(); }, "Очистить поиск");
            clearSearch.HorizontalAlignment = HorizontalAlignment.Right;
            clearSearch.Margin = new Thickness(0, 1, 1, 1);
            searchGrid.Children.Add(clearSearch);
            searchRow = new Border { BorderBrush = borderBrush, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Height = 33, Margin = new Thickness(11, 7, 11, 3), Child = searchGrid };
            DockPanel.SetDock(searchRow, Dock.Top);
            layout.Children.Add(searchRow);
            articleBar.Margin = new Thickness(11, 4, 11, 1);
            articleBar.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            articleBar.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(articleBar, Dock.Top);
            layout.Children.Add(articleBar);

            var footer = new DockPanel { Background = chrome, Margin = new Thickness(0, 0, 0, 1), LastChildFill = true };
            updateButton = ActionButton("↻  Справочник", null);
            AutomationProperties.SetName(updateButton, "Обновить материалы справочника");
            updateButton.ToolTip = "Обновить материалы справочника";
            updateButton.Click += async delegate { await UpdateMaterials(); };
            updateButton.Margin = new Thickness(10, 3, 5, 3);
            DockPanel.SetDock(updateButton, Dock.Left);
            footer.Children.Add(updateButton);
            shortcutLabel.Foreground = accent;
            shortcutLabel.Margin = new Thickness(6, 0, 16, 0);
            shortcutLabel.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(shortcutLabel, Dock.Right);
            footer.Children.Add(shortcutLabel);
            status.Foreground = muted;
            status.Margin = new Thickness(4, 0, 0, 0);
            status.VerticalAlignment = VerticalAlignment.Center;
            footer.Children.Add(status);
            DockPanel.SetDock(footer, Dock.Bottom);
            layout.Children.Add(footer);
            layout.Children.Add(body);

            AddResizeGrip(scene);
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            saveTimer.Tick += delegate { saveTimer.Stop(); Persist(); };
            LocationChanged += delegate { ScheduleSave(); };
            SizeChanged += delegate { ScheduleSave(); };
            SourceInitialized += SetupWindow;
            Loaded += async delegate
            {
                if (loaded) return;
                loaded = true;
                UpdateInstaller.NotifyStarted(startupArguments);
                StartReleaseChecks();
                await LoadMaterials();
                if (!closing) StartRegistryUpdates();
            };
            Closed += Cleanup;
            PreviewKeyDown += HandleKey;
            ApplyAppearance();
            Render();
        }

        void SetupWindow(object sender, EventArgs e)
        {
            windowHandle = new WindowInteropHelper(this).Handle;
            source = HwndSource.FromHwnd(windowHandle);
            source.AddHook(WindowMessage);
            RestorePlacement();
            int error;
            hotkeyUnavailable = !SetHotkey(preferences.Binding, out error);
            RefreshShortcutLabel();
            var context = new Forms.ContextMenuStrip();
            context.Items.Add("Открыть оверлей", null, delegate { Dispatcher.Invoke(new Action(() => Reveal(true))); });
            context.Items.Add("Выход", null, delegate { Dispatcher.Invoke(new Action(Close)); });
            tray = new Forms.NotifyIcon { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location), Text = Title, ContextMenuStrip = context, Visible = true };
            tray.DoubleClick += delegate { Dispatcher.Invoke(new Action(() => Reveal(true))); };
            tray.BalloonTipClicked += delegate { Dispatcher.Invoke(new Action(() => Reveal(true))); };
        }

        void RestorePlacement()
        {
            if (source == null || source.CompositionTarget == null) return;
            Matrix toPixels = source.CompositionTarget.TransformToDevice;
            Matrix fromPixels = source.CompositionTarget.TransformFromDevice;
            var candidate = new Point(preferences.Left, preferences.Top);
            var physical = toPixels.Transform(candidate);
            var rectangle = new System.Drawing.Rectangle((int)physical.X, (int)physical.Y, 115, 35);
            var area = Forms.Screen.FromHandle(windowHandle).WorkingArea;
            if (Forms.Screen.AllScreens.Any(screen => screen.WorkingArea.Contains(rectangle)))
            {
                Left = candidate.X;
                Top = candidate.Y;
                area = Forms.Screen.FromRectangle(rectangle).WorkingArea;
            }
            Point limit = fromPixels.Transform(new Point(area.Width, area.Height));
            Width = Math.Min(Width, Math.Max(MinWidth, limit.X));
            Height = Math.Min(Height, Math.Max(MinHeight, limit.Y));
        }

        void AddResizeGrip(Grid scene)
        {
            var grip = new Thumb
            {
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Width = 14, Height = 14, Background = chrome, Cursor = Cursors.SizeNWSE, Opacity = 0.8
            };
            AutomationProperties.SetName(grip, "Изменить размер окна");
            var edge = new FrameworkElementFactory(typeof(Border));
            edge.SetValue(Border.BackgroundProperty, buttonSurface);
            edge.SetValue(Border.BorderBrushProperty, borderBrush);
            edge.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 2, 2));
            grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = edge };
            grip.DragDelta += delegate(object sender, DragDeltaEventArgs e)
            {
                Width = Math.Max(MinWidth, Width + e.HorizontalChange);
                Height = Math.Max(MinHeight, Height + e.VerticalChange);
            };
            scene.Children.Add(grip);
        }

        IntPtr WindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != Native.HotkeyMessage || registeredId == 0 || wParam.ToInt32() != registeredId)
                return IntPtr.Zero;
            handled = true;
            if (capturing) Capture(preferences.Binding);
            else if (IsVisible && WindowState != WindowState.Minimized) HideOverlay();
            else Reveal(false);
            return IntPtr.Zero;
        }

        bool SetHotkey(Shortcut value, out int error)
        {
            error = 0;
            if (registeredId != 0 && value.Equals(preferences.Binding)) return true;
            if (value.VirtualKey < 1 || value.VirtualKey == 0x7B)
            {
                error = 87;
                return false;
            }
            int id = registeredId == MainHotkey ? AlternateHotkey : MainHotkey;
            if (!Native.RegisterHotKey(windowHandle, id, value.Modifiers | NoRepeat, value.VirtualKey))
            {
                error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                return false;
            }
            if (registeredId != 0) Native.UnregisterHotKey(windowHandle, registeredId);
            registeredId = id;
            preferences.Binding = value;
            hotkeyUnavailable = false;
            return true;
        }

        void RefreshShortcutLabel()
        {
            shortcutLabel.Text = hotkeyUnavailable ? "Клавиша занята" : preferences.Binding.ToString();
            shortcutLabel.ToolTip = hotkeyUnavailable ? "Откройте настройки и назначьте свободное сочетание." : "Показать или скрыть оверлей";
        }

        void Reveal(bool takeFocus)
        {
            IntPtr activeWindow = Native.GetForegroundWindow();
            if (activeWindow != IntPtr.Zero && activeWindow != windowHandle)
                previousForeground = activeWindow;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (!IsVisible)
            {
                ShowActivated = takeFocus;
                Show();
            }
            if (takeFocus) Activate();
        }

        void HideOverlay()
        {
            if (capturing) CancelCapture();
            bool hadFocus = IsActive || (pictureViewer != null && pictureViewer.IsActive)
                || (portalWindow != null && portalWindow.IsActive);
            if (pictureViewer != null) pictureViewer.Close();
            if (portalWindow != null) portalWindow.Close();
            Persist();
            Hide();
            if (hadFocus && previousForeground != IntPtr.Zero && Native.IsWindow(previousForeground) &&
                Native.IsWindowVisible(previousForeground)) Native.SetForegroundWindow(previousForeground);
        }

        void TogglePin()
        {
            Topmost = preferences.Pinned = !Topmost;
            UpdatePinAppearance();
            if (pictureViewer != null) pictureViewer.Topmost = Topmost;
            ScheduleSave();
        }

        void UpdatePinAppearance()
        {
            pinButton.Foreground = Topmost ? accent : ink;
            pinButton.Background = Topmost ? Brush(68, 45, 50) : Brushes.Transparent;
            pinButton.ToolTip = Topmost ? "Открепить окно" : "Закрепить поверх окон";
            AutomationProperties.SetItemStatus(pinButton, Topmost ? "Закреплено" : "Откреплено");
        }

        void ScheduleSave()
        {
            if (saveTimer == null || windowHandle == IntPtr.Zero || closing) return;
            saveTimer.Stop();
            saveTimer.Start();
        }

        void Persist()
        {
            if (Double.IsNaN(Left) || Double.IsNaN(Top) || WindowState != WindowState.Normal) return;
            preferences.Left = (int)Math.Round(Left);
            preferences.Top = (int)Math.Round(Top);
            preferences.Width = (int)Math.Round(Width);
            preferences.Height = (int)Math.Round(Height);
            try { preferences.Save(); }
            catch (IOException) { status.Text = "Не удалось сохранить настройки"; }
            catch (UnauthorizedAccessException) { status.Text = "Нет доступа к сохранению настроек"; }
        }

        void Cleanup(object sender, EventArgs e)
        {
            closing = true;
            registryTimer.Stop();
            saveTimer.Stop();
            StopReleaseChecks();
            Persist();
            if (registeredId != 0) Native.UnregisterHotKey(windowHandle, registeredId);
            if (source != null && !source.IsDisposed) source.RemoveHook(WindowMessage);
            if (tray != null)
            {
                tray.Visible = false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
            }
        }

        async Task LoadMaterials()
        {
            status.Text = "Загрузка…";
            try
            {
                try
                {
                    if (File.Exists(FavoritesPath))
                        foreach (string id in File.ReadLines(FavoritesPath)) if (id.Trim().Length > 0) favorites.Add(id.Trim());
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                string legacy = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data", "index.html");
                List<Entry> entries = await Task.Run(() => Handbook.Load(CachePath, legacy));
                if (closing) return;
                materials = entries;
                Remember();
                if (current.Page != Page.Settings) Render();
                status.Text = hotkeyUnavailable ? "Назначьте свободную клавишу" : "";
            }
            catch (Exception ex) { if (!closing) status.Text = "Ошибка загрузки: " + ex.Message; }
        }

        async Task UpdateMaterials()
        {
            if (updating) return;
            updating = true;
            updateButton.IsEnabled = false;
            status.Text = "Обновление…";
            try
            {
                byte[] data;
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                using (var client = new WebClient())
                {
                    client.Headers.Add("User-Agent", "DF-Tactical-Overlay/" + CurrentBuild.ToString(3));
                    data = await client.DownloadDataTaskAsync(new Uri(Handbook.UpdateUrl));
                }
                string html = Handbook.Utf8.GetString(data);
                var entries = await Task.Run(() =>
                {
                    List<Entry> parsed = Handbook.Parse(html);
                    Preferences.WriteFile(CachePath, html);
                    return parsed;
                });
                if (closing) return;
                Remember();
                materials = entries;
                ReplaceRegistryEntry();
                if (current.Page != Page.Settings) Render();
                status.Text = "Справочник обновлён";
            }
            catch (Exception) { if (!closing) status.Text = "Не удалось обновить справочник"; }
            finally
            {
                updating = false;
                if (!closing) updateButton.IsEnabled = true;
            }
        }

        Entry Find(string id) { return materials.Find(entry => entry.Id == id); }

        void Open(string id)
        {
            if (Find(id) == null) { status.Text = "Материал ещё не загружен"; return; }
            Navigate(new Location(Page.Article) { Key = id });
        }

        void Remember()
        {
            current.Offset = body.VerticalOffset;
            if (checkpointExceptions != null) current.ShowExceptions = checkpointExceptions.IsExpanded;
        }

        void Navigate(Location next)
        {
            Remember();
            if (capturing) CancelCapture();
            history.Push(current);
            current = next;
            status.Text = "";
            Render();
        }

        void Back()
        {
            if (capturing) CancelCapture();
            current = history.Count > 0 ? history.Pop() : new Location(Page.Home);
            status.Text = "";
            Render();
        }

        void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            searchHint.Visibility = search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            if (searchSync) return;
            string query = search.Text.Trim();
            if (query.Length == 0)
            {
                if (current.Page == Page.Search) Back();
                return;
            }
            if (current.Page != Page.Search) Navigate(new Location(Page.Search) { Query = search.Text });
            else
            {
                current.Query = search.Text;
                current.Offset = 0;
                Render();
            }
        }

        void Render()
        {
            searchSync = true;
            searchRow.Visibility = current.Page == Page.Settings ? Visibility.Collapsed : Visibility.Visible;
            string query = current.Page == Page.Search ? current.Query : "";
            if (search.Text != query) search.Text = query;
            searchSync = false;
            if (checkpointExceptions != null) checkpointExceptions = null;
            articleBar.Content = null;
            articleBar.Visibility = Visibility.Collapsed;
            var content = new StackPanel { Margin = new Thickness(11, 5, 11, 8) };
            TextElement.SetForeground(content, readingInk);
            switch (current.Page)
            {
                case Page.Home: AddMenu(content); break;
                case Page.Charters:
                    AddEntryList(content, "Уставы", materials.Where(e => e.Id.StartsWith("ch") || e.Id.StartsWith("ku")), "Уставы загружаются…"); break;
                case Page.Favorites:
                    AddEntryList(content, "Избранное", materials.Where(e => favorites.Contains(e.Id)), "Нажмите ☆ в нужном разделе, чтобы добавить его сюда."); break;
                case Page.Search:
                    AddEntryList(content, "Результаты поиска", Handbook.Search(materials, current.Query),
                        materials.Count == 0 ? "Справочник загружается…" : "Ничего не найдено. Попробуйте другое слово или номер.",
                        IsCallsignSearch(current.Query)); break;
                case Page.Article:
                    Entry item = Find(current.Key);
                    if (item != null) AddArticle(content, item); else content.Children.Add(Label("Материал недоступен", readingInk, 0));
                    break;
                case Page.Settings: AddSettings(content); break;
            }
            body.Content = content;
            body.UpdateLayout();
            body.ScrollToVerticalOffset(current.Offset);
        }

        void AddMenu(StackPanel content)
        {
            var portal = ActionButton("", () => OpenPortal(PortalPage.Home));
            portal.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            portal.Padding = new Thickness(0);
            portal.Margin = new Thickness(3, 1, 3, 5);
            portal.Content = IllustratedHeading(FortArt.Value, "ФОРТ ЗАНКУДО", "Открыть портал  →", 80);
            AutomationProperties.SetName(portal, "Открыть портал");
            content.Children.Add(portal);
            content.Children.Add(FormationReportButton());
            var grid = new UniformGrid { Columns = 2 };
            MenuItem(grid, "Тен-коды", "◉", () => Open("tencodes"));
            MenuItem(grid, "Уставы", "▤", () => Navigate(new Location(Page.Charters)));
            MenuItem(grid, "КПП", "⬡", () => Open("ku3"));
            MenuItem(grid, "Личный состав", "♙", () => Open("staff"));
            MenuItem(grid, "Обязанности", "▣", () => Open("duties"));
            MenuItem(grid, "Форма", "♧", () => Open("uniform"));
            MenuItem(grid, "Обучение", "◇", () => Open("novichkam"));
            MenuItem(grid, "Избранное", "☆", () => Navigate(new Location(Page.Favorites)));
            content.Children.Add(grid);
            var tile = ActionButton("", () => Open("routes"));
            tile.Margin = new Thickness(3, 5, 3, 2);
            tile.MinHeight = 57;
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(tile, "Маршруты");
            var row = new DockPanel();
            Entry routes = Find("routes");
            if (routes != null && routes.Picture != null)
            {
                var thumbnail = new Image { Source = routes.Picture, Width = 59, Height = 39, Margin = new Thickness(0, 0, 9, 0), Stretch = Stretch.UniformToFill };
                DockPanel.SetDock(thumbnail, Dock.Left);
                row.Children.Add(thumbnail);
            }
            var arrow = Label("→", accent, 16);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titles.Children.Add(Label("Маршруты", ink, 14, true));
            titles.Children.Add(Label("Карта патрулирования", muted, 10.5));
            row.Children.Add(titles);
            tile.Content = row;
            content.Children.Add(tile);
        }

        Button FormationReportButton()
        {
            var button = ActionButton("", () => Open(FormationReport.Id));
            AutomationProperties.SetName(button, FormationReport.Title);
            button.Margin = new Thickness(3, 1, 3, 6);
            button.Padding = new Thickness(10, 7, 11, 7);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Background = new LinearGradientBrush(Color.FromRgb(65, 36, 42), Color.FromRgb(39, 31, 36), 0);
            button.BorderBrush = Brush(150, 80, 84);
            button.BorderThickness = new Thickness(3, 1, 1, 1);

            var row = new DockPanel();
            var mic = Label("\uE720", accent, 18);
            mic.FontFamily = new FontFamily("Segoe MDL2 Assets");
            mic.HorizontalAlignment = HorizontalAlignment.Center;
            mic.VerticalAlignment = VerticalAlignment.Center;
            var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(7),
                Background = Brush(86, 48, 55), Margin = new Thickness(0, 0, 10, 0), Child = mic };
            DockPanel.SetDock(icon, Dock.Left);
            row.Children.Add(icon);
            var arrow = Label("→", accent, 18);
            arrow.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            words.Children.Add(Label(FormationReport.Title, ink, 16, true));
            words.Children.Add(Label("Заполнить и скопировать", muted, 11));
            row.Children.Add(words);
            button.Content = row;
            return button;
        }

        void MenuItem(Panel panel, string text, string symbol, Action action)
        {
            var tile = ActionButton("", action);
            tile.Margin = new Thickness(3);
            tile.MinHeight = 52;
            tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(tile, text);
            var box = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var glyph = Label(symbol, accent, 17);
            glyph.Width = 25;
            glyph.TextAlignment = TextAlignment.Center;
            box.Children.Add(glyph);
            var title = Label(text, ink, 13, true);
            title.VerticalAlignment = VerticalAlignment.Center;
            title.TextAlignment = TextAlignment.Center;
            box.Children.Add(title);
            tile.Content = box;
            panel.Children.Add(tile);
        }

        void AddEntryList(StackPanel content, string title, IEnumerable<Entry> items, string empty, bool includeCallsigns = false)
        {
            content.Children.Add(Breadcrumb("← Назад", Back));
            content.Children.Add(TitleLine(title));
            bool any = includeCallsigns;
            if (current.Page == Page.Search && current.Query.ToLowerInvariant().Replace('ё', 'е').Contains("отчет"))
            {
                content.Children.Add(ActionButton("Отчёт на повышение DF", () => OpenPortal(PortalPage.Reports)));
                any = true;
            }
            if (includeCallsigns)
            {
                var callsigns = ActionButton("Позывные DF · регламент и форма  ↗", () => OpenPortal(PortalPage.Callsigns));
                callsigns.HorizontalContentAlignment = HorizontalAlignment.Left;
                callsigns.Margin = new Thickness(0, 0, 0, 5);
                content.Children.Add(callsigns);
            }
            foreach (Entry item in items)
            {
                any = true;
                string prefix = favorites.Contains(item.Id) ? "★  " : "";
                var button = ActionButton(prefix + item.Title, () => Open(item.Id));
                button.HorizontalContentAlignment = HorizontalAlignment.Left;
                button.Content = Label(prefix + item.Title, ink, 13);
                button.Margin = new Thickness(0, 0, 0, 5);
                content.Children.Add(button);
            }
            if (!any) content.Children.Add(Label(empty, readingInk, 0));
        }

        Button Breadcrumb(string text, Action action)
        {
            Button button = ActionButton(text, action);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            button.Margin = new Thickness(0, 0, 0, 6);
            return button;
        }

        void ApplyAppearance()
        {
            byte alpha = (byte)Math.Round(preferences.Background * 2.55);
            background.Color = Color.FromArgb(alpha, 23, 23, 26);
            chrome.Color = Color.FromArgb((byte)Math.Round(alpha * .88), 17, 17, 20);
            surface.Color = Color.FromArgb((byte)Math.Round(alpha * .54), 37, 36, 41);
            double fraction = (preferences.Brightness - 30) / 70d;
            readingInk.Color = Color.FromRgb((byte)(160 + 95 * fraction), (byte)(159 + 96 * fraction), (byte)(159 + 96 * fraction));
            TextElement.SetFontSize(body, preferences.TextSize);
            int weight = preferences.Weight <= 40 ? 300 + preferences.Weight * 5 / 2 : 400 + (preferences.Weight - 40) * 5;
            TextElement.SetFontWeight(body, FontWeight.FromOpenTypeWeight(weight));
            search.FontWeight = FontWeight.FromOpenTypeWeight(weight);
        }

        static SolidColorBrush Brush(byte r, byte g, byte b) { return new SolidColorBrush(Color.FromRgb(r, g, b)); }
        static TextBlock Label(string text, Brush foreground, double size, bool bold = false)
        {
            var label = new TextBlock { Text = text, Foreground = foreground, TextWrapping = TextWrapping.Wrap };
            if (size > 0) label.FontSize = size;
            if (bold) label.FontWeight = FontWeights.SemiBold;
            return label;
        }
        static TextBlock TitleLine(string title)
        {
            var heading = Label(title, ink, 25, true);
            heading.Margin = new Thickness(0, 2, 0, 7);
            return heading;
        }
        static Button ActionButton(string name, Action action)
        {
            var button = new Button { Content = name, Background = buttonSurface, Foreground = ink,
                Padding = new Thickness(8, 4, 8, 4), MinHeight = 28, BorderBrush = borderBrush,
                BorderThickness = new Thickness(1), FontSize = 12, Cursor = Cursors.Hand, Template = buttonTemplate };
            if (action != null) button.Click += delegate { action(); };
            return button;
        }

        static ControlTemplate CreateButtonTemplate()
        {
            var frame = new FrameworkElementFactory(typeof(Border), "ButtonFrame");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            frame.SetBinding(Border.BackgroundProperty, TemplateValue("Background"));
            frame.SetBinding(Border.BorderBrushProperty, TemplateValue("BorderBrush"));
            frame.SetBinding(Border.BorderThicknessProperty, TemplateValue("BorderThickness"));
            frame.SetBinding(Border.PaddingProperty, TemplateValue("Padding"));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(FrameworkElement.HorizontalAlignmentProperty, TemplateValue("HorizontalContentAlignment"));
            presenter.SetBinding(FrameworkElement.VerticalAlignmentProperty, TemplateValue("VerticalContentAlignment"));
            frame.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            AddButtonTrigger(template, UIElement.IsMouseOverProperty, true, Border.BackgroundProperty, Brush(63, 44, 50));
            AddButtonTrigger(template, ButtonBase.IsPressedProperty, true, Border.BackgroundProperty, Brush(85, 47, 54));
            AddButtonTrigger(template, UIElement.IsKeyboardFocusedProperty, true, Border.BorderBrushProperty, accent);
            AddButtonTrigger(template, UIElement.IsEnabledProperty, false, UIElement.OpacityProperty, .55);
            return template;
        }

        static Binding TemplateValue(string property)
        {
            return new Binding(property) { RelativeSource = RelativeSource.TemplatedParent };
        }

        static void AddButtonTrigger(ControlTemplate template, DependencyProperty property, bool when, DependencyProperty visual, object value)
        {
            var trigger = new Trigger { Property = property, Value = when };
            trigger.Setters.Add(new Setter(visual, value, "ButtonFrame"));
            template.Triggers.Add(trigger);
        }
        static Button Command(string name, Action action, string description)
        {
            Button button = ActionButton(name, action);
            button.MinWidth = 25;
            button.Padding = new Thickness(4, 1, 4, 1);
            button.Margin = new Thickness(0, 0, 4, 0);
            button.ToolTip = description;
            AutomationProperties.SetName(button, description);
            return button;
        }

        static Button CaptionButton(string glyph, Action action, string description)
        {
            var button = Command(glyph, action, description);
            button.Width = button.Height = 28;
            button.Margin = button.Padding = new Thickness(0);
            button.FontFamily = new FontFamily("Segoe MDL2 Assets");
            button.FontSize = 14;
            button.FontWeight = FontWeights.Normal;
            button.HorizontalContentAlignment = HorizontalAlignment.Center;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.BorderBrush = button.Background = Brushes.Transparent;
            return button;
        }

        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += FormBrowser.ResolveSdkAssembly;
            if (args.Length > 0 && args[0] == "--apply-update")
            {
                Environment.ExitCode = UpdateInstaller.Apply(args);
                return;
            }
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.Run(new OverlayWindow(args));
            }
            catch (Exception error)
            {
                try { Preferences.WriteFile(Path.Combine(Preferences.Folder, "startup-error.log"), error.ToString()); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                MessageBox.Show("Не удалось запустить оверлей. Подробности сохранены в папке настроек DFOverlay.",
                    "DELTA FORCE Tactical Overlay", MessageBoxButton.OK, MessageBoxImage.Error);
                Environment.ExitCode = 1;
            }
        }
    }
}
