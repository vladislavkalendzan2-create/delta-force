using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DFOverlay
{
    internal sealed partial class OverlayWindow
    {
        static readonly string[,] GeneralCodes = {
            { "10-0", "Отмена" }, { "10-1", "Прибыл на ФЗ" }, { "10-2", "Покинул ФЗ" },
            { "10-3", "Радиомолчание" }, { "10-4", "Принято" }, { "10-5", "Занят" },
            { "10-6", "Не принято" }, { "10-7", "Конец связи" }, { "10-8", "Ожидайте" },
            { "10-20", "Местоположение" }, { "10-40", "Скопление людей" },
            { "10-43", "Подробная информация" }, { "10-70", "Запрос поддержки" },
            { "10-77", "Расчётное время прибытия" }, { "10-99", "Ситуация урегулирована" }
        };
        static readonly string[,] AirCodes = {
            { "5-01", "Запрос взлёта" }, { "5-02", "Взлёт разрешён" },
            { "5-03", "Взлёт запрещён" }, { "5-04", "Запрос посадки" }
        };
        static readonly string[,] PatrolCodes = {
            { "10-21", "Начал патруль" }, { "10-22", "Закончил патруль" },
            { "10-23", "Запрос поддержки" }, { "10-24", "Состояние стабильное" }
        };

        static Border CodeGroup(string name, string[,] entries)
        {
            var list = new StackPanel();
            var title = Label(name, ink, 19, true);
            list.Children.Add(new Border { Child = title, Padding = new Thickness(12, 0, 0, 0),
                BorderBrush = accent, BorderThickness = new Thickness(3, 0, 0, 0), Margin = new Thickness(0, 0, 0, 10) });
            for (int i = 0; i < entries.GetLength(0); i++)
            {
                var row = new DockPanel { Margin = new Thickness(3, 0, 3, 0) };
                var code = Label(entries[i, 0], accent, 14, true);
                code.FontFamily = new FontFamily("Consolas");
                code.VerticalAlignment = VerticalAlignment.Center;
                code.Width = 64;
                DockPanel.SetDock(code, Dock.Left);
                row.Children.Add(code);
                row.Children.Add(Label(entries[i, 1], ink, 14));
                list.Children.Add(new Border { Child = row, Padding = new Thickness(0, 4, 0, 4),
                    BorderBrush = borderBrush, BorderThickness = new Thickness(0, 0, 0, i + 1 == entries.GetLength(0) ? 0 : .5) });
            }
            return new Border { Child = list, Background = buttonSurface, BorderBrush = borderBrush,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(13) };
        }

        static FrameworkElement TenCodeSheet()
        {
            var sheet = new StackPanel { Background = portalBase, UseLayoutRounding = true };
            sheet.Children.Add(IllustratedHeading(FortArt.Value, "DELTA FORCE   /   РАДИОСВЯЗЬ", "Тен-коды", 108));
            var grid = new Grid { Margin = new Thickness(12) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            var sideColumn = new ColumnDefinition { Width = new GridLength(0) };
            grid.ColumnDefinitions.Add(sideColumn);
            var general = CodeGroup("Общие тен-коды", GeneralCodes);
            var groups = new StackPanel();
            var air = CodeGroup("Воздух", AirCodes);
            air.Margin = new Thickness(0, 0, 0, 12);
            groups.Children.Add(air);
            groups.Children.Add(CodeGroup("Патруль", PatrolCodes));
            Grid.SetRow(groups, 1);
            groups.Margin = new Thickness(0, 12, 0, 0);
            grid.Children.Add(general);
            grid.Children.Add(groups);
            sheet.Children.Add(grid);
            grid.SizeChanged += delegate
            {
                bool wide = grid.ActualWidth >= 610;
                sideColumn.Width = wide ? new GridLength(.88, GridUnitType.Star) : new GridLength(0);
                Grid.SetColumn(groups, wide ? 1 : 0);
                Grid.SetRow(groups, wide ? 0 : 1);
                groups.Margin = wide ? new Thickness(12, 0, 0, 0) : new Thickness(0, 12, 0, 0);
            };
            return sheet;
        }
    }
}
