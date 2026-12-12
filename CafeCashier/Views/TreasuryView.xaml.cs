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
    /// The main treasury in two tabs. الخزنة is the money book: what came in as cash and as an actual
    /// transfer, what went out as admin expenses, what the day left, and what the manager has not
    /// taken yet, day by day with the month and year it belongs to. السجلات is every operation.
    /// </summary>
    public partial class TreasuryView : UserControl
    {
        public event Action TreasuryChanged;

        private static readonly string[] MonthNames = new string[]
        {
            "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
            "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
        };

        private bool _loading;

        public TreasuryView()
        {
            InitializeComponent();
            MoneyButton.Bind(AmountBox, AddButton);
            MoneyButton.Bind(TransferAmountBox, TransferButton);
            var today = BusinessDate.Today(DateTime.Now);
            _loading = true;
            for (var m = 1; m <= 12; m++) MonthBox.Items.Add(m.ToString("00", CultureInfo.InvariantCulture) + " · " + MonthNames[m - 1]);
            MonthBox.SelectedIndex = today.Month - 1;
            for (var y = today.Year; y >= today.Year - 5; y--) YearBox.Items.Add(y.ToString(CultureInfo.InvariantCulture));
            YearBox.SelectedIndex = 0;
            _loading = false;
            Loaded += (s, e) => Refresh();
        }

        private string PeriodStart()
        {
            var month = MonthBox.SelectedIndex + 1;
            var year = Convert.ToInt32(YearBox.SelectedItem.ToString(), CultureInfo.InvariantCulture);
            return new DateTime(year, month, 1).ToString("yyyy-MM-dd");
        }

        private string PeriodEnd()
        {
            var month = MonthBox.SelectedIndex + 1;
            var year = Convert.ToInt32(YearBox.SelectedItem.ToString(), CultureInfo.InvariantCulture);
            return new DateTime(year, month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
        }

        public void Refresh()
        {
            BalanceText.Text = "رصيد الخزنة الآن: " + Ltr(Money.FormatWithCurrency(TreasuryRepo.Balance()));
            UpdateTransferHint();

            if (MonthBox.SelectedIndex < 0 || YearBox.SelectedItem == null) return;
            var from = PeriodStart();
            var to = PeriodEnd();
            var days = TreasuryBookRepo.Days(from, to);

            var cash = days.Sum(d => d.Cash);
            var transfer = days.Sum(d => d.Transfer);
            var expenses = days.Sum(d => d.Expenses);
            var receipts = days.Sum(d => d.Receipt);
            CashText.Text = Ltr(Money.FormatWithCurrency(cash));
            TransferText.Text = Ltr(Money.FormatWithCurrency(transfer));
            ExpensesText.Text = Ltr(Money.FormatWithCurrency(expenses));
            NetText.Text = Ltr(Money.FormatWithCurrency(cash + transfer - expenses));
            ManagerText.Text = Ltr(Money.FormatWithCurrency(cash + transfer - expenses - receipts));
            PeriodHint.Text = "من " + from + " إلى " + to + " · استُلم للمدير " + Money.FormatWithCurrency(receipts);

            BuildDays(days);
            BuildOps();
            BuildReceipts();
            BuildAdminExpenses(from, to);
        }

        /// <summary>
        /// A minus in front of a number, not behind it: Arabic reads right to left, so a bare minus
        /// ends up on the wrong side of the digits unless the number is marked as a left-to-right run.
        /// </summary>
        private static string Ltr(string text)
        {
            return "\u200E" + text + "\u200E";
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private Border Row()
        {
            return new Border
            {
                Background = Brush("SurfaceAltBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 6, 9, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };
        }

        private TextBlock Cell(string text, string brushKey, double width, bool bold, bool right)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = bold ? 12.5 : 12,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                Width = width,
                Margin = new Thickness(4, 0, 4, 0),
                TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = Brush(brushKey)
            };
        }

        private void BuildDays(List<LiquidityDay> days)
        {
            DaysPanel.Children.Clear();
            DaysTitle.Text = days.Count == 0 ? "تفاصيل السيولة اليومية" : "تفاصيل السيولة اليومية · " + ArabicWords.Days(days.Count);

            var header = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            AddColumns(header);
            var heads = new[] { "التاريخ", "النقدي", "التحويل", "المصروفات", "الصافي", "استُلم", "المتبقي" };
            for (var i = 0; i < heads.Length; i++)
            {
                var head = Cell(heads[i], "MutedBrush", ColumnWidth(i), false, i == 0);
                Grid.SetColumn(head, i);
                header.Children.Add(head);
            }
            DaysPanel.Children.Add(header);

            if (days.Count == 0)
            {
                DaysPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركة في هذا الشهر.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            var canReceive = Session.Current == null || Session.Current.Role == UserRepo.Manager || Session.Can(Permissions.Treasury);
            foreach (var day in days)
            {
                var border = Row();
                var grid = new Grid();
                AddColumns(grid);

                // month and day only: the month and year are in the filter above, and the full date
                // stays in the tooltip so the row never has to squeeze it
                var when = Cell(day.BusinessDate.Length > 5 ? day.BusinessDate.Substring(5) : day.BusinessDate,
                    "TextBrush", ColumnWidth(0), false, true);
                when.ToolTip = day.BusinessDate;

                var cells = new[]
                {
                    when,
                    Cell(Ltr(Money.Format(day.Cash)), "TextBrush", ColumnWidth(1), false, false),
                    Cell(Ltr(Money.Format(day.Transfer)), "TextBrush", ColumnWidth(2), false, false),
                    Cell(Ltr(Money.Format(day.Expenses)), "DangerBrush", ColumnWidth(3), false, false),
                    Cell(Ltr(Money.Format(day.Net)), "TextBrush", ColumnWidth(4), true, false),
                    Cell(Ltr(Money.Format(day.Receipt)), "SuccessBrush", ColumnWidth(5), false, false),
                    Cell(Ltr(Money.Format(day.Remaining)), day.Due ? "DangerBrush" : "MutedBrush", ColumnWidth(6), true, false)
                };
                for (var i = 0; i < cells.Length; i++)
                {
                    Grid.SetColumn(cells[i], i);
                    grid.Children.Add(cells[i]);
                }

                if (day.Due && canReceive)
                {
                    var take = new Button
                    {
                        Content = "استلام المدير",
                        Style = (Style)Application.Current.TryFindResource("GhostButton"),
                        Padding = new Thickness(10, 3, 10, 3),
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        Tag = day
                    };
                    take.Click += Receive_Click;
                    Grid.SetColumn(take, 7);
                    grid.Children.Add(take);
                }
                else if (day.Due)
                {
                    var hint = Cell("مستحق", "MutedBrush", 90, false, false);
                    Grid.SetColumn(hint, 7);
                    grid.Children.Add(hint);
                }

                border.Child = grid;
                DaysPanel.Children.Add(border);
            }

            ListRows.Shade(DaysPanel);
        }

        private static void AddColumns(Grid grid)
        {
            for (var i = 0; i < 7; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColumnWidth(i)) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        /// <summary>
        /// Fixed, narrow columns: at 1024 wide the whole row fits without a horizontal scrollbar,
        /// which is what he asked for.
        /// </summary>
        private static double ColumnWidth(int index)
        {
            switch (index)
            {
                case 0: return 96;
                case 4: return 78;
                case 6: return 78;
                default: return 70;
            }
        }

        private void Receive_Click(object sender, RoutedEventArgs e)
        {
            var day = (sender as Button).Tag as LiquidityDay;
            if (day == null) return;
            if (!Messages.Ask("استلام المدير",
                "استلام " + Money.FormatWithCurrency(day.Remaining) + " عن يوم " + day.BusinessDate
                + " من الخزنة الرئيسية؟ سيُسجل الاستلام ويخرج المبلغ من الخزنة.", "استلام", "إلغاء"))
                return;

            try
            {
                TreasuryBookRepo.Receive(day.BusinessDate, day.Remaining, "");
                Refresh();
                if (TreasuryChanged != null) TreasuryChanged();
                Messages.Notice("تم تسجيل استلام المدير عن يوم " + day.BusinessDate + ".");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الاستلام", ex.Message);
            }
        }

        private void BuildOps()
        {
            OpsPanel.Children.Clear();
            var rows = TreasuryRepo.Recent(40);
            OpsTitle.Text = rows.Count == 0 ? "حركات الخزنة" : "حركات الخزنة · " + ArabicWords.Moves(rows.Count);
            if (rows.Count == 0)
            {
                OpsPanel.Children.Add(new TextBlock { Text = "لا توجد حركات خزنة.", FontSize = 12, Foreground = Brush("MutedBrush") });
                return;
            }

            foreach (var row in rows)
            {
                var isIn = string.Equals(row.Kind, "in", StringComparison.OrdinalIgnoreCase);
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = row.BusinessDate + " · " + (isIn ? "إيداع" : "سحب") + " · "
                           + (string.IsNullOrWhiteSpace(row.Reason) ? "بدون بيان" : row.Reason),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(isIn ? row.Amount : -row.Amount),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 110,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush(isIn ? "SuccessBrush" : "DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);
                border.Child = grid;
                OpsPanel.Children.Add(border);
            }

            ListRows.Shade(OpsPanel);
        }

        private void BuildReceipts()
        {
            ReceiptsPanel.Children.Clear();
            var rows = TreasuryBookRepo.RecentReceipts(40);
            ReceiptsTitle.Text = rows.Count == 0 ? "استلامات المدير" : "استلامات المدير · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                ReceiptsPanel.Children.Add(new TextBlock { Text = "لا توجد استلامات بعد.", FontSize = 12, Foreground = Brush("MutedBrush") });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = "يوم " + row.BusinessDate + " · " + (string.IsNullOrWhiteSpace(row.Note) ? "استلام المدير" : row.Note)
                           + (string.IsNullOrWhiteSpace(row.UserName) ? "" : " · " + row.UserName),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 110,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);
                border.Child = grid;
                ReceiptsPanel.Children.Add(border);
            }

            ListRows.Shade(ReceiptsPanel);
        }

        private void BuildAdminExpenses(string from, string to)
        {
            AdminPanel.Children.Clear();
            var rows = ExpenseRepo.Filter(from, to, null, null);
            AdminTitle.Text = rows.Count == 0 ? "المصروفات الإدارية" : "المصروفات الإدارية · " + ArabicWords.Expenses(rows.Count)
                + " · " + Money.FormatWithCurrency(rows.Sum(r => r.Amount));
            if (rows.Count == 0)
            {
                AdminPanel.Children.Add(new TextBlock { Text = "لا توجد مصروفات في هذا الشهر.", FontSize = 12, Foreground = Brush("MutedBrush") });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.Category
                           + (string.IsNullOrWhiteSpace(row.Description) ? "" : " · " + row.Description),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 110,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);
                border.Child = grid;
                AdminPanel.Children.Add(border);
            }

            ListRows.Shade(AdminPanel);
        }

        private void Period_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

        private void UpdateTransferHint()
        {
            if (TransferHint == null) return;
            var shift = ShiftRepo.Active();
            TransferHint.Text = shift == null
                ? "افتح وردية أولاً. التحويل يكون بين درج الوردية والخزنة."
                : "في الدرج " + Money.FormatWithCurrency(ShiftRepo.Totals(shift).ExpectedDrawer)
                  + " · في الخزنة " + Money.FormatWithCurrency(TreasuryRepo.Balance());
        }

        private void Transfer_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(TransferAmountBox.Text);
            if (amount <= 0m)
            {
                Messages.Warn("التحويل", "اكتب مبلغ التحويل.");
                return;
            }

            var toTreasury = TransferDirBox.SelectedIndex == 0;
            try
            {
                CashTransferRepo.Transfer(toTreasury ? CashTransferRepo.ToTreasury : CashTransferRepo.ToDrawer,
                    amount, TransferNoteBox.Text);
                TransferAmountBox.Text = "0";
                TransferNoteBox.Text = "";
                Refresh();
                if (TreasuryChanged != null) TreasuryChanged();
                Messages.Notice(toTreasury ? "تم نقل المبلغ من الدرج إلى الخزنة." : "تم نقل المبلغ من الخزنة إلى الدرج.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التحويل", ex.Message);
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(AmountBox.Text);
            if (amount <= 0)
            {
                Messages.Warn("المبلغ", "أدخل مبلغاً صحيحاً.");
                return;
            }

            var kind = KindBox.SelectedIndex == 1 ? "out" : "in";
            TreasuryRepo.Add(kind, amount, ReasonBox.Text);
            AmountBox.Text = "0";
            ReasonBox.Text = "";
            Refresh();
            if (TreasuryChanged != null) TreasuryChanged();
        }
    }
}
