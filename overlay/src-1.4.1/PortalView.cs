using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;

namespace DFOverlay
{
    internal sealed partial class OverlayWindow
    {
        internal const string CallsignFormUrl =
            "https://docs.google.com/forms/d/e/1FAIpQLSfe6mHc0DjWdVbqgyY9seVbaFsVw9GLDhzSGkshybOoCjTxOw/viewform?usp=dialog";
        internal const string ReportFormUrl =
            "https://docs.google.com/forms/d/e/1FAIpQLSfe_UKOSxTJ86Q3t_gfr-TXa_DHB8sG-qPxubCPYibas4vaWg/viewform?usp=dialog";
        static readonly SolidColorBrush portalBase = Brush(22, 22, 25);
        static readonly SolidColorBrush portalRail = Brush(16, 16, 19);
        static readonly SolidColorBrush portalHeader = Brush(31, 30, 34);
        static readonly SolidColorBrush portalCard = Brush(37, 35, 39);
        static readonly SolidColorBrush portalSelected = Brush(66, 42, 48);
        static readonly SolidColorBrush portalAccent = Brush(255, 166, 162);
        Window portalWindow;
        Action<PortalPage> selectPortalPage;
        PortalPage visiblePortalPage;
        ScrollViewer registryPortalScroll;

        enum PortalPage { Home, Reports, CallsignForm, Callsigns, Regulations }

        static bool IsCallsignSearch(string query)
        {
            string[] terms = Regex.Matches(query, @"[\p{L}\p{N}]+").Cast<Match>()
                .Select(m => m.Value.ToLowerInvariant()).ToArray();
            string[] keywords = { "позывные", "позывной", "регламент", "регистр", "позывных",
                "требования", "регистрация", "смена", "освобождение", "форма", "df", "reg", "01" };
            return terms.Length > 0 && terms.Any(term => term.StartsWith("позыв") || term.StartsWith("реглам") || term == "reg")
                && terms.All(term => keywords.Any(word => word.StartsWith(term, StringComparison.Ordinal)));
        }

        void OpenPortal(PortalPage page)
        {
            if (portalWindow != null)
            {
                selectPortalPage(page);
                if (portalWindow.WindowState == WindowState.Minimized) portalWindow.WindowState = WindowState.Normal;
                portalWindow.Activate();
                return;
            }

            var window = new Window
            {
                Title = "DELTA FORCE · Портал SANG", Icon = BadgeArt.Value, Owner = this, ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(860, SystemParameters.WorkArea.Width - 24),
                Height = Math.Min(650, SystemParameters.WorkArea.Height - 24),
                MinWidth = 540, MinHeight = 410, Background = portalBase,
                FontFamily = FontFamily
            };
            UseDarkScrollBars(window);
            RenderOptions.SetBitmapScalingMode(window, BitmapScalingMode.HighQuality);
            window.SourceInitialized += delegate { SetDarkCaption(window); };
            window.Closed += delegate { portalWindow = null; selectPortalPage = null; registryPortalScroll = null; };
            window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { window.Close(); e.Handled = true; }
            };
            Action returnToOverlay = () => { window.Close(); Activate(); };
            Action focusSearch = () => { returnToOverlay(); search.Focus(); search.SelectAll(); };
            Action settings = () => { returnToOverlay(); if (current.Page != Page.Settings) Navigate(new Location(Page.Settings)); };
            Action<PortalPage> pageSelector;
            window.Content = BuildPortal(page, returnToOverlay, focusSearch, settings, out pageSelector);
            selectPortalPage = pageSelector;
            portalWindow = window;
            window.Show();
        }

