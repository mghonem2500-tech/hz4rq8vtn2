using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// The return desk: pick one of the day's invoices, say how many of each line came back and
    /// why, and the refund is written through the same sale rows as the sale it reverses.
    /// </summary>
    public partial class ReturnsView : UserControl
    {
        private readonly List<TextBox> _qtyBoxes = new List<TextBox>();
        private readonly List<ReturnRepo.SoldLine> _lines = new List<ReturnRepo.SoldLine>();
        private readonly List<TextBlock> _lineTotals = new List<TextBlock>();
        private string _invoiceNo;

        public ReturnsView()
        {
            InitializeComponent();
        }

        public void Load()
        {
            FromBox.Text = BusinessDate.Key();
            ToBox.Text = BusinessDate.Key();
            LoadInvoices();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void LoadInvoices()
        {
            InvoicePanel.Children.Clear();
            Hint.Text = "";
            var invoices = ReturnRepo.InvoicesOfDay(FromBox.Text, ToBox.Text);
            if (invoices.Count == 0)
            {
                Hint.Text = "لا توجد فواتير في هذا اليوم";
                ClearLines("اختر فاتورة من القائمة");
                return;
            }

            Hint.Text = ArabicWords.Invoices(invoices.Count);
            foreach (var invoice in invoices)
            {
                var button = new Button
                {
                    Style = Application.Current.TryFindResource("GhostButton") as Style,
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(12, 9, 12, 9),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = invoice.Name,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush("TextBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var total = new TextBlock
                {
                    Text = Money.Format(invoice.Total),
                    FontSize = 13,
                    Margin = new Thickness(12, 0, 0, 0),
                    Foreground = Brush("MutedBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(total, 1);
                row.Children.Add(name);
                row.Children.Add(total);

                var number = invoice.Name;
                button.Content = row;
                button.Click += delegate { SelectInvoice(number); };
                InvoicePanel.Children.Add(button);
            }
        }

        private void SelectInvoice(string invoiceNo)
        {
            _invoiceNo = invoiceNo;
            InvoiceTitle.Text = "فاتورة " + invoiceNo;
            ReasonBox.Text = "";
            _lines.Clear();
            _lines.AddRange(ReturnRepo.Remaining(invoiceNo));
            BuildLines();
        }

        private void ClearLines(string title)
        {
            _invoiceNo = null;
            _lines.Clear();
            _qtyBoxes.Clear();
            _lineTotals.Clear();
            LinePanel.Children.Clear();
            InvoiceTitle.Text = title;
            TotalText.Text = "0.00";
            ReturnButton.IsEnabled = false;
        }

        private void BuildLines()
        {
            LinePanel.Children.Clear();
            _qtyBoxes.Clear();
            _lineTotals.Clear();

            if (_lines.Count == 0)
            {
                ClearLines("لا يوجد ما يمكن استرجاعه في هذه الفاتورة");
                return;
            }

            foreach (var line in _lines)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock
                {
                    Text = line.ItemName,
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush("TextBrush")
                });
                text.Children.Add(new TextBlock
                {
                    Text = "المتبقي " + Money.Qty(line.Quantity) + " × " + Money.Format(line.Price),
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });

                var box = new TextBox
                {
                    Width = 70,
                    Height = 36,
                    Tag = "num",
                    Text = "0",
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(10, 0, 10, 0)
                };
                box.TextChanged += delegate { Recalculate(); };

                var unit = new TextBlock
                {
                    Text = "",
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 70,
                    TextAlignment = TextAlignment.Left,
                    Foreground = Brush("TextBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };

                Grid.SetColumn(box, 1);
                Grid.SetColumn(unit, 2);
                row.Children.Add(text);
                row.Children.Add(box);
                row.Children.Add(unit);
                LinePanel.Children.Add(row);

                box.Tag = "num";
                _qtyBoxes.Add(box);
                _lineTotals.Add(unit);
            }

            Recalculate();
        }

        private List<ReturnLineRequest> Picked()
        {
            var picked = new List<ReturnLineRequest>();
            for (int i = 0; i < _lines.Count && i < _qtyBoxes.Count; i++)
            {
                decimal qty;
                var text = (_qtyBoxes[i].Text ?? "").Trim();
                if (!decimal.TryParse(text, out qty) || qty <= 0) continue;
                if (qty > _lines[i].Quantity) qty = _lines[i].Quantity;
                picked.Add(new ReturnLineRequest { ItemName = _lines[i].ItemName, Quantity = qty });
            }
            return picked;
        }

        private void Recalculate()
        {
            decimal total = 0m;
            var picked = Picked();
            foreach (var request in picked)
            {
                foreach (var line in _lines)
                {
                    if (line.ItemName == request.ItemName) { total += Math.Round(line.Price * request.Quantity, 2); break; }
                }
            }
            for (int i = 0; i < _lines.Count && i < _qtyBoxes.Count && i < _lineTotals.Count; i++)
            {
                decimal qty;
                var text = (_qtyBoxes[i].Text ?? "").Trim();
                var value = decimal.TryParse(text, out qty) && qty > 0 ? Math.Round(_lines[i].Price * qty, 2) : 0m;
                _lineTotals[i].Text = value > 0m ? Money.Format(value) : "";
            }
            TotalText.Text = Money.Format(total);
            ReturnButton.IsEnabled = picked.Count > 0;
        }

        /// <summary>Picks the first invoice so the render shows the screen in use.</summary>
        internal void SelectFirstForRender()
        {
            var invoices = ReturnRepo.InvoicesOfDay(FromBox.Text, ToBox.Text);
            if (invoices.Count > 0) SelectInvoice(invoices[0].Name);
        }

        private void Show_Click(object sender, RoutedEventArgs e)
        {
            LoadInvoices();
        }

        private void Return_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_invoiceNo)) return;
            var picked = Picked();
            if (picked.Count == 0) return;

            var summary = new System.Text.StringBuilder();
            foreach (var request in picked)
                summary.AppendLine(request.ItemName + " × " + Money.Qty(request.Quantity));
            if (!Messages.Ask("تأكيد الاسترجاع",
                    "سيتم استرجاع:" + Environment.NewLine + summary.ToString() + Environment.NewLine +
                    "بقيمة " + TotalText.Text + " على الفاتورة " + _invoiceNo,
                    "تأكيد", "إلغاء")) return;

            try
            {
                var shift = ShiftRepo.Active();
                var result = ReturnRepo.Return(_invoiceNo, picked, ReasonBox.Text, shift);
                SelectInvoice(_invoiceNo);
                LoadInvoices();
                try
                {
                    var slip = ReturnRepo.ReceiptFor(result, shift);
                    if (slip != null) new ReceiptPreviewWindow(slip).Show();
                }
                catch
                {
                    Messages.Info("تم الاسترجاع", "تم تسجيل استرجاع بقيمة " + Money.Format(result.Total) + " على الفاتورة " + result.InvoiceNo);
                }
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر الاسترجاع", ex.Message);
            }
        }
    }
}
