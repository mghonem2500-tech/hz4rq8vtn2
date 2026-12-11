using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class ReportsView : UserControl
    {
        public ReportsView()
        {
            InitializeComponent();
            Loaded += (s, e) => { if (string.IsNullOrWhiteSpace(FromBox.Text)) Load(); };
        }

        public void Load()
        {
            var today = BusinessDate.Key();
            FromBox.Text = today;
            ToBox.Text = today;
            RangeHint.Text = BusinessDate.Label(DateTime.Now);
            Refresh();
        }

        private void Show_Click(object sender, RoutedEventArgs e)
        {
            Refresh();
        }

        public void Refresh()
        {
            var from = (FromBox.Text ?? "").Trim();
            var to = (ToBox.Text ?? "").Trim();
            if (from.Length == 0) from = BusinessDate.Key();
            if (to.Length == 0) to = from;

            // the boxes always show the range that is actually applied
            FromBox.Text = from;
            ToBox.Text = to;

            try
            {
                BuildSummary(from, to);
                Fill(CategoryPanel, ReportRepo.SalesByCategory(from, to), "لا توجد مبيعات في هذه الفترة");
                Fill(ItemPanel, ReportRepo.SalesByItem(from, to, 10), "لا توجد مبيعات في هذه الفترة");
                Fill(TablePanel, ReportRepo.SalesByTable(from, to), "لا توجد مبيعات في هذه الفترة");
                FillShifts(from, to);
                Fill(ExpensePanel, ExpenseRepo.TotalsByCategory(from, to), "لا توجد مصروفات في هذه الفترة");
            }
            catch (Exception ex)
            {
                SummaryPanel.Children.Clear();
                SummaryPanel.Children.Add(new TextBlock
                {
                    Text = "تعذر تحميل التقرير: " + ex.Message,
                    Foreground = (Brush)FindResource("DangerBrush")
                });
            }
        }

        private void BuildSummary(string from, string to)
        {
            SummaryPanel.Children.Clear();
            var sales = ReportRepo.SalesTotal(from, to);
            var discounts = ReportRepo.DiscountTotal(from, to);
            var expenses = ExpenseRepo.Total(from, to);
            var treasuryIn = TreasuryRepo.InTotal(from, to);
            var treasuryOut = TreasuryRepo.OutTotal(from, to);

            AddRow(SummaryPanel, "عدد الفواتير", ReportRepo.InvoiceCount(from, to).ToString(), false);
            AddRow(SummaryPanel, "إجمالي المبيعات", Money.FormatWithCurrency(sales), true);
            AddRow(SummaryPanel, "كاش", Money.FormatWithCurrency(ReportRepo.CashTotal(from, to)), false);
            AddRow(SummaryPanel, "تحويل", Money.FormatWithCurrency(ReportRepo.TransferTotal(from, to)), false);
            AddRow(SummaryPanel, "الخصومات", Money.FormatWithCurrency(discounts), false);
            AddRow(SummaryPanel, "المصروفات", Money.FormatWithCurrency(expenses), false);
            AddRow(SummaryPanel, "إيداع خزنة", Money.FormatWithCurrency(treasuryIn), false);
            AddRow(SummaryPanel, "سحب خزنة", Money.FormatWithCurrency(treasuryOut), false);
            AddRow(SummaryPanel, "الصافي", Money.FormatWithCurrency(sales - expenses), true);
        }

        private void FillShifts(string from, string to)
        {
            ShiftPanel.Children.Clear();
            var rows = ReportRepo.SalesByShift(from, to);
            if (rows.Count == 0)
            {
                Empty(ShiftPanel, "لا توجد ورديات في هذه الفترة");
                return;
            }
            foreach (var row in rows)
            {
                var label = string.IsNullOrWhiteSpace(row.Extra) ? row.Name : row.Extra;
                AddRow(ShiftPanel, label, Money.FormatWithCurrency(row.Total) + " · " + Money.Qty(row.Quantity) + " فاتورة", false);
            }
        }

        private void Fill(StackPanel panel, List<NameTotal> rows, string emptyText)
        {
            panel.Children.Clear();
            if (rows.Count == 0)
            {
                Empty(panel, emptyText);
                return;
            }
            foreach (var row in rows)
                AddRow(panel, row.Name, Money.FormatWithCurrency(row.Total), false);
        }

        private void Empty(StackPanel panel, string text)
        {
            panel.Children.Add(new TextBlock
            {
                Text = text,
                Foreground = (Brush)FindResource("MutedBrush"),
                FontSize = 12
            });
        }

        private Border AddRow(StackPanel panel, string label, string value, bool emphasize)
        {
            var row = new Border
            {
                Background = (Brush)FindResource("SurfaceAltBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var labelText = new TextBlock
            {
                Text = label,
                FontSize = emphasize ? 14 : 13,
                FontWeight = emphasize ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(emphasize ? "TextBrush" : "MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            grid.Children.Add(labelText);

            var valueText = new TextBlock
            {
                Text = value,
                FontSize = emphasize ? 15 : 13,
                FontWeight = emphasize ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource(emphasize ? "BrassBrush" : "TextBrush")
            };
            Grid.SetColumn(valueText, 1);
            grid.Children.Add(valueText);

            row.Child = grid;
            panel.Children.Add(row);
            return row;
        }
    }
}