        FrameworkElement BuildPortal(PortalPage page, Action back, Action search, Action settings,
            out Action<PortalPage> selectPage)
        {
            var root = new DockPanel { Background = portalBase, LastChildFill = true };
            var masthead = new DockPanel { Margin = new Thickness(18, 12, 18, 12) };
            var backButton = ActionButton("← К оверлею", back);
            backButton.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(backButton, Dock.Right);
            masthead.Children.Add(backButton);
            var badge = new Image { Source = BadgeArt.Value, Width = 42, Height = 42, Margin = new Thickness(0, 0, 12, 0) };
            DockPanel.SetDock(badge, Dock.Left);
            masthead.Children.Add(badge);
            var brand = new StackPanel();
            brand.Children.Add(Label("SANG — TACTICAL OVERLAY", ink, 18, true));
            brand.Children.Add(Label("Портал подразделения Delta Force", muted, 12));
            masthead.Children.Add(brand);
            var bar = new Border { Background = portalHeader, BorderBrush = borderBrush,
                BorderThickness = new Thickness(0, 0, 0, 1), Child = masthead };
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(bar);

            var main = new DockPanel { LastChildFill = true };
            var navigation = new StackPanel { Margin = new Thickness(10, 14, 10, 12) };
            var navSurface = new Border { Width = 158, Background = portalRail, BorderBrush = borderBrush,
                BorderThickness = new Thickness(0, 0, 1, 0), Child = navigation };
            DockPanel.SetDock(navSurface, Dock.Left);
            main.Children.Add(navSurface);
            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, PanningMode = PanningMode.VerticalOnly };
            var workspace = new Grid();
            workspace.Children.Add(scroll);
            main.Children.Add(workspace);
            root.Children.Add(main);
            var tabs = new Dictionary<PortalPage, Button>();

            Action<PortalPage> show = null;
            foreach (var item in new[] { PortalPage.Home, PortalPage.Reports, PortalPage.CallsignForm, PortalPage.Callsigns, PortalPage.Regulations })
            {
                PortalPage target = item;
                string title = item == PortalPage.Home ? "Главная" : item == PortalPage.Reports ? "Отчёты" :
                    item == PortalPage.CallsignForm ? "Позывные DF" : item == PortalPage.Callsigns ? "Реестр позывных" : "Регламент";
                var button = PortalNavButton(title, () => show(target));
                navigation.Children.Add(button);
                tabs.Add(target, button);
            }
            navigation.Children.Add(new Border { Height = 1, Background = borderBrush, Margin = new Thickness(1, 8, 1, 10) });
            navigation.Children.Add(PortalNavButton("Поиск", search));
            navigation.Children.Add(PortalNavButton("Настройки", settings));

