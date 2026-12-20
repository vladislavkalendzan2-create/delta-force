using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace DFOverlay
{
    internal static class FormationReport
    {
        internal const string Id = "df-formation-report";
        internal const string Title = "Доклад на построении";
        internal const string ActivityHint = "Укажите только то, что действительно проходило: специальные операции, стрелковые тренировки или тренировки по движению в колонне.";
        internal static readonly string[,] Sections = {
            { "Обращение", "Приветствую, [обращение]! Разрешите начать доклад?" },
            { "Построение", "По вашему приказу подразделение Delta Force построено. В строю — [численность], включая меня." },
            { "Работа за день", "Сегодня подразделение работало [режим работы].\n[мероприятия]" },
            { "Отсутствующие и конфликты", "Отсутствующие без разрешения: [отсутствующие]. Конфликты внутри подразделения: [внутри подразделения]. Конфликты между подразделениями: [между подразделениями]." },
            { "Завершение", "Докладывал: [звание], [имя и фамилия]. Доклад окончен." }
        };
        internal static readonly string[,] Fields = {
            { "обращение", "К кому обращаетесь" }, { "численность", "Численность вместе с вами (например, 12 человек)" },
            { "режим работы", "Режим работы (например, в штатном режиме)" }, { "мероприятия", "Мероприятия за день (необязательно)" },
            { "отсутствующие", "Отсутствующие без разрешения" }, { "внутри подразделения", "Конфликты внутри подразделения" },
            { "между подразделениями", "Конфликты между подразделениями" }, { "звание", "Ваше звание" }, { "имя и фамилия", "Ваши имя и фамилия" }
        };
        internal static readonly Regex Slot = new Regex(@"\[([^\]]+)\]");
        internal static string Template { get { return String.Join("\n\n", Enumerable.Range(0, Sections.GetLength(0)).Select(i => Sections[i, 1])); } }
        internal static string Value(string key, IDictionary<string, string> values)
        {
            string value;
            if (values.TryGetValue(key, out value) && !String.IsNullOrWhiteSpace(value)) return value.Trim();
            return key == "мероприятия" ? "" : "[" + key + "]";
        }
        internal static string Fill(string text, IDictionary<string, string> values)
        {
            return Regex.Replace(Slot.Replace(text, m => Value(m.Groups[1].Value, values)), @"\n{3,}", "\n\n").Trim();
        }
    }

    internal sealed partial class OverlayWindow
    {
        readonly Dictionary<string, string> reportFields = new Dictionary<string, string>();
        bool editingReport;

        void AddFormationReport(StackPanel content)
        {
            var toggle = ActionButton(editingReport ? "Посмотреть доклад" : "Заполнить под себя", () =>
            {
                editingReport = !editingReport;
                current.Offset = 0;
                Render();
            });
            content.Children.Add(toggle);
            if (editingReport)
            {
                for (int i = 0; i < FormationReport.Fields.GetLength(0); i++)
                {
                    string key = FormationReport.Fields[i, 0], label = FormationReport.Fields[i, 1], initial;
                    content.Children.Add(SectionTitle(label));
                    var field = new TextBox { Text = reportFields.TryGetValue(key, out initial) ? initial : "",
                        Foreground = ink, Background = buttonSurface, CaretBrush = ink, BorderBrush = borderBrush,
                        Padding = new Thickness(7), TextWrapping = TextWrapping.Wrap };
                    AutomationProperties.SetName(field, label);
                    field.TextChanged += delegate { reportFields[key] = field.Text; };
                    content.Children.Add(field);
                    if (key == "мероприятия") content.Children.Add(Label(FormationReport.ActivityHint, muted, 12));
                }
                return;
            }
            for (int i = 0; i < FormationReport.Sections.GetLength(0); i++)
            {
                content.Children.Add(SectionTitle(FormationReport.Sections[i, 0]));
                string template = FormationReport.Sections[i, 1];
                var line = ReadingText("");
                int pos = 0;
                foreach (Match slot in FormationReport.Slot.Matches(template))
                {
                    string value = FormationReport.Value(slot.Groups[1].Value, reportFields);
                    string lead = template.Substring(pos, slot.Index - pos);
                    line.Inlines.Add(new Run(value.Length == 0 ? lead.TrimEnd() : lead));
                    line.Inlines.Add(new Run(value) { Foreground = accent, FontWeight = FontWeights.SemiBold });
                    pos = slot.Index + slot.Length;
                }
                line.Inlines.Add(new Run(template.Substring(pos)));
                content.Children.Add(Card(line));
            }
        }

        void AddDuties(StackPanel content, Entry entry)
        {
            const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.Singleline;
            string markup = Regex.Replace(entry.Markup, @"<span\b[^>]*class=[""']df-role[""'][^>]*>(.*?)</span>", "<h4>$1</h4>", options);
            markup = Regex.Replace(markup, @"class=[""']classified-warning[""']", "class=\"df-note\"", options);
            StackPanel group = content;
            foreach (var block in Handbook.Blocks(markup))
            {
                if (block.Tag == "div")
                {
                    string warning = Regex.Replace(block.Text, @"^[\s⚠\uFE0F]*Внимание\s*:\s*", "", options);
                    var box = new StackPanel();
                    box.Children.Add(Label("Внимание", accent, 14, true));
                    box.Children.Add(ReadingText(warning));
                    content.Children.Add(new Border { Child = box, Background = buttonSurface, BorderBrush = accent,
                        BorderThickness = new Thickness(3, 0, 0, 0), Padding = new Thickness(10), Margin = new Thickness(0, 2, 0, 8) });
                }
                else if (block.Tag == "h4")
                {
                    group = new StackPanel();
                    content.Children.Add(Card(group));
                    group.Children.Add(Label(block.Text, accent, 12, true));
                }
                else if (block.Tag == "h3") group.Children.Add(SectionTitle(Regex.Replace(block.Text, @"^[^\p{L}\p{N}]+", "")));
                else if (block.Items != null)
                {
                    foreach (var item in block.Items)
                    {
                        var title = Regex.Match(item, @"^\s*<strong>(.*?)</strong>\s*(?:—\s*)?", options);
                        var row = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
                        if (title.Success) row.Children.Add(Label(Handbook.Plain(title.Groups[1].Value), ink, 0, true));
                        row.Children.Add(ReadingText(Handbook.Plain(item.Substring(title.Length))));
                        group.Children.Add(new Border { Child = row, BorderBrush = borderBrush, BorderThickness = new Thickness(0, .5, 0, 0) });
                    }
                }
                else if (block.Tag == "p" && block.Text.StartsWith("Раздел обновлён", StringComparison.Ordinal))
                    content.Children.Add(Label(block.Text, muted, 12));
                else AddBlock(group, block);
            }
            if (content.Children.Count == 0) content.Children.Add(ReadingText(entry.Text));
        }
    }
}
