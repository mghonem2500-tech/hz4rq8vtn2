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
    /// One supplier's account: what is owed, the whole history with a running balance, a place to
    /// record a payment, to send goods back, and the order the low shelves are asking for.
    /// </summary>
    public partial class SupplierView : UserControl
    {
        public SupplierView()
        {
            InitializeComponent();
            MoneyButton.Bind(PayBox, PayButton);
        }

        public void Load()
        {
            SupplierBox.Items.Clear();
            foreach (var supplier in SupplierRepo.All()) SupplierBox.Items.Add(supplier);
            if (SupplierBox.Items.Count > 0) SupplierBox.SelectedIndex = 0;
            BuildSuggestions();
            Build();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void Supplier_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            Build();
        }

        private void Build()
        {
            StatementPanel.Children.Clear();
            var supplier = SupplierBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                BalanceText.Text = "";
                PayButton.IsEnabled = false;
                ReturnButton.IsEnabled = false;
                ReturnHint.Text = "أضف مورداً أولاً من صفحة المشتريات.";
                return;
            }

            var balance = SupplierAccountRepo.Balance(supplier.Id);
            BalanceText.Text = "المستحق " + Money.FormatWithCurrency(balance);

            var rows = SupplierAccountRepo.Statement(supplier.Id);
            StatementTitle.Text = rows.Count == 0 ? "كشف الحساب" : "كشف الحساب · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                StatementPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركة على هذا المورد بعد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
            }
            else
            {
                foreach (var row in rows)
                {
                    var line = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var when = new TextBlock
                    {
                        Text = row.At.ToString("MM/dd"),
                        FontSize = 11,
                        Width = 46,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush("MutedBrush")
                    };
                    var what = new TextBlock
                    {
                        Text = row.KindLabel + (string.IsNullOrWhiteSpace(row.Reference) ? "" : " · " + row.Reference),
                        FontSize = 12,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush("TextBrush"),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    };
                    var amount = new TextBlock
                    {
                        Text = row.Debit > 0m ? Money.Format(row.Debit) : "-" + Money.Format(row.Credit),
                        FontSize = 12,
                        MinWidth = 80,
                        TextAlignment = TextAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush(row.Debit > 0m ? "TextBrush" : "SuccessBrush")
                    };
                    var running = new TextBlock
                    {
                        Text = "الرصيد " + Money.Format(row.Balance),
                        FontSize = 11,
                        MinWidth = 100,
                        TextAlignment = TextAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush("MutedBrush")
                    };

                    Grid.SetColumn(what, 1);
                    Grid.SetColumn(amount, 2);
                    Grid.SetColumn(running, 3);
                    line.Children.Add(when);
                    line.Children.Add(what);
                    line.Children.Add(amount);
                    line.Children.Add(running);
                    StatementPanel.Children.Add(line);
                }
            }

            ListRows.Shade(StatementPanel);

            var lastPurchase = PurchaseRepo.ForSupplier(supplier.Id, 1);
            ReturnButton.IsEnabled = lastPurchase.Count > 0;
            ReturnHint.Text = lastPurchase.Count == 0
                ? "لا توجد فاتورة شراء لهذا المورد."
                : "تفتح بنود فاتورة " + (string.IsNullOrWhiteSpace(lastPurchase[0].InvoiceNo) ? "بدون رقم" : lastPurchase[0].InvoiceNo)
                  + " وتحدد الكمية الراجعة من كل بند.";
        }

        private void Pay_Click(object sender, RoutedEventArgs e)
        {
            var supplier = SupplierBox.SelectedItem as Supplier;
            if (supplier == null) return;
            var amount = Money.Parse(PayBox.Text);
            if (amount <= 0m)
            {
                Messages.Warn("المبلغ", "اكتب مبلغ الدفعة.");
                return;
            }
            try
            {
                SupplierAccountRepo.Pay(supplier.Id, amount, "cash", PayNoteBox.Text);
                PayBox.Text = "";
                PayNoteBox.Text = "";
                Build();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الدفعة", ex.Message);
            }
        }

        private void Return_Click(object sender, RoutedEventArgs e)
        {
            var supplier = SupplierBox.SelectedItem as Supplier;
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
                Build();
                BuildSuggestions();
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
                    Qty = row.Qty,
                    UnitCost = row.LastCost
                });
            }

            var main = Window.GetWindow(this) as MainWindow;
            if (main == null) return;
            main.ShowPurchaseOrder(lines, null);
        }

        private void BuildSuggestions()
        {
            SuggestPanel.Children.Clear();
            var rows = SupplierAccountRepo.Suggested();
            SuggestHint.Text = rows.Count == 0
                ? "لا يوجد صنف تحت حد التنبيه"
                : ArabicWords.Items(rows.Count) + (rows.Count == 1 ? " يحتاج طلب" : " تحتاج طلب");
            if (rows.Count == 0)
            {
                SuggestPanel.Children.Add(new TextBlock
                {
                    Text = "أي مادة تصل حد التنبيه تظهر هنا بالكمية المقترحة.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var line = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.MaterialName + " · الرصيد " + Money.Qty(row.Stock) + " " + row.Unit
                           + " · حد التنبيه " + Money.Qty(row.LowStock) + " · اطلب " + Money.Qty(row.Qty) + " " + row.Unit,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                var cost = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Qty * row.LastCost),
                    FontSize = 12,
                    MinWidth = 90,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("MutedBrush")
                };
                Grid.SetColumn(cost, 1);
                line.Children.Add(text);
                line.Children.Add(cost);
                SuggestPanel.Children.Add(line);
            }
        }

        internal void SelectFirstForRender()
        {
            if (SupplierBox.Items.Count > 0) SupplierBox.SelectedIndex = 0;
            Build();
            BuildSuggestions();
        }
    }
}
