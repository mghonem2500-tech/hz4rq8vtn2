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
    /// The suppliers' world in three tabs: the suppliers themselves (add, edit, search), a payments
    /// log of its own, and one supplier's account with a running balance.
    /// </summary>
    public partial class SupplierView : UserControl
    {
        private string _editingId;

        public SupplierView()
        {
            InitializeComponent();
            MoneyButton.Bind(PayBox, PayButton);
            PayMethodBox.Items.Add("نقداً");
            PayMethodBox.Items.Add("تحويل");
            PayMethodBox.SelectedIndex = 0;
        }

        public void Load()
        {
            var suppliers = SupplierRepo.All();
            FillSupplierBoxes(suppliers);
            BuildSuppliers();
            BuildPayments();
            Build();
            HeaderHint.Text = suppliers.Count == 0
                ? "لا يوجد موردون بعد"
                : ArabicWords.Items(suppliers.Count) + (suppliers.Count == 1 ? " مورد" : " موردين");
        }

        private void FillSupplierBoxes(List<Supplier> suppliers)
        {
            foreach (var box in new ComboBox[] { PaySupplierBox, SupplierBox })
            {
                var chosen = box.SelectedValue as string;
                box.Items.Clear();
                foreach (var supplier in suppliers) box.Items.Add(supplier);
                box.SelectedValuePath = "Id";
                if (chosen != null) box.SelectedValue = chosen;
                if (box.SelectedItem == null && box.Items.Count > 0) box.SelectedIndex = 0;
            }
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void BuildSuppliers()
        {
            SupplierPanel.Children.Clear();
            var search = (SearchBox.Text ?? "").Trim();
            var rows = SupplierRepo.All();
            if (search.Length > 0)
            {
                rows = rows.Where(s => (s.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                                       || (s.Phone ?? "").IndexOf(search, StringComparison.Ordinal) >= 0).ToList();
            }

            SupplierTitle.Text = search.Length > 0
                ? "نتائج البحث · " + rows.Count.ToString()
                : (rows.Count == 0 ? "الموردون" : "الموردون · " + rows.Count.ToString());

            if (rows.Count == 0)
            {
                SupplierPanel.Children.Add(new TextBlock
                {
                    Text = search.Length > 0 ? "لا يوجد مورد بهذا الاسم أو الرقم." : "أضف أول مورد من النموذج على اليمين.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var supplier in rows)
            {
                var balance = SupplierAccountRepo.Balance(supplier.Id);
                var border = new Border
                {
                    Background = Brush("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var name = new TextBlock
                {
                    Text = supplier.Name + (string.IsNullOrWhiteSpace(supplier.Phone) ? "" : " · " + supplier.Phone),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(name);

                var owed = new TextBlock
                {
                    Text = "المستحق " + Money.FormatWithCurrency(balance),
                    FontSize = 12,
                    MinWidth = 120,
                    Margin = new Thickness(8, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush(balance > 0m ? "DangerBrush" : "MutedBrush")
                };
                Grid.SetColumn(owed, 1);
                grid.Children.Add(owed);

                var edit = new Button
                {
                    Content = "تعديل",
                    Style = (Style)Application.Current.TryFindResource("GhostButton"),
                    Padding = new Thickness(12, 3, 12, 3),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    Tag = supplier.Id
                };
                edit.Click += EditSupplier_Click;
                Grid.SetColumn(edit, 2);
                grid.Children.Add(edit);

                border.Child = grid;
                SupplierPanel.Children.Add(border);
            }

            ListRows.Shade(SupplierPanel);
        }

        private void BuildPayments()
        {
            PaymentsPanel.Children.Clear();
            var rows = SupplierPaymentLog.Recent(60);
            PaymentsTitle.Text = rows.Count == 0 ? "سجل الدفعات" : "سجل الدفعات · " + rows.Count.ToString();
            if (rows.Count == 0)
            {
                PaymentsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد دفعات مسجلة بعد.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = Brush("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.SupplierName + " · " + row.MethodLabel + " · " + row.BusinessDate
                           + (string.IsNullOrWhiteSpace(row.Notes) ? "" : " · " + row.Notes),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = Brush("DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                PaymentsPanel.Children.Add(border);
            }

            ListRows.Shade(PaymentsPanel);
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
                StatementTitle.Text = "كشف الحساب";
                StatementPanel.Children.Add(new TextBlock
                {
                    Text = "أضف مورداً أولاً من تبويب الموردين.",
                    FontSize = 12,
                    Foreground = Brush("MutedBrush")
                });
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
                return;
            }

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

            ListRows.Shade(StatementPanel);
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            BuildSuppliers();
        }

        private void SaveSupplier_Click(object sender, RoutedEventArgs e)
        {
            var name = (SupplierNameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                Messages.Warn("المورد", "أدخل اسم المورد.");
                return;
            }

            var phone = (SupplierPhoneBox.Text ?? "").Trim();
            var notes = (SupplierNotesBox.Text ?? "").Trim();
            if (_editingId == null)
            {
                SupplierRepo.Add(name, phone, notes);
            }
            else
            {
                SupplierRepo.Update(_editingId, name, phone, notes);
            }

            ResetForm();
            Load();
        }

        private void NewSupplier_Click(object sender, RoutedEventArgs e)
        {
            ResetForm();
        }

        private void ResetForm()
        {
            _editingId = null;
            SupplierNameBox.Text = "";
            SupplierPhoneBox.Text = "";
            SupplierNotesBox.Text = "";
            FormTitle.Text = "مورد جديد";
            SaveSupplierButton.Content = "إضافة مورد";
            NewSupplierButton.Visibility = Visibility.Collapsed;
        }

        private void EditSupplier_Click(object sender, RoutedEventArgs e)
        {
            var id = (sender as Button).Tag as string;
            var supplier = id == null ? null : SupplierRepo.Get(id);
            if (supplier == null) return;
            _editingId = supplier.Id;
            SupplierNameBox.Text = supplier.Name;
            SupplierPhoneBox.Text = supplier.Phone;
            SupplierNotesBox.Text = supplier.Notes;
            FormTitle.Text = "تعديل مورد";
            SaveSupplierButton.Content = "حفظ التعديل";
            NewSupplierButton.Visibility = Visibility.Visible;
        }

        private void Pay_Click(object sender, RoutedEventArgs e)
        {
            var supplier = PaySupplierBox.SelectedItem as Supplier;
            if (supplier == null)
            {
                Messages.Warn("المورد", "أضف مورداً أولاً.");
                return;
            }
            var amount = Money.Parse(PayBox.Text);
            if (amount <= 0m)
            {
                Messages.Warn("المبلغ", "اكتب مبلغ الدفعة.");
                return;
            }

            var method = PayMethodBox.SelectedIndex == 1 ? "transfer" : "cash";
            try
            {
                SupplierAccountRepo.Pay(supplier.Id, amount, method, PayNoteBox.Text);
                PayBox.Text = "";
                PayNoteBox.Text = "";
                Load();
                Messages.Notice("تم تسجيل الدفعة وخصمها من الخزنة وإضافتها إلى المصروفات.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تسجيل الدفعة", ex.Message);
            }
        }

        internal void SelectFirstForRender()
        {
            if (SupplierBox.Items.Count > 0) SupplierBox.SelectedIndex = 0;
            Build();
            BuildPayments();
        }
    }
}
