using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.VisualBasic.FileIO;

namespace DFOverlay
{
    internal static class RegistryFeed
    {
        internal const string Url = "https://docs.google.com/spreadsheets/d/1-pv5_lKtQHuTZ-LvHt_IeN6LzIj1vzhqNcoAz2d5WJs/gviz/tq?tqx=out:csv&sheet=%D0%A0%D0%95%D0%95%D0%A1%D0%A2%D0%A0&headers=1&range=A%3AC";
        static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
        static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

        internal static async Task<string> Download()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            byte[] bytes = await Client.GetByteArrayAsync(Url).ConfigureAwait(false);
            return Parse(Handbook.Utf8.GetString(bytes));
        }

        internal static string Parse(string csv)
        {
            var records = new List<string[]>();
            var ids = new HashSet<string>();
            using (var parser = new TextFieldParser(new StringReader(csv.TrimStart('\uFEFF'))))
            {
                parser.SetDelimiters(",");
                string[] header = parser.ReadFields();
                if (header == null) throw new InvalidDataException();
                string[] fields = { "СТАТИК", "ИМЯ", "ПОЗЫВНОЙ" };
                int[] columns = fields.Select(f => Array.FindIndex(header, h => String.Equals(h.Trim(), f, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (columns.Contains(-1)) throw new InvalidDataException("Изменились столбцы реестра позывных.");
                while (!parser.EndOfData)
                {
                    string[] row = parser.ReadFields();
                    if (row == null || row.All(String.IsNullOrWhiteSpace)) continue;
                    if (row.Length <= columns.Max()) throw new InvalidDataException();
                    string id = row[columns[0]].Trim();
                    string name = row[columns[1]].Trim();
                    string call = Regex.Replace(row[columns[2]].Normalize(NormalizationForm.FormKC).Trim(), @"\s+", " ").ToLowerInvariant();
                    if (!Regex.IsMatch(id, @"^[0-9]{1,12}$") || call.Length == 0 || !ids.Add(id)) throw new InvalidDataException("Некорректная строка реестра.");
                    records.Add(new[] { Char.ToUpperInvariant(call[0]) + call.Substring(1), name, id });
                }
            }
            if (records.Count == 0) throw new InvalidDataException("Пустой реестр. Сохранены предыдущие данные.");
            var html = new StringBuilder();
            html.AppendFormat("<h3>Зарегистрировано: {0}</h3><table><tr><th>Позывной</th><th>Имя</th><th>Игровой ID</th></tr>", records.Count);
            foreach (var row in records.OrderBy(r => r[0][0] < 128 ? 1 : 0).ThenBy(r => r[0], StringComparer.Create(Russian, true)))
                html.AppendFormat("<tr><td>{0}</td><td>{1}</td><td>#{2}</td></tr>", WebUtility.HtmlEncode(row[0]), WebUtility.HtmlEncode(row[1]), row[2]);
            return html.Append("</table>").ToString();
        }
    }

    internal sealed partial class OverlayWindow
    {
        readonly DispatcherTimer registryTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        static readonly string RegistryCache = Path.Combine(Preferences.Folder, "active-callsigns.html");
        Entry syncedRegistry;
        Entry CurrentRegistry { get { return syncedRegistry ?? Handbook.CallsignRegistry.Value; } }
        string registryStatus = "Встроенная копия реестра";
        bool readingRegistry;
        ScrollViewer registryPoster;
        Window registryWindow;

        async void StartRegistryUpdates()
        {
            try
            {
                if (File.Exists(RegistryCache))
                {
                    string cached = File.ReadAllText(RegistryCache, Handbook.Utf8);
                    if (cached.StartsWith("<h3>Зарегистрировано: ") && cached.EndsWith("</table>"))
                        ApplyRegistry(cached, "Сохранённая копия · " + File.GetLastWriteTime(RegistryCache).ToString("dd.MM HH:mm"));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (DecoderFallbackException) { }
            registryTimer.Tick += async delegate { await SyncRegistry(); };
            registryTimer.Start();
            await SyncRegistry();
        }

        async Task SyncRegistry()
        {
            if (readingRegistry || closing) return;
            readingRegistry = true;
            try
            {
                string markup = await RegistryFeed.Download();
                if (closing) return;
                try { Preferences.WriteFile(RegistryCache, markup); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                ApplyRegistry(markup, "Сверено с таблицей · " + DateTime.Now.ToString("HH:mm"));
            }
            catch (Exception)
            {
                if (!closing) ApplyRegistry(CurrentRegistry.Markup, "Таблица недоступна · показана последняя копия");
            }
            finally { readingRegistry = false; }
        }

        void ReplaceRegistryEntry()
        {
            int index = materials.FindIndex(e => e.Id == "df-callsigns");
            if (index >= 0) materials[index] = CurrentRegistry;
        }

        void ApplyRegistry(string markup, string statusText)
        {
            bool changed = markup != CurrentRegistry.Markup;
            if (!changed && registryStatus == statusText) return;
            registryStatus = statusText;
            if (changed) syncedRegistry = Handbook.RegistryEntry(markup);
            ReplaceRegistryEntry();
            if ((current.Page == Page.Article && current.Key == "df-callsigns") || (changed && current.Page == Page.Search))
            {
                Remember();
                Render();
            }
            if (portalWindow != null && registryPortalScroll != null)
            {
                double offset = registryPortalScroll.VerticalOffset;
                selectPortalPage(visiblePortalPage);
                registryPortalScroll.UpdateLayout();
                registryPortalScroll.ScrollToVerticalOffset(offset);
            }
            if (changed && registryPoster != null) RenderRegistryPoster();
        }

        void AddRegistryCover(StackPanel content)
        {
            var cover = ActionButton("", ShowRegistryPoster);
            cover.Content = IllustratedHeading(CommandArt.Value, "DELTA FORCE", "Открыть плакат позывных", 95);
            cover.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            cover.Padding = new Thickness(0);
            cover.Margin = new Thickness(0, 0, 0, 6);
            AutomationProperties.SetName(cover, "Открыть плакат позывных");
            content.Children.Add(cover);
        }

        void RenderRegistryPoster()
        {
            var panel = new StackPanel { Margin = new Thickness(16) };
            panel.Children.Add(IllustratedHeading(CommandArt.Value, "DELTA FORCE", "Активные позывные", 130));
            AddStructuredBody(panel, CurrentRegistry);
            registryPoster.Content = panel;
        }

        void ShowRegistryPoster()
        {
            if (registryWindow != null) { registryWindow.Activate(); return; }
            registryPoster = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            registryWindow = new Window { Title = "Активные позывные DF", Owner = portalWindow ?? this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = chrome, Topmost = Topmost,
                Width = Math.Min(680, SystemParameters.WorkArea.Width), Height = Math.Min(760, SystemParameters.WorkArea.Height),
                Content = registryPoster, Icon = BadgeArt.Value };
            UseDarkScrollBars(registryWindow);
            registryWindow.Closed += delegate { registryWindow = null; registryPoster = null; };
            registryWindow.PreviewKeyDown += delegate(object sender, System.Windows.Input.KeyEventArgs e) {
                if (e.Key == System.Windows.Input.Key.Escape) { e.Handled = true; registryWindow.Close(); } };
            RenderRegistryPoster();
            registryWindow.Show();
        }
    }
}
