using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// سجلات المخزون: a page of its own for reading the shelf's history - every movement with the
    /// material, the kind, the quantity, the balance it left behind and the reason, filtered by
    /// date, kind and text. No inner tabs.
    /// </summary>
    public partial class StockLogView : UserControl
    {
        private static readonly string[][] Kinds = new string[][]
        {
            new[] { "", "كل الأنواع" },
            new[] { "sale", "بيع" },
            new[] { "return", "استرجاع" },
            new[] { "purchase", "توريد" },
            new[] { "purchase_return", "مرتجع مشتريات" },
            new[] { "consumption", "استهلاك" },
            new[] { "count", "جرد" },
            new[] { "adjust", "تعديل" }
        };

        private bool _loading;

        public StockLogView()
        {
            InitializeComponent();
            _loading = true;
            foreach (var kind in Kinds) KindBox.Items.Add(kind[1]);
            KindBox.SelectedIndex = 0;
            var today = BusinessDate.Today(DateTime.Now);
            FromBox.Text = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ToBox.Text = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _loading = false;
            Loaded += (s, e) => Refresh();
        }

        private string From { get { return (FromBox.Text ?? "").Trim(); } }
        private string To { get { return (ToBox.Text ?? "").Trim(); } }
        private string Search { get { return (SearchBox.Text ?? "").Trim(); } }

        private string Kind
        {
            get
            {
                var index = KindBox.SelectedIndex;
                return index > 0 && index < Kinds.Length ? Kinds[index][0] : "";
            }
        }

        public void Refresh()
        {
            if (RowsPanel == null) return;
            if (string.IsNullOrWhiteSpace(FromBox.Text)) FromBox.Text = BusinessDate.Key();
            if (string.IsNullOrWhiteSpace(ToBox.Text)) ToBox.Text = BusinessDate.Key();

            RowsPanel.Children.Clear();
            var search = Search;
            var kind = Kind;
            var from = From;
            var to = To;

            var moves = StockMoveRepo.Recent(2000)
                .Where(m => string.IsNullOrEmpty(from) || string.CompareOrdinal(m.BusinessDate, from) >= 0)
                .Where(m => string.IsNullOrEmpty(to) || string.CompareOrdinal(m.BusinessDate, to) <= 0)
                .Where(m => kind.Length == 0 || string.Equals(m.Kind, kind, StringComparison.OrdinalIgnoreCase))
                .Where(m => search.Length == 0
                    || (m.MaterialName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (m.Reason ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (m.KindLabel ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            HintText.Text = "من " + from + " إلى " + to;
            CountText.Text = moves.Count == 0
                ? "لا توجد حركة مخزون في هذه الفترة."
                : ArabicWords.Moves(moves.Count) + " · " + moves.Select(m => m.MaterialId).Distinct().Count().ToString(CultureInfo.InvariantCulture) + " مادة";

            if (moves.Count == 0)
            {
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركة في هذه الفترة. غيّر التاريخ أو النوع، أو نفّذ جردًا من صفحة الجرد السريع.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            RowsPanel.Children.Add(Row(new[] { "التاريخ", "المادة", "النوع", "الكمية", "الرصيد", "البيان" }, true));
            foreach (var move in moves)
                RowsPanel.Children.Add(Row(new[]
                {
                    move.CreatedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    move.MaterialName ?? "",
                    move.KindLabel,
                    (move.Delta > 0 ? "+" : "") + Money.Format(move.Delta) + (string.IsNullOrWhiteSpace(move.Unit) ? "" : " " + move.Unit),
                    Money.Format(move.Balance),
                    move.Reason ?? ""
                }, false));
            ListRows.Shade(RowsPanel);
        }

        private Grid Row(string[] cells, bool header)
        {
            var widths = new[] { 118, 90, 74, 76, 92 };
            var grid = new Grid { Margin = new Thickness(0, header ? 0 : 2, 0, header ? 6 : 2) };
            for (var i = 0; i < cells.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == cells.Length - 1
                        ? new GridLength(1, GridUnitType.Star)
                        : new GridLength(widths[Math.Min(i, widths.Length - 1)])
                });

            for (var i = 0; i < cells.Length; i++)
            {
                var brush = header ? "MutedBrush" : "TextBrush";
                if (!header && i == 3)
                    brush = cells[i].StartsWith("-") ? "DangerBrush" : "SuccessBrush";

                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 || i == 1 || i == cells.Length - 1 ? TextAlignment.Right : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(brush)
                };
                Grid.SetColumn(text, i);
                grid.Children.Add(text);
            }
            return grid;
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

        private void Kind_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

    }
}
