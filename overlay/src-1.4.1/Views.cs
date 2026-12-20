using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace DFOverlay
{
    internal sealed partial class OverlayWindow
    {
        static readonly Regex ClauseNumber = new Regex(@"^(3\.(\d+))\.\s*");
        static readonly string[] ClauseTitles =
        {
            "Досмотр при въезде и выезде", "Пропуск Генералитета", "Запрещённые предметы",
            "Гражданский у ворот", "Выезд в гражданской одежде", "Удостоверение при выезде",
            "Допуск транспорта", "Порядок на посту", "Обязанности караульного", "Запреты для караульного"
        };
        bool capturing;
        Shortcut pendingShortcut;
        TextBlock captureStatus;
        Button editBinding, applyBinding, cancelBinding;

        void AddSettings(StackPanel content)
        {
            content.Children.Add(Breadcrumb("← Назад", Back));
            content.Children.Add(TitleLine("Настройки"));
            content.Children.Add(SectionTitle("Горячая клавиша"));
            var controls = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
            editBinding = ActionButton("", StartCapture);
            applyBinding = ActionButton("Сохранить", ConfirmShortcut);
            cancelBinding = ActionButton("Отмена", CancelCapture);
            foreach (Button button in new[] { editBinding, applyBinding, cancelBinding })
            {
                button.Margin = new Thickness(0, 0, 6, 3);
                controls.Children.Add(button);
            }
            controls.Children.Add(ActionButton("Вернуть Alt + F5", delegate {
                StartCapture();
                Capture(Shortcut.Default);
                ConfirmShortcut();
            }));
            content.Children.Add(controls);
            captureStatus = Label("", accent, 11);
            captureStatus.Margin = new Thickness(0, 0, 0, 7);
            captureStatus.Visibility = Visibility.Collapsed;
            AutomationProperties.SetLiveSetting(captureStatus, AutomationLiveSetting.Polite);
            content.Children.Add(captureStatus);
            RefreshCaptureControls();
            if (hotkeyUnavailable) SetCaptureStatus("Текущее сочетание занято. Назначьте другое.");
            content.Children.Add(SectionTitle("Внешний вид"));
            AddSlider(content, "Непрозрачность фона", preferences.Background, 0, 100, 5, "%", value => preferences.Background = value);
            AddSlider(content, "Яркость текста", preferences.Brightness, 30, 100, 5, "%", value => preferences.Brightness = value);
            AddSlider(content, "Жирность текста", preferences.Weight, 0, 100, 10, "%", value => preferences.Weight = value);
            AddSlider(content, "Размер текста", preferences.TextSize, 12, 22, 1, " px", value => preferences.TextSize = value);
            var preview = new StackPanel();
            preview.Children.Add(Label("Пример текста", accent, 11, true));
            var sample = Label("КПП — правила проезда и проверки документов", readingInk, 0);
            sample.Margin = new Thickness(0, 3, 0, 0);
            preview.Children.Add(sample);
            content.Children.Add(Card(preview));
            Button reset = Breadcrumb("Восстановить стандартные настройки", ResetSettings);
            reset.Margin = new Thickness(0, 4, 0, 1);
            content.Children.Add(reset);
            AddUpdateSettings(content);
        }

        void AddSlider(StackPanel content, string label, int initial, int min, int max, int tick, string unit, Action<int> change)
        {
            var row = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var valueText = Label(initial + unit, accent, 12, true);
            DockPanel.SetDock(valueText, Dock.Right);
            row.Children.Add(valueText);
            row.Children.Add(Label(label, ink, 12));
            content.Children.Add(row);
            var slider = new Slider { Minimum = min, Maximum = max, TickFrequency = tick, SmallChange = tick,
                LargeChange = tick * 2, IsSnapToTickEnabled = true, Value = initial,
                Margin = new Thickness(1, 2, 1, 5), Foreground = accent, Background = buttonSurface };
            AutomationProperties.SetName(slider, label);
            slider.ValueChanged += delegate(object sender, RoutedPropertyChangedEventArgs<double> e)
            {
                int value = (int)e.NewValue;
                change(value);
                valueText.Text = value + unit;
                ApplyAppearance();
                ScheduleSave();
            };
            content.Children.Add(slider);
        }

        void StartCapture()
        {
            capturing = true;
            pendingShortcut = new Shortcut();
            RefreshCaptureControls();
            SetCaptureStatus("Нажмите клавишу или сочетание. Esc — отмена.");
        }

        void Capture(Shortcut value)
        {
            if (!capturing || value.VirtualKey == 0) return;
            pendingShortcut = value;
            RefreshCaptureControls();
            SetCaptureStatus(value.Modifiers == 0
                ? "Одиночная клавиша будет перехватываться и в других приложениях."
                : "Чтобы применить новое сочетание, нажмите «Сохранить».");
        }

        void SetCaptureStatus(string message)
        {
            if (captureStatus == null) return;
            captureStatus.Text = message;
            captureStatus.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        void RefreshCaptureControls()
        {
            if (editBinding == null) return;
            editBinding.Content = capturing
                ? (pendingShortcut.VirtualKey == 0 ? "Ожидание клавиши…" : pendingShortcut.ToString())
                : preferences.Binding + "   ✎";
            AutomationProperties.SetName(editBinding, "Изменить горячую клавишу: " + editBinding.Content);
            applyBinding.Visibility = cancelBinding.Visibility = capturing ? Visibility.Visible : Visibility.Collapsed;
            applyBinding.IsEnabled = pendingShortcut.VirtualKey != 0;
        }

        void CancelCapture()
        {
            capturing = false;
            pendingShortcut = new Shortcut();
            RefreshCaptureControls();
            SetCaptureStatus("");
        }

        void ConfirmShortcut()
        {
            if (pendingShortcut.VirtualKey == 0) return;
            if (pendingShortcut.Modifiers == 0 && MessageBox.Show(this,
                "Клавиша «" + pendingShortcut + "» будет управлять оверлеем даже при вводе текста в других программах. Назначить её?",
                "Глобальная клавиша", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            {
                CancelCapture();
                return;
            }
            int error;
            if (SetHotkey(pendingShortcut, out error))
            {
                CancelCapture();
                RefreshShortcutLabel();
                SetCaptureStatus("Сохранено. Действует: " + preferences.Binding);
                Persist();
            }
            else
            {
                SetCaptureStatus(error == 1409
                    ? "Сочетание уже занято. Выберите другое."
                    : "Windows не разрешила назначить это сочетание. Выберите другое.");
            }
        }

        void ResetSettings()
        {
            CancelCapture();
            var defaults = new Preferences();
            preferences.Background = defaults.Background;
            preferences.Brightness = defaults.Brightness;
            preferences.Weight = defaults.Weight;
            preferences.TextSize = defaults.TextSize;
            int error;
            bool resetShortcut = SetHotkey(defaults.Binding, out error);
            RefreshShortcutLabel();
            ApplyAppearance();
            Persist();
            Remember();
            Render();
            if (!resetShortcut) SetCaptureStatus("Alt + F5 занята. Предыдущее сочетание сохранено.");
        }

        void HandleKey(object sender, KeyEventArgs e)
        {
            if (capturing)
            {
                if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None) CancelCapture();
                else if (!e.IsRepeat && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && pendingShortcut.VirtualKey != 0) ConfirmShortcut();
                else if (!e.IsRepeat) Capture(Shortcut.FromKeyboard(e));
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape && current.Page != Page.Home)
            {
                Back();
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && searchRow.IsVisible)
            {
                search.Focus();
                search.SelectAll();
                e.Handled = true;
            }
        }

        void AddArticle(StackPanel content, Entry entry)
        {
            var header = new StackPanel();
            var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 5) };
            Button back = Breadcrumb("← Назад", Back);
            back.Margin = new Thickness(0);
            DockPanel.SetDock(back, Dock.Left);
            actions.Children.Add(back);
            var star = ActionButton("", null);
            UpdateStar(star, entry);
            star.Margin = new Thickness(5, 0, 0, 0);
            star.Click += delegate { ToggleFavorite(entry, star); };
            DockPanel.SetDock(star, Dock.Right);
            actions.Children.Add(star);
            var copy = ActionButton("Копировать", () => Copy(entry.Id == FormationReport.Id ? FormationReport.Fill(entry.Text, reportFields) : entry.Text));
            DockPanel.SetDock(copy, Dock.Right);
            actions.Children.Add(copy);
            header.Children.Add(actions);
            articleBar.Content = header;
            articleBar.Visibility = Visibility.Visible;

            if (entry.Id == FormationReport.Id)
            {
                header.Children.Add(TitleLine(entry.Title));
                AddFormationReport(content);
                return;
            }
            if (entry.Id == "duties")
            {
                header.Children.Add(TitleLine("Обязанности по должностям"));
                AddDuties(content, entry);
                return;
            }

            if (entry.Id == "ku3")
            {
                header.Children.Add(Label("Караульный устав · глава 3", accent, 11));
                header.Children.Add(TitleLine("КПП"));
                header.Children.Add(Label("Правила контрольно-пропускного режима", muted, 11));
                AddCheckpoint(header, content, entry);
                return;
            }
            if (entry.Id == "routes")
            {
                header.Children.Add(Label("Патрулирование", accent, 11));
                header.Children.Add(TitleLine("Маршруты"));
                header.Children.Add(Label("Старт и финиш у Форта Занкудо", muted, 11));
                AddPicture(content, entry, "Карта патрулирования", 215);
                var legend = new WrapPanel { Margin = new Thickness(0, 4, 0, 5) };
                var north = Label("▬  Северный маршрут", Brush(138, 198, 255), 11);
                north.Margin = new Thickness(0, 0, 12, 0);
                legend.Children.Add(north);
                legend.Children.Add(Label("▬  Южный маршрут", Brush(255, 163, 166), 11));
                content.Children.Add(legend);
                AddStructuredBody(content, entry);
                return;
            }

            header.Children.Add(TitleLine(entry.Id == "staff" ? "Личный состав" : entry.Title));
            if (entry.Id == "promotion")
                content.Children.Add(ActionButton("Подать отчёт на повышение", () => OpenPortal(PortalPage.Reports)));
            if (entry.Id == "novichkam")
            {
                AddStructuredBody(content, entry);
            }
            else if (entry.Id == "uniform")
            {
                AddPicture(content, entry, "Дресс-код подразделения", 320);
                AddStructuredBody(content, entry);
            }
            else if (entry.Id == "df-callsigns")
            {
                AddRegistryCover(content);
                content.Children.Add(Label(registryStatus, muted, 12));
                content.Children.Add(ActionButton("Зарегистрировать позывной  ↗", OpenCallsignForm));
                AddStructuredBody(content, entry);
            }
            else if (entry.Id == "tencodes" || entry.Id == "staff")
            {
                if (entry.Id == "staff")
                {
                    AddRegistryCover(content);
                    content.Children.Add(ActionButton("Активные позывные  →", () => Open("df-callsigns")));
                }
                else AddPicture(content, entry, "Памятка по тен-кодам", 195);
                AddStructuredBody(content, entry);
            }
            else
            {
                AddPicture(content, entry, entry.Title, 175);
                content.Children.Add(ReadingText(entry.Text));
            }
        }

        void AddCheckpoint(StackPanel header, StackPanel content, Entry entry)
        {
            var anchors = new Dictionary<string, FrameworkElement>();
            StackPanel section = null;
            StackPanel destination = content;
            string clause = "";
            bool linked = false;
            foreach (MaterialBlock block in Handbook.Blocks(entry.Markup))
            {
                Match number = ClauseNumber.Match(block.Text);
                if (block.Tag == "p" && number.Success)
                {
                    clause = number.Groups[1].Value;
                    if (clause == "3.5")
                    {
                        AddRouteLink(content);
                        linked = true;
                    }
                    section = new StackPanel();
                    destination = section;
                    Border card = Card(section);
                    anchors[clause] = card;
                    content.Children.Add(card);
                    int index;
                    string title = Int32.TryParse(number.Groups[2].Value, out index) && index > 0 && index <= ClauseTitles.Length
                        ? " · " + ClauseTitles[index - 1] : "";
                    section.Children.Add(SectionTitle(clause + title));
                    section.Children.Add(Label(block.Text.Substring(number.Length), readingInk, 0));
                }
                else if (section != null && clause == "3.1" && block.Tag == "h3" && checkpointExceptions == null)
                {
                    var details = new StackPanel { Margin = new Thickness(5, 4, 0, 2) };
                    details.Children.Add(Label(block.Text, readingInk, 0, true));
                    checkpointExceptions = new Expander { Header = "Кого пропускают без досмотра", Content = details,
                        IsExpanded = current.ShowExceptions, Foreground = ink, Background = buttonSurface,
                        Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(4) };
                    section.Children.Add(checkpointExceptions);
                    anchors["exceptions"] = checkpointExceptions;
                    destination = details;
                }
                else AddBlock(destination, block);
            }
            if (!linked) AddRouteLink(content);
            if (anchors.Count == 0) content.Children.Insert(0, Label(entry.Text, readingInk, 0));
            var links = new WrapPanel { Margin = new Thickness(0, 5, 0, 1) };
            AddJump(links, anchors, "3.1", "Досмотр");
            AddJump(links, anchors, "exceptions", "Исключения");
            AddJump(links, anchors, "3.4", "У ворот");
            header.Children.Add(links);
        }

        void AddJump(WrapPanel row, IDictionary<string, FrameworkElement> anchors, string key, string label)
        {
            FrameworkElement target;
            if (!anchors.TryGetValue(key, out target)) return;
            var jump = ActionButton(label, () =>
            {
                if (key == "exceptions" && checkpointExceptions != null) checkpointExceptions.IsExpanded = true;
                body.UpdateLayout();
                body.ScrollToVerticalOffset(Math.Max(0, body.VerticalOffset + target.TranslatePoint(new Point(), body).Y));
            });
            jump.Margin = new Thickness(0, 0, 4, 3);
            row.Children.Add(jump);
        }

        void AddRouteLink(StackPanel content)
        {
            var go = ActionButton("Карта маршрутов  →", () => Open("routes"));
            go.Margin = new Thickness(0, 0, 0, 6);
            content.Children.Add(go);
        }

        void AddStructuredBody(StackPanel content, Entry entry)
        {
            List<MaterialBlock> blocks = Handbook.Blocks(entry.Markup).ToList();
            if (entry.Id == "routes")
            {
                int reports = blocks.FindIndex(b => b.Text == "Доклады по рации");
                if (reports >= 0 && reports + 1 < blocks.Count && blocks[reports + 1].Tag == "table")
                {
                    AddBlock(content, blocks[reports]);
                    AddBlock(content, blocks[reports + 1]);
                    blocks.RemoveRange(reports, 2);
                }
            }
            foreach (MaterialBlock block in blocks) AddBlock(content, block);
            if (blocks.Count == 0) content.Children.Add(ReadingText(entry.Text));
        }

        TextBlock ReadingText(string text)
        {
            var line = Label(text, readingInk, 0);
            line.LineHeight = Math.Ceiling(preferences.TextSize * 1.48);
            line.LineStackingStrategy = LineStackingStrategy.MaxHeight;
            return line;
        }

        static readonly Regex ArticleLink = new Regex(@"<a\b[^>]*\bhref\s*=\s*[""']#([\w-]+)[""'][^>]*>(.*?)</a\s*>", RegexOptions.IgnoreCase | RegexOptions.Singleline);

        TextBlock ListText(string markup)
        {
            string plain = Handbook.Plain(markup);
            var line = ReadingText("");
            int start = 0;
            foreach (Match match in ArticleLink.Matches(markup))
            {
                string key = match.Groups[1].Value.ToLowerInvariant();
                string text = Handbook.Plain(match.Groups[2].Value);
                int index = plain.IndexOf(text, start, StringComparison.Ordinal);
                if (index < start || text.Length == 0 || Find(key) == null) continue;
                line.Inlines.Add(new Run(plain.Substring(start, index - start)));
                var link = new Hyperlink(new Run(text)) { Foreground = accent };
                link.Click += delegate { Open(key); };
                line.Inlines.Add(link);
                start = index + text.Length;
            }
            line.Inlines.Add(new Run(plain.Substring(start)));
            return line;
        }

        void AddBlock(StackPanel parent, MaterialBlock block)
        {
            if (block.Items != null)
            {
                for (int i = 0; i < block.Items.Length; i++)
                {
                    bool numbered = block.Tag == "ol";
                    var row = new DockPanel { Margin = new Thickness(0, 2, 0, 4) };
                    var marker = Label(numbered ? (i + 1).ToString("00") : "•", accent, numbered ? 12 : 15, true);
                    marker.Width = numbered ? 29 : 17;
                    marker.Margin = new Thickness(0, 2, 0, 0);
                    DockPanel.SetDock(marker, Dock.Left);
                    row.Children.Add(marker);
                    row.Children.Add(ListText(block.Items[i]));
                    if (numbered) parent.Children.Add(Card(row));
                    else parent.Children.Add(row);
                }
            }
            else if (block.Rows != null)
            {
                var table = new StackPanel();
                foreach (MaterialRow record in block.Rows)
                {
                    var row = new Grid { Margin = new Thickness(0, 0, 0, 2) };
                    int n = record.Cells.Length;
                    for (int index = 0; index < n; index++)
                    {
                        double weight = n == 3 ? (index == 1 ? 2 : 1) : 1;
                        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
                        var cell = Label(record.Cells[index], record.Header ? accent : readingInk, 0, record.Header);
                        cell.Margin = new Thickness(0, 2, 6, 3);
                        Grid.SetColumn(cell, index);
                        row.Children.Add(cell);
                    }
                    table.Children.Add(new Border { BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 0, .5), Child = row });
                }
                parent.Children.Add(Card(table));
            }
            else if (block.Text.Length > 0)
            {
                if (block.Tag == "h3" || block.Tag == "h4") parent.Children.Add(SectionTitle(block.Text));
                else
                {
                    var line = ReadingText(block.Text);
                    line.Margin = new Thickness(0, 4, 0, 4);
                    if (block.Tag == "div") parent.Children.Add(Card(line));
                    else parent.Children.Add(line);
                }
            }
        }

        TextBlock SectionTitle(string text)
        {
            var heading = Label(text, ink, preferences.TextSize + 3, true);
            heading.Margin = new Thickness(0, 10, 0, 6);
            return heading;
        }

        Border Card(UIElement content)
        {
            return new Border { Background = surface, BorderBrush = borderBrush, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 5, 8, 7),
                Margin = new Thickness(0, 0, 0, 6), Child = content };
        }

        void AddPicture(StackPanel content, Entry entry, string caption, double height)
        {
            if (entry.Picture == null) return;
            var picture = new Image { Source = entry.Picture, MaxHeight = height, Stretch = Stretch.Uniform };
            Button open = ActionButton("", () => ViewImage(entry, caption));
            AutomationProperties.SetName(open, caption + " — увеличить");
            open.Background = chrome;
            open.Padding = new Thickness(0);
            open.HorizontalAlignment = HorizontalAlignment.Center;
            open.Content = picture;
            open.Margin = new Thickness(0, 0, 0, 5);
            content.Children.Add(open);
            var zoom = ActionButton(entry.Id == "routes" ? "Увеличить карту" : "Увеличить · " + caption, () => ViewImage(entry, caption));
            if (entry.Id == "uniform")
                zoom.SetBinding(FrameworkElement.WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = open });
            zoom.Margin = new Thickness(0, 0, 0, 5);
            content.Children.Add(zoom);
        }

        void ViewImage(Entry entry, string caption)
        {
            if (pictureViewer != null) { pictureViewer.Activate(); return; }
            var viewer = new Window
            {
                Owner = this, Title = caption, Icon = BadgeArt.Value, Background = Brush(17, 17, 20), ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Topmost = Topmost,
                Width = Math.Min(SystemParameters.WorkArea.Width - 40, entry.Id == "tencodes" ? 900 : Math.Max(460, entry.Picture.PixelWidth + 38)),
                Height = Math.Min(SystemParameters.WorkArea.Height - 40, entry.Id == "tencodes" ? 690 : Math.Max(350, entry.Picture.PixelHeight + 85))
            };
            pictureViewer = viewer;
            viewer.SourceInitialized += delegate { SetDarkCaption(viewer); };
            UseDarkScrollBars(viewer);
            viewer.Closed += delegate { pictureViewer = null; };
            var root = new DockPanel { Margin = new Thickness(10) };
            var close = ActionButton("Закрыть", viewer.Close);
            close.IsCancel = true;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, 5, 0, 0);
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);
            if (entry.Id == "tencodes")
                root.Children.Add(new ScrollViewer { Content = TenCodeSheet(), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            else root.Children.Add(new Image { Source = entry.Picture, Stretch = Stretch.Uniform });
            viewer.Content = root;
            viewer.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { e.Handled = true; viewer.Close(); }
            };
            viewer.Show();
        }

        void UpdateStar(Button button, Entry entry)
        {
            bool saved = favorites.Contains(entry.Id);
            button.Content = saved ? "★" : "☆";
            button.Foreground = saved ? accent : ink;
            AutomationProperties.SetName(button, saved ? "Убрать из избранного" : "В избранное");
        }

        void ToggleFavorite(Entry entry, Button star)
        {
            bool added = favorites.Add(entry.Id);
            if (!added) favorites.Remove(entry.Id);
            try
            {
                Preferences.WriteFile(FavoritesPath, String.Join("\n", favorites));
                UpdateStar(star, entry);
            }
            catch (IOException)
            {
                if (added) favorites.Remove(entry.Id); else favorites.Add(entry.Id);
                status.Text = "Не удалось сохранить избранное";
            }
            catch (UnauthorizedAccessException)
            {
                if (added) favorites.Remove(entry.Id); else favorites.Add(entry.Id);
                status.Text = "Нет доступа к избранному";
            }
        }

        void Copy(string text)
        {
            try { Clipboard.SetText(text); status.Text = "Скопировано"; }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Буфер обмена занят"; }
        }
    }
}
