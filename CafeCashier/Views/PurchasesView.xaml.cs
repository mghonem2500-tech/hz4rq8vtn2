using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// Everything the shop buys, in seven tabs: supplier invoices with the unit on every line, the
    /// payments log, returns, one supplier's purchases, what is under its threshold, the suggested
    /// order that turns into a purchase order, and the log of what moved.
    /// </summary>
    public partial class PurchasesView : UserControl
    {
        private readonly List<PurchaseLine> _lines = new List<PurchaseLine>();
        private string _openInvoiceId;
        private string _prefillSupplierId;

        public PurchasesView()
        {
            InitializeComponent();
            Loaded += (s, e) => Refresh();
        }

        public void Refresh()
        {
            var materials = MaterialRepo.All(false);
            var suppliers = SupplierRepo.All();

            LineMaterialBox.ItemsSource = materials;
            LineMaterialBox.SelectedValuePath = "Id";
            if (LineMaterialBox.SelectedItem == null && materials.Count > 0) LineMaterialBox.SelectedIndex = 0;

            FillSupplierBox(SupplierBox, suppliers);
            if (_prefillSupplierId != null)
            {
                SupplierBox.SelectedValue = _prefillSupplierId;
                _prefillSupplierId = null;
            }
            FillSupplierBox(StatementBox, suppliers);
            FillSupplierBox(ReturnSupplierBox, suppliers);

            var today = BusinessDate.Today(DateTime.Now);
            var from = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            MonthText.Text = "مشتريات الشهر " + Money.FormatWithCurrency(PurchaseRepo.TotalBetween(from, to));

            BuildLineRows();
            BuildInvoices();
            BuildPayments();
            BuildReturns();
            BuildStatement();
            BuildShortages();
            BuildSuggestions();
            BuildLog();
        }

        private void FillSupplierBox(ComboBox box, List<Supplier> suppliers)
        {
            var chosen = box.SelectedValue as string;
            box.Items.Clear();
            foreach (var supplier in suppliers) box.Items.Add(supplier);
            box.SelectedValuePath = "Id";
            if (chosen != null) box.SelectedValue = chosen;
            if (box.SelectedItem == null && box.Items.Count > 0) box.SelectedIndex = 0;
        }

        /// <summary>Opens the purchases screen already carrying an order, so a suggestion is one tap from being saved.</summary>
        public void Prefill(List<PurchaseLine> lines, string supplierId)
        {
            _lines.Clear();
            if (lines != null) _lines.AddRange(lines);
            _prefillSupplierId = supplierId;
            if (!string.IsNullOrEmpty(supplierId) && SupplierBox.Items.Count > 0) SupplierBox.SelectedValue = supplierId;
            PurchaseTabs.SelectedIndex = 0;
            BuildLineRows();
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
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 5)
            };
        }

        private TextBlock Cell(string text, string brushKey, double minWidth, bool bold)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = bold ? 13 : 12,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                MinWidth = minWidth,
                Margin = new Thickness(6, 0, 6, 0),
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush(brushKey)
            };
        }

        private void BuildLineRows()
        {
            LinePanel.Children.Clear();
            foreach (var line in _lines)
            {
                var border = Row();
                border.Child = new TextBlock
                {
                    Text = line.MaterialName + " · " + Money.Qty(line.Qty) + (string.IsNullOrEmpty(line.Unit) ? "" : " " + line.Unit)
                        + " × " + Money.FormatWithCurrency(line.UnitCost)
                        + " = " + Money.FormatWithCurrency(line.LineTotal),
                    FontSize = 12,
                    Foreground = Brush("TextBrush")
                };
                LinePanel.Children.Add(border);
            }

            LineTotalText.Text = Money.FormatWithCurrency(_lines.Sum(l => l.LineTotal));
        }

        private void BuildInvoices()
        {
            InvoicePanel.Children.Clear();
            var rows = PurchaseRepo.Between("0000-01-01", "9999-12-31", 40);
            InvoiceTitle.Text = rows.Count == 0 ? "فواتير الموردين" : "فواتير الموردين · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                InvoicePanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد فواتير مسجلة بعد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.SupplierName + " · "
                           + (string.IsNullOrWhiteSpace(row.InvoiceNo) ? "بدون رقم" : row.InvoiceNo),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var total = Cell(Money.FormatWithCurrency(row.Total), "TextBrush", 110, true);
                Grid.SetColumn(total, 1);
                grid.Children.Add(total);

                var open = new Button
                {
                    Content = "البنود",
                    Style = (Style)Application.Current.TryFindResource("GhostButton"),
                    Padding = new Thickness(12, 3, 12, 3),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = row.Id
                };
                open.Click += OpenInvoice_Click;
                Grid.SetColumn(open, 2);
                grid.Children.Add(open);

                border.Child = grid;
                InvoicePanel.Children.Add(border);
            }

            ListRows.Shade(InvoicePanel);
            // the newest invoice opens on its own, so the lines and their units are on screen
            if (_openInvoiceId == null) _openInvoiceId = rows[0].Id;
            ShowInvoiceLines(_openInvoiceId);
        }

        private void OpenInvoice_Click(object sender, RoutedEventArgs e)
        {
            var id = (sender as Button).Tag as string;
            if (id == null) return;
            _openInvoiceId = id;
            ShowInvoiceLines(id);
        }

        private void ShowInvoiceLines(string purchaseId)
        {
            InvoiceLinesPanel.Children.Clear();
            var purchase = PurchaseRepo.Between("0000-01-01", "9999-12-31", 500).FirstOrDefault(p => p.Id == purchaseId);
            var label = purchase == null || string.IsNullOrWhiteSpace(purchase.InvoiceNo) ? "بدون رقم" : purchase.InvoiceNo;
            InvoiceLinesTitle.Text = "بنود الفاتورة " + label;

            var header = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var heads = new[] { "الصنف", "الكمية", "الوحدة", "سعر الوحدة", "الإجمالي" };
            for (var i = 0; i < heads.Length; i++)
            {
                var head = Cell(heads[i], "MutedBrush", i == 0 ? 0 : 70, false);
                head.TextAlignment = i == 0 ? TextAlignment.Right : TextAlignment.Left;
                Grid.SetColumn(head, i);
                header.Children.Add(head);
            }
            InvoiceLinesPanel.Children.Add(header);

            var lines = PurchaseRepo.Lines(purchaseId);
            if (lines.Count == 0)
            {
                InvoiceLinesPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد بنود على هذه الفاتورة.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var line in lines)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = line.MaterialName,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(name);

                var qty = Cell(Money.Qty(line.Qty), "TextBrush", 70, false);
                Grid.SetColumn(qty, 1);
                grid.Children.Add(qty);

                var unit = Cell(string.IsNullOrEmpty(line.Unit) ? "-" : line.Unit, "MutedBrush", 70, false);
                Grid.SetColumn(unit, 2);
                grid.Children.Add(unit);

                var cost = Cell(Money.FormatWithCurrency(line.UnitCost), "TextBrush", 90, false);
                Grid.SetColumn(cost, 3);
                grid.Children.Add(cost);

                var total = Cell(Money.FormatWithCurrency(line.LineTotal), "TextBrush", 90, true);
                Grid.SetColumn(total, 4);
                grid.Children.Add(total);

                border.Child = grid;
                InvoiceLinesPanel.Children.Add(border);
            }

            ListRows.Shade(InvoiceLinesPanel);
        }

        private void BuildPayments()
        {
            PaymentsPanel.Children.Clear();
            var rows = SupplierPaymentLog.Recent(60);
            PaymentsTitle.Text = rows.Count == 0 ? "سجل الدفعات" : "سجل الدفعات · " + rows.Count.ToString();
            PaymentsTotal.Text = Money.FormatWithCurrency(rows.Sum(r => r.Amount));
            if (rows.Count == 0)
            {
                PaymentsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد دفعات مسجلة بعد. تُسجل الدفعة من تبويب الدفعات في صفحة الموردين.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.SupplierName + " · " + row.MethodLabel
                           + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var amount = Cell(Money.FormatWithCurrency(row.Amount), "DangerBrush", 110, true);
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                PaymentsPanel.Children.Add(border);
            }

            ListRows.Shade(PaymentsPanel);
        }

        private void BuildReturns()
        {
            ReturnsPanel.Children.Clear();
            var rows = PurchaseReturnRepo.Recent(40);
            ReturnsTitle.Text = rows.Count == 0 ? "المرتجعات" : "المرتجعات · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                ReturnsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد مرتجعات مسجلة بعد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.SupplierName
                           + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var amount = Cell(Money.FormatWithCurrency(row.Total), "SuccessBrush", 110, true);
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                ReturnsPanel.Children.Add(border);
            }

            ListRows.Shade(ReturnsPanel);
        }

        private void BuildStatement()
        {
            StatementPanel.Children.Clear();
            PurchasePanel.Children.Clear();

            var supplier = StatementBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                PurchaseTitle.Text = "فواتير المورد";
                return;
            }

            var total = PurchaseRepo.TotalFor(supplier.Id);
            var paid = SupplierAccountRepo.PaidTotal(supplier.Id);
            var owed = SupplierAccountRepo.Balance(supplier.Id);
            AddStatementRow("إجمالي المشتريات", Money.FormatWithCurrency(total), "TextBrush");
            AddStatementRow("المدفوع للمورد", Money.FormatWithCurrency(paid), "SuccessBrush");
            AddStatementRow("المتبقي", Money.FormatWithCurrency(owed), owed > 0 ? "DangerBrush" : "TextBrush");

            var rows = PurchaseRepo.ForSupplier(supplier.Id, 20);
            PurchaseTitle.Text = rows.Count == 0 ? "فواتير المورد" : "فواتير المورد · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                PurchasePanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد فواتير لهذا المورد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                border.Child = new TextBlock
                {
                    Text = row.BusinessDate + " · " + (string.IsNullOrWhiteSpace(row.InvoiceNo) ? "بدون رقم" : row.InvoiceNo)
                        + " · " + Money.FormatWithCurrency(row.Total),
                    FontSize = 12,
                    Foreground = Brush("TextBrush")
                };
                PurchasePanel.Children.Add(border);
            }

            ListRows.Shade(PurchasePanel);
        }

        private void AddStatementRow(string label, string value, string brushKey)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = Brush("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            var amount = new TextBlock
            {
                Text = value,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush(brushKey),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(amount, 1);
            grid.Children.Add(amount);

            StatementPanel.Children.Add(grid);
        }

        private void BuildShortages()
        {
            ShortagePanel.Children.Clear();
            var rows = SupplierAccountRepo.Suggested();
            ShortageHint.Text = rows.Count == 0
                ? "لا يوجد صنف تحت حد التنبيه"
                : ArabicWords.Items(rows.Count) + " تحت حد التنبيه";
            if (rows.Count == 0)
            {
                ShortagePanel.Children.Add(new TextBlock
                {
                    Text = "أي صنف يصل حد التنبيه يظهر هنا مع الكمية المقترحة.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.MaterialName + " · الرصيد " + Money.Qty(row.Stock) + " " + row.Unit
                           + " · حد التنبيه " + Money.Qty(row.LowStock) + " · اطلب " + Money.Qty(row.Qty) + " " + row.Unit,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var cost = Cell(Money.FormatWithCurrency(row.Qty * row.LastCost), "MutedBrush", 100, false);
                Grid.SetColumn(cost, 1);
                grid.Children.Add(cost);

                border.Child = grid;
                ShortagePanel.Children.Add(border);
            }

            ListRows.Shade(ShortagePanel);
        }

        private void BuildSuggestions()
        {
            SuggestPanel.Children.Clear();
            var rows = SupplierAccountRepo.Suggested();
            SuggestHint.Text = rows.Count == 0
                ? "لا يوجد صنف تحت حد التنبيه"
                : ArabicWords.Items(rows.Count) + " تحت حد التنبيه";
            SuggestOrderButton.IsEnabled = rows.Count > 0;
            if (rows.Count == 0)
            {
                SuggestPanel.Children.Add(new TextBlock
                {
                    Text = "عندما يقل صنف عن حده يظهر هنا جاهزاً في طلب شراء بضغطة واحدة.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.MaterialName + " · اطلب " + Money.Qty(row.Qty) + " " + row.Unit
                           + " بسعر آخر شراء " + Money.FormatWithCurrency(row.LastCost),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var cost = Cell(Money.FormatWithCurrency(row.Qty * row.LastCost), "MutedBrush", 100, false);
                Grid.SetColumn(cost, 1);
                grid.Children.Add(cost);

                border.Child = grid;
                SuggestPanel.Children.Add(border);
            }

            ListRows.Shade(SuggestPanel);
        }

        private void BuildLog()
        {
            LogPanel.Children.Clear();
            var rows = AuditRepo.Recent("", 60);
            LogTitle.Text = rows.Count == 0 ? "سجل الحركة" : "سجل الحركة · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                LogPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركة مسجلة بعد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = Row();
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var when = new TextBlock
                {
                    Text = row.At.ToString("dd/MM HH:mm"),
                    FontSize = 11,
                    MinWidth = 86,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("MutedBrush")
                };
                grid.Children.Add(when);

                var text = new TextBlock
                {
                    Text = row.Details,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(text, 1);
                grid.Children.Add(text);

                var who = new TextBlock
                {
                    Text = row.UserName,
                    FontSize = 11,
                    MinWidth = 80,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("MutedBrush")
                };
                Grid.SetColumn(who, 2);
                grid.Children.Add(who);

                border.Child = grid;
                LogPanel.Children.Add(border);
            }

            ListRows.Shade(LogPanel);
        }

        private void AddLine_Click(object sender, RoutedEventArgs e)
        {
            var material = LineMaterialBox.SelectedItem as Material;
            if (material == null)
            {
                Messages.Warn("البنود", "أضف مادة من صفحة المخزون أولاً.");
                return;
            }

            var qty = Money.Parse(LineQtyBox.Text);
            var cost = Money.Parse(LineCostBox.Text);
            if (qty <= 0)
            {
                Messages.Warn("البنود", "أدخل كمية صحيحة.");
                return;
            }
            if (cost <= 0) cost = material.Cost;

            _lines.Add(new PurchaseLine
            {
                MaterialId = material.Id,
                MaterialName = material.Name,
                Unit = material.Unit,
                Qty = qty,
                UnitCost = cost
            });

            LineQtyBox.Text = "1";
            LineCostBox.Text = "0";
            BuildLineRows();
        }

        private void SaveInvoice_Click(object sender, RoutedEventArgs e)
        {
            var supplier = SupplierBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                Messages.Warn("المورد", "أضف مورداً أولاً.");
                return;
            }
            if (_lines.Count == 0)
            {
                Messages.Warn("البنود", "أضف بنداً واحداً على الأقل.");
                return;
            }

            var paid = Money.Parse(PaidBox.Text);
            var total = _lines.Sum(l => l.LineTotal);
            if (paid < 0m)
            {
                Messages.Warn("المدفوع", "المدفوع لا يكون بالسالب.");
                return;
            }
            if (paid > total)
            {
                Messages.Warn("المدفوع", "المدفوع أكبر من إجمالي الفاتورة " + Money.FormatWithCurrency(total) + ".");
                return;
            }

            // a paid amount here becomes a real payment: treasury and expense move with it
            var id = PurchaseRepo.Add(supplier.Id, InvoiceBox.Text, paid, "", _lines);

            _lines.Clear();
            InvoiceBox.Text = "";
            PaidBox.Text = "0";
            _openInvoiceId = id;
            Refresh();
            Messages.Notice("تم حفظ الفاتورة وإضافة الكميات إلى المخزون.");
        }

        private void Statement_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            BuildStatement();
        }

        private void ReturnSupplier_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            BuildReturnHint();
        }

        private void BuildReturnHint()
        {
            var supplier = ReturnSupplierBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                ReturnButton.IsEnabled = false;
                ReturnHint.Text = "أضف مورداً أولاً.";
                return;
            }

            var purchases = PurchaseRepo.ForSupplier(supplier.Id, 1);
            ReturnButton.IsEnabled = purchases.Count > 0;
            ReturnHint.Text = purchases.Count == 0
                ? "لا توجد فاتورة شراء لهذا المورد."
                : "تفتح بنود فاتورة "
                  + (string.IsNullOrWhiteSpace(purchases[0].InvoiceNo) ? "بدون رقم" : purchases[0].InvoiceNo)
                  + " وتحدد الكمية الراجعة من كل بند.";
        }

        private void Return_Click(object sender, RoutedEventArgs e)
        {
            var supplier = ReturnSupplierBox.SelectedItem as Supplier;
            if (supplier == null) return;
            var purchases = PurchaseRepo.ForSupplier(supplier.Id, 1);
            if (purchases.Count == 0) return;
            var purchase = purchases[0];
            var lines = PurchaseRepo.Lines(purchase.Id);
            if (lines.Count == 0)
            {
                Messages.Warn("المرتجع", "هذه الفاتورة بلا بنود.");
                return;
            }

            var label = string.IsNullOrWhiteSpace(purchase.InvoiceNo) ? "بدون رقم" : purchase.InvoiceNo;
            var chosen = ReturnPickerWindow.Pick(Window.GetWindow(this), label, lines);
            if (chosen == null) return;

            try
            {
                SupplierAccountRepo.ReturnPurchase(purchase.Id, chosen, "مرتجع من فاتورة " + (purchase.InvoiceNo ?? ""));
                Refresh();
                Messages.Notice("تم تسجيل المرتجع وتعديل المخزون وحساب المورد.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل المرتجع", ex.Message);
            }
        }

        private void SuggestOrder_Click(object sender, RoutedEventArgs e)
        {
            var rows = SupplierAccountRepo.Suggested();
            if (rows.Count == 0)
            {
                Messages.Warn("طلب شراء", "لا يوجد صنف تحت حد التنبيه الآن.");
                return;
            }

            var lines = new List<PurchaseLine>();
            foreach (var row in rows)
            {
                lines.Add(new PurchaseLine
                {
                    MaterialId = row.MaterialId,
                    MaterialName = row.MaterialName,
                    Unit = row.Unit,
                    Qty = row.Qty,
                    UnitCost = row.LastCost
                });
            }

            var main = Window.GetWindow(this) as MainWindow;
            if (main == null)
            {
                Prefill(lines, null);
                return;
            }
            main.ShowPurchaseOrder(lines, null);
        }
    }
}
