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
            UpdateTransferHint();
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

        private void UpdateTransferHint()
        {
            if (TransferHint == null) return;
            var shift = ShiftRepo.Active();
            TransferHint.Text = shift == null
                ? "افتح وردية أولاً. التحويل يكون بين درج الوردية والخزنة."
                : "في الدرج " + Money.FormatWithCurrency(ShiftRepo.Totals(shift).ExpectedDrawer)
                  + " · في الخزنة " + Money.FormatWithCurrency(TreasuryRepo.Balance());
        }

        private void TransferAmount_Changed(object sender, TextChangedEventArgs e)
        {
            if (TransferButton == null) return;
            TransferButton.IsEnabled = Money.Parse(TransferAmountBox.Text) > 0m;
        }

        private void Transfer_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(TransferAmountBox.Text);
            if (amount <= 0m)
            {
                Messages.Warn("التحويل", "اكتب مبلغ التحويل.");
                return;
            }

            var toTreasury = TransferDirBox.SelectedIndex == 0;
            try
            {
                CashTransferRepo.Transfer(toTreasury ? CashTransferRepo.ToTreasury : CashTransferRepo.ToDrawer,
                    amount, TransferNoteBox.Text);
                TransferAmountBox.Text = "0";
                TransferNoteBox.Text = "";
                Refresh();
                if (TreasuryChanged != null) TreasuryChanged();
                Messages.Notice(toTreasury ? "تم نقل المبلغ من الدرج إلى الخزنة." : "تم نقل المبلغ من الخزنة إلى الدرج.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التحويل", ex.Message);
            }
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            var amount = Money.Parse(AmountBox.Text);
            if (amount <= 0)
            {
                Messages.Warn("المبلغ", "أدخل مبلغاً صحيحاً.");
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
