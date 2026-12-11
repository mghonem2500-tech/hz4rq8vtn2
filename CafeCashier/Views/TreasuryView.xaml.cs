using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class TreasuryView : UserControl
    {
        public event Action TreasuryChanged;

        public TreasuryView()
        {
            InitializeComponent();
            Loaded += (s, e) => Refresh();
        }

        public void Refresh()
        {
            BalanceText.Text = "الرصيد: " + Money.FormatWithCurrency(TreasuryRepo.Balance());
            ListPanel.Children.Clear();

            var rows = TreasuryRepo.Recent(60);
            if (rows.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركات خزنة.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var row in rows)
            {
                var isIn = string.Equals(row.Kind, "in", StringComparison.OrdinalIgnoreCase);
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

                grid.Children.Add(new TextBlock
                {
                    Text = (isIn ? "إيداع · " : "سحب · ") + (string.IsNullOrWhiteSpace(row.Reason) ? "بدون بيان" : row.Reason)
                        + " · " + row.CreatedAt.ToString("dd/MM HH:mm"),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush")
                });

                var amount = new TextBlock
                {
                    Text = (isIn ? "+" : "-") + Money.FormatWithCurrency(row.Amount),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource(isIn ? "SuccessBrush" : "DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                border.Child = grid;
                ListPanel.Children.Add(border);
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(AmountBox.Text);
            if (amount <= 0)
            {
                MessageBox.Show("أدخل مبلغاً صحيحاً.", "المبلغ", MessageBoxButton.OK, MessageBoxImage.Warning);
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
