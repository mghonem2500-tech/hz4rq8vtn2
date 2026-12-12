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
    /// المبيعات: every closed sale of the period as one invoice - its number, table, customer,
    /// how it was paid and what it came to - filtered by date, payment and text.
    /// </summary>
    public partial class SalesView : UserControl
    {
        private static readonly string[][] Payments = new string[][]
        {
            new[] { "", "كل الطرق" },
            new[] { "cash", "نقدي" },
            new[] { "transfer", "تحويل" },
            new[] { "other", "غير ذلك" }
        };

        private bool _loading;

        public SalesView()
        {
            InitializeComponent();
            _loading = true;
            foreach (var pay in Payments) PayBox.Items.Add(pay[1]);
            PayBox.SelectedIndex = 0;
            var today = BusinessDate.Today(DateTime.Now);
            FromBox.Text = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ToBox.Text = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            _loading = false;
            Loaded += (s, e) => Refresh();
        }

        private string From { get { return (FromBox.Text ?? "").Trim(); } }
        private string To { get { return (ToBox.Text ?? "").Trim(); } }
        private string Search { get { return (SearchBox.Text ?? "").Trim(); } }

        private string Payment
        {
            get
            {
                var index = PayBox.SelectedIndex;
                return index > 0 && index < Payments.Length ? Payments[index][0] : "";
            }
        }

        public void Refresh()
        {
            if (RowsPanel == null) return;
            if (string.IsNullOrWhiteSpace(FromBox.Text)) FromBox.Text = BusinessDate.Key();
            if (string.IsNullOrWhiteSpace(ToBox.Text)) ToBox.Text = BusinessDate.Key();

            RowsPanel.Children.Clear();
            var search = Search;
            var pay = Payment;
            var from = From;
            var to = To;

            var invoices = SalesBook.Invoices(from, to)
                .Where(i => pay.Length == 0
                    || (pay == "other"
                        ? i.PaymentMethod != "cash" && i.PaymentMethod != "transfer"
                        : string.Equals(i.PaymentMethod, pay, StringComparison.OrdinalIgnoreCase)))
                .Where(i => search.Length == 0
                    || (i.InvoiceNo ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (i.TableName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (i.CustomerName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || SalesBook.PaymentLabel(i.PaymentMethod).IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            HintText.Text = "من " + from + " إلى " + to;
            var grand = invoices.Sum(i => i.Total);
            CountText.Text = invoices.Count == 0
                ? "لا توجد فاتورة في هذه الفترة."
                : ArabicWords.Invoices(invoices.Count) + " · " + Money.FormatWithCurrency(grand);

            if (invoices.Count == 0)
            {
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد فاتورة في هذه الفترة. غيّر التاريخ أو طريقة الدفع، أو ابدأ بيعًا من نقطة البيع.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
                return;
            }

            RowsPanel.Children.Add(Row(new[] { "التاريخ", "الفاتورة", "الترابيزة", "العميل", "الدفع", "الأسطر", "الإجمالي" }, true));
            foreach (var invoice in invoices)
                RowsPanel.Children.Add(Row(new[]
                {
                    invoice.ClosedAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    invoice.InvoiceNo ?? "",
                    invoice.TableName ?? "",
                    invoice.CustomerName ?? "",
                    SalesBook.PaymentLabel(invoice.PaymentMethod),
                    invoice.Lines.ToString(CultureInfo.InvariantCulture),
                    Money.Format(invoice.Total) + (invoice.HasReturn ? " (به مرتجع)" : "")
                }, false));
            ListRows.Shade(RowsPanel);
        }

        private Grid Row(string[] cells, bool header)
        {
            var widths = new[] { 118, 150, 100, 130, 74, 52 };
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
                if (!header && i == cells.Length - 1 && cells[i].StartsWith("-")) brush = "DangerBrush";

                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 || i == 1 || i == 2 || i == 3 ? TextAlignment.Right : TextAlignment.Left,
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

        private void Pay_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }
    }
}
