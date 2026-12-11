using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class ShiftView : UserControl
    {
        public event Action ShiftChanged;

        public ShiftView()
        {
            InitializeComponent();
            Loaded += (s, e) => Refresh();
        }

        public void Refresh()
        {
            DayText.Text = "يوم العمل: " + BusinessDate.Label(DateTime.Now);
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                OpenPanel.Visibility = Visibility.Visible;
                ActivePanel.Visibility = Visibility.Collapsed;
                CashierBox.Text = Environment.UserName;
                OpeningCashBox.Text = "0";
                MovesPanel.Children.Clear();
                return;
            }

            OpenPanel.Visibility = Visibility.Collapsed;
            ActivePanel.Visibility = Visibility.Visible;
            ActiveShiftText.Text = "الكاشير: " + shift.CashierName + " · بدأت " + shift.StartTime.ToString("hh:mm tt");

            var totals = ShiftRepo.Totals(shift);
            BuildSummary(shift, totals);
            BuildMoves(shift);
            CountedBox.Text = Money.Format(totals.ExpectedDrawer);
            UpdateDifference();
        }

        private void BuildSummary(Shift shift, ShiftTotals totals)
        {
            SummaryGrid.Children.Clear();
            AddRow(0, "رصيد البداية", Money.FormatWithCurrency(shift.StartCash), false);
            AddRow(1, "المبيعات", Money.FormatWithCurrency(totals.SalesTotal), true);
            AddRow(2, "كاش", Money.FormatWithCurrency(totals.CashSales), false);
            AddRow(3, "تحويل", Money.FormatWithCurrency(totals.TransferSales), false);
            AddRow(4, "الخصومات", Money.FormatWithCurrency(totals.DiscountTotal), false);
            AddRow(5, "إيداع نقدي", Money.FormatWithCurrency(totals.CashIn), false);
            AddRow(6, "سحب نقدي", Money.FormatWithCurrency(totals.CashOut), false);
            AddRow(7, "المتوقع في الدرج", Money.FormatWithCurrency(totals.ExpectedDrawer), true);
        }

        private void AddRow(int row, string label, string value, bool emphasize)
        {
            var labelText = new TextBlock
            {
                Text = label,
                FontSize = 13,
                Margin = new Thickness(0, 3, 0, 3),
                Foreground = (Brush)FindResource(emphasize ? "TextBrush" : "MutedBrush")
            };
            Grid.SetRow(labelText, row);
            Grid.SetColumn(labelText, 0);
            SummaryGrid.Children.Add(labelText);

            var valueText = new TextBlock
            {
                Text = value,
                FontSize = emphasize ? 15 : 13,
                FontWeight = emphasize ? FontWeights.SemiBold : FontWeights.Normal,
                Margin = new Thickness(0, 3, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                Foreground = (Brush)FindResource(emphasize ? "BrassBrush" : "TextBrush")
            };
            Grid.SetRow(valueText, row);
            Grid.SetColumn(valueText, 1);
            SummaryGrid.Children.Add(valueText);
        }

        private void BuildMoves(Shift shift)
        {
            MovesPanel.Children.Clear();
            var moves = ShiftRepo.Moves(shift.ShiftId);
            if (moves.Count == 0)
            {
                MovesPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد حركات نقدية.",
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            foreach (var move in moves)
            {
                var isIn = string.Equals(move.Kind, "in", StringComparison.OrdinalIgnoreCase);
                var row = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = (isIn ? "إيداع · " : "سحب · ") + (string.IsNullOrWhiteSpace(move.Reason) ? "بدون سبب" : move.Reason)
                        + " · " + move.CreatedAt.ToString("hh:mm tt"),
                    FontSize = 12,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                grid.Children.Add(text);

                var amount = new TextBlock
                {
                    Text = (isIn ? "+" : "-") + Money.FormatWithCurrency(move.Amount),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Foreground = (Brush)FindResource(isIn ? "SuccessBrush" : "DangerBrush")
                };
                Grid.SetColumn(amount, 1);
                grid.Children.Add(amount);

                row.Child = grid;
                MovesPanel.Children.Add(row);
            }
        }

        private void UpdateDifference()
        {
            var shift = ShiftRepo.Active();
            if (shift == null) return;
            var totals = ShiftRepo.Totals(shift);
            var counted = Money.Parse(CountedBox.Text);
            var difference = counted - totals.ExpectedDrawer;
            if (Math.Abs(difference) < 0.005m)
            {
                DifferenceText.Text = "الدرج مطابق للمتوقع.";
                DifferenceText.Foreground = (Brush)FindResource("SuccessBrush");
            }
            else
            {
                DifferenceText.Text = (difference > 0 ? "زيادة " : "عجز ") + Money.FormatWithCurrency(Math.Abs(difference));
                DifferenceText.Foreground = (Brush)FindResource("DangerBrush");
            }
        }

        private void CountedBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            UpdateDifference();
        }

        private void OpenShift_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var shift = ShiftRepo.Open(CashierBox.Text, Money.Parse(OpeningCashBox.Text));
                Refresh();
                if (ShiftChanged != null) ShiftChanged();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "تعذر فتح الوردية", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CloseShift_Click(object sender, RoutedEventArgs e)
        {
            var shift = ShiftRepo.Active();
            if (shift == null) return;

            var totals = ShiftRepo.Totals(shift);
            var counted = Money.Parse(CountedBox.Text);
            var difference = counted - totals.ExpectedDrawer;
            var message = "إجمالي المبيعات: " + Money.FormatWithCurrency(totals.SalesTotal)
                + "\nالمتوقع في الدرج: " + Money.FormatWithCurrency(totals.ExpectedDrawer)
                + "\nالمعدود: " + Money.FormatWithCurrency(counted)
                + "\nالفرق: " + Money.FormatWithCurrency(difference)
                + "\n\nهل تريد إغلاق الوردية؟";

            if (MessageBox.Show(message, "تأكيد إغلاق الوردية", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                ShiftRepo.Close(shift.ShiftId, counted);
                Refresh();
                if (ShiftChanged != null) ShiftChanged();
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "تعذر إغلاق الوردية", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CashIn_Click(object sender, RoutedEventArgs e) { AddMove("in"); }
        private void CashOut_Click(object sender, RoutedEventArgs e) { AddMove("out"); }

        private void AddMove(string kind)
        {
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                MessageBox.Show("افتح الوردية أولاً.", "الوردية مغلقة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var amount = Money.Parse(MoveAmountBox.Text);
            if (amount <= 0)
            {
                MessageBox.Show("أدخل مبلغاً صحيحاً.", "المبلغ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            ShiftRepo.AddMove(shift.ShiftId, kind, amount, MoveReasonBox.Text);
            MoveAmountBox.Text = "0";
            MoveReasonBox.Text = "";
            Refresh();
        }
    }
}
