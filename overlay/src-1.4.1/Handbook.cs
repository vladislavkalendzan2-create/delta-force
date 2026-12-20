using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace DFOverlay
{
    internal sealed class Entry
    {
        public string Id, Title, Text, Markup;
        public BitmapSource Picture;
        internal string SearchTitle, SearchText;
    }

    internal static class Handbook
    {
        const RegexOptions Html = RegexOptions.IgnoreCase | RegexOptions.Singleline;
        static readonly Regex Section = new Regex(@"<section\b([^>]*)>(.*?)</section>", Html);
        static readonly Regex SectionId = new Regex(@"\bid\s*=\s*[""']([^""']+)[""']", Html);
        static readonly Regex Heading = new Regex(@"<h[23][^>]*>(.*?)</h[23]>", Html);
        static readonly Regex Navigation = new Regex(@"<a\b[^>]*class=[""'](?:df-back-home|up)[""'][^>]*>.*?</a>", Html);
        static readonly Regex DataSource = new Regex(@"<img\b[^>]*src\s*=\s*[""']data:image/[^;""']+;base64,([^""']+)[""']", Html);
        static readonly Regex Block = new Regex(
            @"<(?<tag>h[34]|p|ul|ol|table)\b[^>]*>(?<content>.*?)</\k<tag>\s*>|<(?<tag>div)\b[^>]*\bclass=[""'](?:df-)?note[""'][^>]*>(?<content>.*?)</div\s*>", Html);
        static readonly Regex ListItem = new Regex(@"<li\b[^>]*>(.*?)</li\s*>", Html);
        static readonly Regex TableRow = new Regex(@"<tr\b[^>]*>(.*?)</tr\s*>", Html);
        static readonly Regex Cell = new Regex(@"<t[dh]\b[^>]*>(.*?)</t[dh]\s*>", Html);
        static readonly Regex SearchChars = new Regex(@"[^\p{L}\p{N}]+");
        static readonly string[] Required = { "tencodes", "ch1", "ku3", "staff", "duties", "uniform", "novichkam", "routes" };
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);
        public const string UpdateUrl = "https://raw.githubusercontent.com/vladislavkalendzan2-create/delta-force/main/index.html";
        static readonly Lazy<string> UniformMarkup = new Lazy<string>(() => ReadResourceText("uniform.html"));
        static readonly Lazy<string> StaffMarkup = new Lazy<string>(() => ReadResourceText("staff.html"));
        internal static readonly Lazy<Entry> CallsignRegistry = new Lazy<Entry>(() => RegistryEntry(ReadResourceText("callsigns.html")));

        internal static Entry RegistryEntry(string markup)
        {
            const string title = "Активные позывные DF";
            string text = Plain(markup);
            return new Entry { Id = "df-callsigns", Title = title, Markup = markup, Text = text,
                SearchTitle = Normalize(title), SearchText = Normalize(text) };
        }

        public static List<Entry> Load(string cachePath, string legacyFile)
        {
            foreach (string path in new[] { cachePath, legacyFile })
            {
                try { if (File.Exists(path)) return Parse(File.ReadAllText(path, Utf8)); }
                catch (InvalidDataException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (DecoderFallbackException) { }
            }
            return Parse(ReadResourceText("index.html"));
        }

        public static List<Entry> Parse(string html)
        {
            if (String.IsNullOrEmpty(html) || html.IndexOf('\uFFFD') >= 0 || html.Contains("РњР"))
                throw new InvalidDataException("Справочник имеет неверную кодировку.");

            var entries = new List<Entry>();
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match section in Section.Matches(html))
            {
                Match id = SectionId.Match(section.Groups[1].Value);
                if (!id.Success) continue;
                string key = id.Groups[1].Value.ToLowerInvariant();
                if (key == "portalhome" || key == "intro" || key == "df-callsigns" || key == FormationReport.Id || ids.Contains(key)) continue;
                string markup = section.Groups[2].Value;
                Match heading = Heading.Match(markup);
                if (!heading.Success) continue;
                string title = Plain(heading.Groups[1].Value);
                if (key == "staff") markup = StaffMarkup.Value;
                else if (key == "uniform") markup = UniformMarkup.Value;
                else markup = Navigation.Replace(markup.Remove(heading.Index, heading.Length), " ");
                BitmapSource picture = key == "staff" ? CallsignRegistry.Value.Picture : ReadImage(key, markup);
                markup = Regex.Replace(markup, @"data:image/[^""']+", "", Html);
                string body = Plain(markup);
                if (title.Length == 0 || (body.Length == 0 && picture == null)) continue;
                ids.Add(key);
                var entry = new Entry { Id = key, Title = title, Text = body, Markup = markup, Picture = picture,
                    SearchTitle = Normalize(title), SearchText = Normalize(body) };
                entries.Add(entry);
            }
            if (Required.Any(id => !ids.Contains(id)))
                throw new InvalidDataException("В справочнике отсутствуют нужные разделы.");
            entries.Add(CallsignRegistry.Value);
            string reportText = FormationReport.Template;
            entries.Add(new Entry { Id = FormationReport.Id, Title = FormationReport.Title, Text = reportText,
                SearchTitle = Normalize(FormationReport.Title), SearchText = Normalize(reportText + " " + FormationReport.ActivityHint) });
            return entries;
        }

        static Stream Resource(string name)
        {
            return Assembly.GetExecutingAssembly().GetManifestResourceStream("DFOverlay." + name);
        }

        static string ReadResourceText(string name)
        {
            using (Stream source = Resource(name))
            using (var reader = new StreamReader(source, Utf8))
                return reader.ReadToEnd();
        }

        static BitmapSource ReadImage(string id, string markup)
        {
            try
            {
                using (Stream supplied = Resource(id + ".png"))
                {
                    if (supplied != null) return DecodePicture(supplied);
                }
                Match embedded = DataSource.Match(markup);
                if (embedded.Success)
                    using (var stream = new MemoryStream(Convert.FromBase64String(embedded.Groups[1].Value)))
                        return DecodePicture(stream);
            }
            catch (FormatException) { }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            catch (IOException) { }
            return null;
        }

        internal static BitmapSource LoadArtwork(string name)
        {
            using (Stream stream = Resource(name + ".jpg")) return DecodePicture(stream);
        }

        static BitmapSource DecodePicture(Stream stream)
        {
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = stream;
            picture.EndInit();
            picture.Freeze();
            return picture;
        }

        public static string Plain(string html)
        {
            html = Regex.Replace(html, @"<(script|style)\b[^>]*>.*?</\1>", "", Html);
            html = Regex.Replace(html, @"<(br|/p|/li|/tr|/h[1-6]|/div|/section|/ul|/ol|/blockquote)\b[^>]*>", "\n", Html);
            html = Regex.Replace(html, @"<[^>]+>", " ");
            html = WebUtility.HtmlDecode(html);
            html = Regex.Replace(html, @"[\t\u00a0 ]+", " ");
            html = Regex.Replace(html, @" *\r?\n *", "\n");
            return Regex.Replace(html, @"\n{3,}", "\n\n").Trim();
        }

        public static IEnumerable<Entry> Search(IEnumerable<Entry> entries, string query)
        {
            string normalized = Normalize(query);
            if (normalized.Length == 0) return Enumerable.Empty<Entry>();
            string[] words = normalized.Split(' ').Distinct().ToArray();
            return entries.Where(e => words.All(word => e.SearchTitle.Contains(word) || e.SearchText.Contains(word)))
                .OrderByDescending(e => e.SearchTitle == normalized)
                .ThenByDescending(e => e.SearchTitle.Contains(normalized))
                .ThenByDescending(e => words.Count(word => e.SearchTitle.Contains(word)))
                .ThenByDescending(e => e.SearchText.Contains(normalized));
        }

        static string Normalize(string value)
        {
            return SearchChars.Replace(value.ToLowerInvariant().Replace('ё', 'е'), " ").Trim();
        }

        public static IEnumerable<MaterialBlock> Blocks(string markup)
        {
            markup = Regex.Replace(markup, @"<figure\b[^>]*>.*?</figure\s*>", "", Html);
            foreach (Match raw in Block.Matches(markup))
            {
                string tag = raw.Groups["tag"].Value.ToLowerInvariant();
                string contents = raw.Groups["content"].Value;
                var block = new MaterialBlock { Tag = tag, Text = Plain(contents) };
                if (tag == "ul" || tag == "ol")
                    block.Items = ListItem.Matches(contents).Cast<Match>().Select(m => m.Groups[1].Value).ToArray();
                if (tag == "table")
                    block.Rows = TableRow.Matches(contents).Cast<Match>().Select(m => new MaterialRow
                    {
                        Header = Regex.IsMatch(m.Groups[1].Value, @"<th\b", Html),
                        Cells = Cell.Matches(m.Groups[1].Value).Cast<Match>().Select(c => Plain(c.Groups[1].Value)).ToArray()
                    }).Where(row => row.Cells.Length > 0).ToArray();
                yield return block;
            }
        }
    }

    internal sealed class MaterialBlock
    {
        public string Tag, Text;
        public string[] Items;
        public MaterialRow[] Rows;
    }

    internal sealed class MaterialRow
    {
        public bool Header;
        public string[] Cells;
    }
}
