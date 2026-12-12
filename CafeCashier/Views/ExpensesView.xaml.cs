using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class ExpensesView : UserControl
    {
        public event Action ExpensesChanged;

        public ExpensesView()
        {
            InitializeComponent();
            MoneyButton.Bind(AmountBox, AddButton);
            foreach (var category in ExpenseCategories.All) CategoryBox.Items.Add(category);
            CategoryBox.SelectedIndex = 0;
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
            var from = MonthStart();
            var to = MonthEnd();
            ListTitle.Text = "مصروفات الشهر " + from + " إلى " + to;

            var rows = ExpenseRepo.Between(from, to);
            TotalText.Text = Money.FormatWithCurrency(ExpenseRepo.Total(from, to));
            ListPanel.Children.Clear();
            // a card says what is inside it before he reads it
            ListTitle.Text = rows.Count == 0 ? "مصروفات الشهر" : "مصروفات الشهر · " + rows.Count.ToString();

            if (rows.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد مصروفات مسجلة هذا الشهر.",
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
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = row.Category + " · " + (string.IsNullOrWhiteSpace(row.Description) ? "بدون بيان" : row.Description)
                        + " · " + row.CreatedAt.ToString("dd/MM HH:mm"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                grid.Children.Add(text);

                var amount = new TextBlock
                {
                    Text = Money.FormatWithCurrency(row.Amount),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("DangerBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                ListPanel.Children.Add(border);
            }

            ListRows.Shade(ListPanel);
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
