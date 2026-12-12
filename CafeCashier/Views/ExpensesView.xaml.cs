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
    /// The expense log with its summary, its filters and the form that adds one. One page, no inner
    /// tabs: the figures at the top, the filters under them, the log and the form side by side.
    /// </summary>
    public partial class ExpensesView : UserControl
    {
        public event Action ExpensesChanged;

        private bool _loading;

        public ExpensesView()
        {
            InitializeComponent();
            MoneyButton.Bind(AmountBox, AddButton);
            foreach (var category in ExpenseCategories.All) CategoryBox.Items.Add(category);
            CategoryBox.SelectedIndex = 0;
            FromBox.Text = MonthStart();
            ToBox.Text = MonthEnd();
            Loaded += (s, e) => Refresh();
        }

        private string MonthStart()
        {
            var today = BusinessDate.Today(DateTime.Now);
            return new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
        }

        private string MonthEnd()
        {
            var today = BusinessDate.Today(DateTime.Now);
            return new DateTime(today.Year, today.Month, 1).AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
        }

        public void Refresh()
        {
            _loading = true;

            var chosenType = TypeBox.SelectedItem as string;
            TypeBox.Items.Clear();
            TypeBox.Items.Add("كل الأنواع");
            foreach (var name in ExpenseRepo.UsedCategories()) TypeBox.Items.Add(name);
            TypeBox.SelectedItem = chosenType != null && TypeBox.Items.Contains(chosenType) ? chosenType : TypeBox.Items[0];

            var from = (FromBox.Text ?? "").Trim();
            var to = (ToBox.Text ?? "").Trim();
            if (from.Length == 0) from = "0000-01-01";
            if (to.Length == 0) to = "9999-12-31";
            var type = TypeBox.SelectedIndex <= 0 ? null : TypeBox.SelectedItem as string;
            var search = (SearchBox.Text ?? "").Trim();

            var rows = ExpenseRepo.Filter(from, to, type, search);
            var total = rows.Sum(r => r.Amount);
            var average = rows.Count == 0 ? 0m : total / rows.Count;
            SummaryText.Text = "الإجمالي " + Money.FormatWithCurrency(total)
                + " · " + ArabicWords.Expenses(rows.Count)
                + " · المتوسط " + Money.FormatWithCurrency(average);

            ListTitle.Text = rows.Count == 0 ? "سجل المصروفات" : "سجل المصروفات · " + rows.Count.ToString();
            ListPanel.Children.Clear();

            if (rows.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد مصروفات في هذه الفترة. غيّر التاريخ أو النوع، أو سجّل مصروفاً من النموذج.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                });
                _loading = false;
                return;
            }

            var canDelete = CanDelete();
            foreach (var row in rows)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.BusinessDate + " · " + row.Category
                        + " · " + (string.IsNullOrWhiteSpace(row.Description) ? "بدون بيان" : row.Description)
                        + (row.IsSupplierPayment ? " · دفعة مورد" : ""),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                grid.Children.Add(text);

                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("DangerBrush"),
                    MinWidth = 100,
                    Margin = new Thickness(8, 0, 8, 0),
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                if (canDelete)
                {
                    var delete = new Button
                    {
                        Content = "حذف",
                        Style = (Style)FindResource("GhostButton"),
                        Padding = new Thickness(12, 3, 12, 3),
                        FontSize = 11,
                        VerticalAlignment = VerticalAlignment.Center,
                        Tag = row
                    };
                    delete.Click += Delete_Click;
                    Grid.SetColumn(delete, 2);
                    grid.Children.Add(delete);
                }

                border.Child = grid;
                ListPanel.Children.Add(border);
            }

            ListRows.Shade(ListPanel);
            _loading = false;
        }

        /// <summary>
        /// Deleting an expense is a money action, so it asks for its own permission. A manager keeps
        /// it even if the account predates the permission, because a manager holds every permission.
        /// </summary>
        private static bool CanDelete()
        {
            if (Session.Current != null && Session.Current.Role == UserRepo.Manager) return true;
            return Session.Can(Permissions.ExpensesDelete);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var row = (sender as Button).Tag as ExpenseRow;
            if (row == null) return;

            var what = row.Category + " بمبلغ " + Money.FormatWithCurrency(row.Amount);
            var question = row.IsSupplierPayment
                ? "حذف هذا المصروف يعكس دفعة المورد نفسها: تُحذف الدفعة والمصروف، وتُضاف حركة إرجاع للمبلغ في الخزنة الرئيسية وتبقى حركة الصرف الأصلية، وترتفع مديونية المورد بنفس المبلغ. كله معاً أو لا شيء. حذف " + what + "؟"
                : "حذف " + what + " نهائياً؟ لا يمكن الرجوع بعد الحذف.";
            if (!Messages.Ask("تأكيد الحذف", question, "حذف", "إلغاء")) return;

            try
            {
                var said = ExpenseRepo.Delete(row.Id, Session.Name);
                Refresh();
                if (ExpensesChanged != null) ExpensesChanged();
                Messages.Notice(said);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حذف المصروف", ex.Message);
            }
        }

        private void Filter_Changed(object sender, TextChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

        private void Type_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !IsLoaded) return;
            Refresh();
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(AmountBox.Text);
            if (amount <= 0)
            {
                Messages.Warn("المبلغ", "أدخل مبلغاً صحيحاً.");
                return;
            }

            var shift = ShiftRepo.Active();
            ExpenseRepo.Add(CategoryBox.SelectedItem as string, DescriptionBox.Text, amount,
                shift == null ? null : shift.ShiftId);

            AmountBox.Text = "0";
            DescriptionBox.Text = "";
            Refresh();
            if (ExpensesChanged != null) ExpensesChanged();
        }
    }
}
