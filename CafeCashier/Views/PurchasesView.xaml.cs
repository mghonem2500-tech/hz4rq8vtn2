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
    public partial class PurchasesView : UserControl
    {
        private readonly List<PurchaseLine> _lines = new List<PurchaseLine>();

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

            var chosenSupplier = SupplierBox.SelectedValue as string;
            SupplierBox.ItemsSource = suppliers;
            SupplierBox.SelectedValuePath = "Id";
            if (chosenSupplier != null) SupplierBox.SelectedValue = chosenSupplier;
            if (SupplierBox.SelectedItem == null && suppliers.Count > 0) SupplierBox.SelectedIndex = 0;

            var chosenStatement = StatementBox.SelectedValue as string;
            StatementBox.ItemsSource = suppliers;
            StatementBox.SelectedValuePath = "Id";
            if (chosenStatement != null) StatementBox.SelectedValue = chosenStatement;
            if (StatementBox.SelectedItem == null && suppliers.Count > 0) StatementBox.SelectedIndex = 0;

            var today = BusinessDate.Today(DateTime.Now);
            var from = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            var to = new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            MonthText.Text = "مشتريات الشهر " + Money.FormatWithCurrency(PurchaseRepo.TotalBetween(from, to));

            BuildSupplierRows(suppliers);
            BuildLineRows();
            BuildStatement();
        }

        /// <summary>Opens the purchases screen already carrying an order, so a suggestion is one tap from being saved.</summary>
        public void Prefill(List<PurchaseLine> lines, string supplierId)
        {
            _lines.Clear();
            if (lines != null) _lines.AddRange(lines);
            if (!string.IsNullOrEmpty(supplierId)) SupplierBox.SelectedValue = supplierId;
            BuildLineRows();
        }

        private void BuildSupplierRows(List<Supplier> suppliers)
        {
            SupplierPanel.Children.Clear();
            SupplierTitle.Text = suppliers.Count == 0 ? "الموردون" : "الموردون · " + suppliers.Count.ToString();
            if (suppliers.Count == 0)
            {
                SupplierPanel.Children.Add(new TextBlock
                {
                    Text = "لا يوجد موردون بعد.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var supplier in suppliers)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                border.Child = new TextBlock
                {
                    Text = supplier.Name + (string.IsNullOrWhiteSpace(supplier.Phone) ? "" : " · " + supplier.Phone)
                        + " · " + Money.FormatWithCurrency(PurchaseRepo.TotalFor(supplier.Id)),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                SupplierPanel.Children.Add(border);
            }

            ListRows.Shade(SupplierPanel);
        }

        private void BuildLineRows()
        {
            LinePanel.Children.Clear();
            foreach (var line in _lines)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 5, 10, 5),
                    Margin = new Thickness(0, 0, 0, 4)
                };
                border.Child = new TextBlock
                {
                    Text = line.MaterialName + " · " + Money.Format(line.Qty) + " × " + Money.FormatWithCurrency(line.UnitCost)
                        + " = " + Money.FormatWithCurrency(line.LineTotal),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                LinePanel.Children.Add(border);
            }

            LineTotalText.Text = Money.FormatWithCurrency(_lines.Sum(l => l.LineTotal));
        }

        private void BuildStatement()
        {
            StatementPanel.Children.Clear();
            PurchasePanel.Children.Clear();

            var supplier = StatementBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                return;
            }

            var total = PurchaseRepo.TotalFor(supplier.Id);
            var paid = PurchaseRepo.PaidFor(supplier.Id);
            AddStatementRow("إجمالي المشتريات", Money.FormatWithCurrency(total), "TextBrush");
            AddStatementRow("المدفوع", Money.FormatWithCurrency(paid), "SuccessBrush");
            AddStatementRow("المتبقي", Money.FormatWithCurrency(total - paid), total - paid > 0 ? "DangerBrush" : "TextBrush");

            var rows = PurchaseRepo.ForSupplier(supplier.Id, 20);
            if (rows.Count == 0)
            {
                PurchasePanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد فواتير لهذا المورد.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                border.Child = new TextBlock
                {
                    Text = row.BusinessDate + " · " + (string.IsNullOrWhiteSpace(row.InvoiceNo) ? "بدون رقم" : row.InvoiceNo)
                        + " · " + Money.FormatWithCurrency(row.Total) + " · مدفوع " + Money.FormatWithCurrency(row.Paid),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextBrush")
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
                Foreground = (Brush)FindResource("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            var amount = new TextBlock
            {
                Text = value,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource(brushKey),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(amount, 1);
            grid.Children.Add(amount);

            StatementPanel.Children.Add(grid);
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
            PurchaseRepo.Add(supplier.Id, InvoiceBox.Text, paid, "", _lines);

            _lines.Clear();
            InvoiceBox.Text = "";
            PaidBox.Text = "0";
            Refresh();
            Messages.Notice("تم حفظ الفاتورة وإضافة الكميات إلى المخزون.");
        }

        private void AddSupplier_Click(object sender, RoutedEventArgs e)
        {
            var name = (SupplierNameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                Messages.Warn("المورد", "أدخل اسم المورد.");
                return;
            }

            SupplierRepo.Add(name, (SupplierPhoneBox.Text ?? "").Trim(), "");
            SupplierNameBox.Text = "";
            SupplierPhoneBox.Text = "";
            Refresh();
        }

        private void Statement_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            BuildStatement();
        }
    }
}