            var forms = new Dictionary<PortalPage, FrameworkElement>();
            show = target =>
            {
                visiblePortalPage = target;
                registryPortalScroll = target == PortalPage.Callsigns ? scroll : null;
                foreach (var tab in tabs)
                {
                    bool active = tab.Key == target;
                    tab.Value.Background = active ? portalSelected : portalRail;
                    tab.Value.Foreground = active ? portalAccent : ink;
                    tab.Value.BorderBrush = active ? borderBrush : Brushes.Transparent;
                    AutomationProperties.SetItemStatus(tab.Value, active ? "Текущий раздел" : "");
                }
                bool isForm = target == PortalPage.Reports || target == PortalPage.CallsignForm;
                scroll.Visibility = isForm ? Visibility.Collapsed : Visibility.Visible;
                foreach (var panel in forms.Values) panel.Visibility = Visibility.Collapsed;
                if (isForm)
                {
                    FrameworkElement panel;
                    if (!forms.TryGetValue(target, out panel))
                    {
                        bool report = target == PortalPage.Reports;
                        panel = FormPanel(report ? "Отчёт на повышение DF" : "Регистр позывных DF", report ? ReportFormUrl : CallsignFormUrl);
                        workspace.Children.Add(panel);
                        forms.Add(target, panel);
                    }
                    panel.Visibility = Visibility.Visible;
                    return;
                }
                var body = new StackPanel { Margin = new Thickness(20, 18, 20, 18), MaxWidth = 780,
                    HorizontalAlignment = HorizontalAlignment.Stretch };
                if (target == PortalPage.Home) BuildPortalHome(body, show, search);
                else if (target == PortalPage.Callsigns) BuildCallsignPage(body, () => show(PortalPage.Regulations));
                else BuildRegulationPage(body, scroll);
                scroll.Content = body;
                scroll.ScrollToTop();
            };
            selectPage = show;
            show(page);
            return root;
        }

        static Button PortalNavButton(string name, Action action)
        {
            var button = ActionButton(name, action);
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Background = portalRail;
            button.BorderBrush = Brushes.Transparent;
            button.Margin = new Thickness(0, 0, 0, 5);
            button.Padding = new Thickness(8, 7, 6, 7);
            return button;
        }

        static void BuildPortalHome(StackPanel body, Action<PortalPage> show, Action search)
        {
            var cover = IllustratedHeading(CommandArt.Value, "DELTA FORCE", "Портал подразделения", 174);
            cover.Margin = new Thickness(0, 0, 0, 12);
            body.Children.Add(cover);

            var callsigns = new StackPanel();
            callsigns.Children.Add(Label("Формы подразделения", ink, 18, true));
            AddPortalParagraph(callsigns, "Подайте отчёт на повышение или зарегистрируйте позывной.");
            var links = new WrapPanel();
            links.Children.Add(PortalAction("Отчёт на повышение", () => show(PortalPage.Reports), true));
            links.Children.Add(PortalAction("Зарегистрировать позывной", () => show(PortalPage.CallsignForm)));
            links.Children.Add(PortalAction("Реестр позывных", () => show(PortalPage.Callsigns)));
            links.Children.Add(PortalAction("Регламент DF-REG-01", () => show(PortalPage.Regulations)));
            callsigns.Children.Add(links);
            body.Children.Add(PortalBox(callsigns, true));
            body.Children.Add(PortalAction("Поиск по игровому справочнику", search));
        }

        void BuildCallsignPage(StackPanel body, Action regulations)
        {
            AddPortalHeading(body, "DELTA FORCE · ПОЗЫВНЫЕ", "Регистр позывных DF",
                "Регистрация, смена и освобождение позывного.");
            var box = new StackPanel();
            box.Children.Add(Label("Подать заявку", ink, 17, true));
            AddPortalParagraph(box, "Оформите регистрацию, смену или освобождение позывного в Google Форме.");
            var actions = new WrapPanel();
            actions.Children.Add(PortalAction("Заполнить форму", OpenCallsignForm, true));
            actions.Children.Add(PortalAction("Читать регламент", regulations));
            var registry = CurrentRegistry;
            actions.Children.Add(PortalAction("Открыть плакат", ShowRegistryPoster));
            box.Children.Add(actions);
            body.Children.Add(PortalBox(box, true));
            body.Children.Add(Label(registryStatus, muted, 12));
            AddStructuredBody(body, registry);
            var rules = new StackPanel();
            rules.Children.Add(Label("Перед заполнением", portalAccent, 16, true));
            AddPortalParagraph(rules, "Позывной — одно слово из 2–20 букв кириллицы или латиницы. Первая буква заглавная. Проверьте остальные требования в регламенте.");
            body.Children.Add(PortalBox(rules));
        }

        void BuildRegulationPage(StackPanel body, ScrollViewer scroll)
        {
            AddPortalHeading(body, "DF-REG-01", "Регламент позывных",
                "Регистрация, использование, смена и освобождение позывных Delta Force.");
            var actions = new WrapPanel();
            actions.Children.Add(PortalAction("Заполнить форму", OpenCallsignForm, true));
            body.Children.Add(actions);
            var quick = new WrapPanel { Margin = new Thickness(0, 6, 0, 8) };
            body.Children.Add(quick);
            body.Children.Add(PortalBox(Label(CallsignRegulations.Intro, ink, 14)));
            string[] jumps = { "Требования", "Запреты", "Регистрация", "Ответственность" };
            for (int i = 0; i < CallsignRegulations.Sections.Length; i++)
            {
                string[] section = CallsignRegulations.Sections[i];
                var contents = new StackPanel();
                contents.Children.Add(Label(section[0], portalAccent, 16, true));
                for (int j = 1; j < section.Length; j++) AddPortalParagraph(contents, section[j]);
                var card = PortalBox(contents);
                body.Children.Add(card);
                quick.Children.Add(PortalAction(jumps[i], () =>
                {
                    scroll.UpdateLayout();
                    double target = scroll.VerticalOffset + card.TranslatePoint(new Point(0, 0), scroll).Y;
                    scroll.ScrollToVerticalOffset(Math.Max(0, target));
                }));
            }
            var address = new StackPanel();
            address.Children.Add(Label("Обращение командования", portalAccent, 16, true));
            AddPortalParagraph(address, CallsignRegulations.CommandMessage);
            body.Children.Add(PortalBox(address));
        }

        static void AddPortalHeading(StackPanel body, string label, string title, string description)
        {
            body.Children.Add(Label(label, portalAccent, 12, true));
            var heading = Label(title, ink, 30, true);
            heading.Margin = new Thickness(0, 2, 0, 4);
            body.Children.Add(heading);
            var summary = Label(description, muted, 14);
            summary.Margin = new Thickness(0, 0, 0, 15);
            body.Children.Add(summary);
        }

        static void AddPortalParagraph(Panel parent, string text)
        {
            var paragraph = Label(text, ink, 14);
            paragraph.Margin = new Thickness(0, 7, 0, 3);
            parent.Children.Add(paragraph);
        }

        static Border PortalBox(UIElement child, bool featured = false)
        {
            return new Border { Background = portalCard, BorderBrush = featured ? portalAccent : borderBrush,
                BorderThickness = featured ? new Thickness(3, 1, 1, 1) : new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 13, 16, 13),
                Margin = new Thickness(0, 0, 0, 11), Child = child };
        }

        static Button PortalAction(string caption, Action action, bool main = false)
        {
            var button = ActionButton(caption, action);
            button.Margin = new Thickness(0, 7, 8, 3);
            button.MinHeight = 33;
            button.HorizontalAlignment = HorizontalAlignment.Left;
            if (main)
            {
                button.Background = portalSelected;
                button.Foreground = portalAccent;
                button.BorderBrush = portalAccent;
                button.FontWeight = FontWeights.SemiBold;
            }
            return button;
        }

        void OpenCallsignForm() { OpenPortal(PortalPage.CallsignForm); }

        static void OpenExternalForm(string url)
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Win32Exception)
            {
                MessageBox.Show("Не удалось открыть Google Форму. Проверьте, выбран ли браузер по умолчанию.",
                    "Формы DF", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static void SetDarkCaption(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            try
            {
                int dark = 1, caption = 0x211E1F, foreground = 0xF1F2F7;
                DwmSetWindowAttribute(handle, 20, ref dark, 4);
                DwmSetWindowAttribute(handle, 35, ref caption, 4);
                DwmSetWindowAttribute(handle, 36, ref foreground, 4);
            }
            catch (EntryPointNotFoundException) { }
            catch (DllNotFoundException) { }
        }

        static void UseDarkScrollBars(FrameworkElement window)
        {
            // The release uses vertical scrolling for both the compact handbook and the portal.
            const string xaml = @"<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
                xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" TargetType=""{x:Type ScrollBar}"">
                <Style.Triggers>
                  <Trigger Property=""Orientation"" Value=""Vertical"">
                    <Setter Property=""Width"" Value=""11"" />
                    <Setter Property=""Template"">
                      <Setter.Value>
                        <ControlTemplate TargetType=""{x:Type ScrollBar}"">
                          <Border Padding=""2"" Background=""#252428"" CornerRadius=""4"">
                            <Track x:Name=""PART_Track"" IsDirectionReversed=""True"" Focusable=""False"">
                              <Track.DecreaseRepeatButton>
                                <RepeatButton Command=""{x:Static ScrollBar.PageUpCommand}"" Focusable=""False"">
                                  <RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent"" /></ControlTemplate></RepeatButton.Template>
                                </RepeatButton>
                              </Track.DecreaseRepeatButton>
                              <Track.Thumb>
                                <Thumb Focusable=""False"">
                                  <Thumb.Template>
                                    <ControlTemplate TargetType=""{x:Type Thumb}"">
                                      <Border x:Name=""Slider"" Background=""#796E73"" CornerRadius=""3"" />
                                      <ControlTemplate.Triggers>
                                        <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Slider"" Property=""Background"" Value=""#BD918E"" /></Trigger>
                                        <Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Slider"" Property=""Background"" Value=""#FFB4AC"" /></Trigger>
                                      </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                  </Thumb.Template>
                                </Thumb>
                              </Track.Thumb>
                              <Track.IncreaseRepeatButton>
                                <RepeatButton Command=""{x:Static ScrollBar.PageDownCommand}"" Focusable=""False"">
                                  <RepeatButton.Template><ControlTemplate TargetType=""{x:Type RepeatButton}""><Border Background=""Transparent"" /></ControlTemplate></RepeatButton.Template>
                                </RepeatButton>
                              </Track.IncreaseRepeatButton>
                            </Track>
                          </Border>
                        </ControlTemplate>
                      </Setter.Value>
                    </Setter>
                  </Trigger>
                </Style.Triggers>
              </Style>";
            window.Resources[typeof(ScrollBar)] = (Style)XamlReader.Parse(xaml);
        }
    }
}
