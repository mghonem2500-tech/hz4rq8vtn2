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
    /// تقرير الورديات: a page of its own, not a tab. Every figure is read from the shift row and the
    /// sales, expenses and manager-receipt tables that the screens write, so any number here can be
    /// opened and checked on its own page. A period with nothing in it says so.
    /// </summary>
    public partial class ShiftReportView : UserControl
    {
        private bool _loading;

        public ShiftReportView()
        {
            InitializeComponent();
            _loading = true;
            StatusBox.Items.Add("الكل");
            StatusBox.Items.Add("مفتوحة");
            StatusBox.Items.Add("مغلقة");
            StatusBox.SelectedIndex = 0;
            var today = BusinessDate.Today(DateTime.Now);
            FromBox.Text = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ToBox.Text = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _loading = false;
            Loaded += (s, e) => Refresh();
        }

        private string From { get { return (FromBox.Text ?? "").Trim(); } }
        private string To { get { return (ToBox.Text ?? "").Trim(); } }
        private string Cashier { get { return (CashierBox.Text ?? "").Trim(); } }

        private string Status
        {
            get
            {
                if (StatusBox.SelectedIndex == 1) return "open";
                if (StatusBox.SelectedIndex == 2) return "closed";
                return null;
            }
        }

        public void Refresh()
        {
            if (Body == null) return;
            if (string.IsNullOrWhiteSpace(FromBox.Text)) FromBox.Text = BusinessDate.Key();
            if (string.IsNullOrWhiteSpace(ToBox.Text)) ToBox.Text = BusinessDate.Key();

            Body.Children.Clear();
            PeriodText.Text = "من " + From + " إلى " + To;

            var shifts = ReportRepo2.ShiftsIn(From, To, Cashier, Status);

            decimal sales = 0m, returns = 0m, cash = 0m, transfer = 0m, expenses = 0m, difference = 0m;
            foreach (var shift in shifts)
            {
                sales += shift.Sales;
                returns += shift.Returns;
                cash += shift.Cash;
                transfer += shift.Transfer;
                expenses += shift.Expenses;
                if (shift.Closed) difference += shift.Difference;
            }

            Figures(new string[][]
            {
                new[] { "الورديات", shifts.Count.ToString(CultureInfo.InvariantCulture) },
                new[] { "المبيعات", Money.FormatWithCurrency(sales) },
                new[] { "المرتجعات", Money.FormatWithCurrency(returns) },
                new[] { "النقدي", Money.FormatWithCurrency(cash) },
                new[] { "التحويل", Money.FormatWithCurrency(transfer) },
                new[] { "المصروفات", Money.FormatWithCurrency(expenses) },
                new[] { "صافي فروق الدرج", Money.FormatWithCurrency(difference) }
            });

            var detail = new List<string[]>();
            foreach (var shift in shifts)
            {
                detail.Add(new[]
                {
                    shift.BusinessDate + " · " + shift.CashierName,
                    shift.Closed ? "مغلقة" : "مفتوحة",
                    Clock(shift.StartTime),
                    shift.Closed ? Clock(shift.EndTime) : "—",
                    Money.FormatWithCurrency(shift.StartCash),
                    Money.FormatWithCurrency(shift.Sales),
                    Money.FormatWithCurrency(shift.Returns),
                    Money.FormatWithCurrency(shift.Cash),
                    Money.FormatWithCurrency(shift.Transfer),
                    Money.FormatWithCurrency(shift.Expenses)
                });
            }
            Table("تفاصيل الورديات", new[] { "الوردية", "الحالة", "الفتح", "الإغلاق", "رصيد البداية", "المبيعات", "المرتجعات", "النقدي", "التحويل", "المصروفات" },
                detail, new double[] { 54, 54, 64, 80, 92, 90, 88, 88, 88 },
                "لا توجد ورديات في هذه الفترة. غيّر التاريخ أو افتح وردية من صفحة الوردية.");

            var closed = new List<string[]>();
            foreach (var shift in shifts.Where(s => s.Closed))
            {
                closed.Add(new[]
                {
                    shift.BusinessDate + " · " + shift.CashierName,
                    Money.FormatWithCurrency(shift.CountedCash),
                    Money.FormatWithCurrency(shift.ExpectedCash),
                    Money.FormatWithCurrency(shift.Difference)
                });
            }
            Table("عدّ الدرج والفروق", new[] { "الوردية", "العدّ", "المتوقع", "الفرق" }, closed,
                new double[] { 90, 90, 90 }, "لا توجد ورديات مغلقة في هذه الفترة، فلا عدّ ولا فرق بعد.");

            var byCashier = new List<string[]>();
            foreach (var group in shifts
                .GroupBy(s => new { s.CashierName, s.BusinessDate })
                .OrderByDescending(g => g.Key.BusinessDate)
                .ThenByDescending(g => g.Sum(s => s.Sales)))
            {
                byCashier.Add(new[]
                {
                    group.Key.CashierName,
                    group.Key.BusinessDate,
                    group.Count().ToString(CultureInfo.InvariantCulture),
                    Money.FormatWithCurrency(group.Sum(s => s.Sales)),
                    Money.FormatWithCurrency(group.Sum(s => s.Expenses)),
                    Money.FormatWithCurrency(group.Where(s => s.Closed).Sum(s => s.Difference))
                });
            }
            Table("أداء الكاشيرين باليوم", new[] { "الكاشير", "اليوم", "الورديات", "المبيعات", "المصروفات", "صافي الفرق" },
                byCashier, new double[] { 78, 54, 90, 90, 90 },
                "لا يوجد كاشير مسجَّل في هذه الفترة.");

            var receipts = new List<string[]>();
            decimal taken = 0m, left = 0m;
            foreach (var day in TreasuryBookRepo.Days(From, To))
            {
                taken += day.Receipt;
                if (day.Due) left += day.Remaining;
                receipts.Add(new[]
                {
                    day.BusinessDate,
                    Money.FormatWithCurrency(day.Net),
                    Money.FormatWithCurrency(day.Receipt),
                    day.Due ? Money.FormatWithCurrency(day.Remaining) : "—"
                });
            }
            Table("استلام المدير لصافي اليوم", new[] { "اليوم", "صافي اليوم", "المستلم", "المتبقي" }, receipts,
                new double[] { 90, 90, 90 },
                "لا يوجد صافي مسجَّل في هذه الفترة.");

            if (receipts.Count > 0)
            {
                Note("المستلم في هذه الفترة " + Money.FormatWithCurrency(taken) + " والمتبقي " + Money.FormatWithCurrency(left) +
                     ". الاستلام يُسجَّل على اليوم في صفحة الخزنة، لا على الوردية.");
            }
        }

        private static string Clock(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "—";
            DateTime when;
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out when))
                return when.ToString("HH:mm", CultureInfo.InvariantCulture);
            return value.Trim();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private Style Style(string key)
        {
            return (Style)Application.Current.TryFindResource(key);
        }

        private void Figures(string[][] pairs)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            for (var i = 0; i < pairs.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (var i = 0; i < pairs.Length; i++)
            {
                var card = new Border { Style = Style("Card"), Padding = new Thickness(14), Margin = new Thickness(i == pairs.Length - 1 ? 0 : 5, 0, i == 0 ? 0 : 5, 0) };
                var stack = new StackPanel();
                stack.Children.Add(new TextBlock { Text = pairs[i][0], Style = Style("Muted"), FontSize = 11 });
                stack.Children.Add(new TextBlock
                {
                    Text = pairs[i][1],
                    Style = Style("Money"),
                    FontSize = 15,
                    Margin = new Thickness(0, 4, 0, 0),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                card.Child = stack;
                Grid.SetColumn(card, i);
                grid.Children.Add(card);
            }
            Body.Children.Add(grid);
        }

        private void Note(string text)
        {
            Body.Children.Add(new TextBlock
            {
                Text = text,
                Style = Style("Muted"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 0, 4, 12)
            });
        }

        private void Table(string title, string[] headers, List<string[]> rows, double[] widths, string empty)
        {
            var card = new Border { Style = Style("Card"), Padding = new Thickness(16), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 12) };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = rows.Count == 0 ? title : title + " · " + rows.Count.ToString(CultureInfo.InvariantCulture),
                Style = Style("H2"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            if (rows.Count == 0)
            {
                stack.Children.Add(new TextBlock { Text = empty, FontSize = 12, Foreground = Brush("MutedBrush"), TextWrapping = TextWrapping.Wrap });
                card.Child = stack;
                Body.Children.Add(card);
                return;
            }

            stack.Children.Add(Row(headers, widths, true));
            foreach (var row in rows) stack.Children.Add(Row(row, widths, false));
            card.Child = stack;
            Body.Children.Add(card);
            ListRows.Shade(stack);
        }

        private Grid Row(string[] cells, double[] widths, bool header)
        {
            var grid = new Grid { Margin = new Thickness(0, header ? 0 : 2, 0, header ? 6 : 2) };
            for (var i = 0; i < cells.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[Math.Min(i, widths.Length - 1)])
                });

            for (var i = 0; i < cells.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 ? TextAlignment.Right : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Brush(header ? "MutedBrush" : "TextBrush")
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

        private void Status_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }
    }
}
