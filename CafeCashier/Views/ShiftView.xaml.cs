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

        private readonly System.Windows.Threading.DispatcherTimer _watch;
        private decimal? _lastExpected;

        public ShiftView()
        {
            InitializeComponent();
            Loaded += (s, e) => { Refresh(); StartWatch(); };
            Unloaded += (s, e) => { if (_watch != null) _watch.Stop(); };
            _watch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _watch.Tick += (s, e) => WatchDrawer();
        }

        private void StartWatch()
        {
            if (_watch != null && !_watch.IsEnabled) _watch.Start();
        }

        /// <summary>
        /// The drawer pulse: whenever the expected cash changes, the summary flashes and says which
        /// way the money moved, so a sale rung up at another terminal is noticed here too.
        /// </summary>
        private void WatchDrawer()
        {
            try
            {
                var shift = ShiftRepo.Active();
                if (shift == null) { _lastExpected = null; return; }
                var expected = ShiftRepo.Totals(shift).ExpectedDrawer;
                if (_lastExpected.HasValue && expected != _lastExpected.Value)
                {
                    // Refresh first: the flash must never announce money the summary has not shown yet.
                    Refresh();
                    Pulse(expected - _lastExpected.Value);
                }
                _lastExpected = expected;
            }
            catch { }
        }

        internal void PulseForTest(decimal delta) { Pulse(delta); }

        private void Pulse(decimal delta)
        {
            if (Math.Abs(delta) < 0.005m) return;
            PulseText.Text = (delta > 0m ? "دخل الدرج " : "خرج من الدرج ") + Money.FormatWithCurrency(Math.Abs(delta));
            PulseText.Visibility = Visibility.Visible;

            var accent = (SolidColorBrush)FindResource("BrassBrush");
            var flash = new SolidColorBrush(Color.FromArgb(70, accent.Color.R, accent.Color.G, accent.Color.B));
            DrawerPulse.Background = flash;
            var fade = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(1.2));
            fade.Completed += delegate
            {
                DrawerPulse.Background = Brushes.Transparent;
                PulseText.Visibility = Visibility.Collapsed;
            };
            flash.BeginAnimation(SolidColorBrush.OpacityProperty, fade);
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
            if (UnitLine != null)
                UnitLine.Text = "المبالغ بـ " + SettingsRepo.Get("currency", "ج.م");
            BuildSummary(shift, totals);
            BuildMoves(shift);
            UpdateDifference();
        }

        private void BuildSummary(Shift shift, ShiftTotals totals)
        {
            SummaryGrid.Children.Clear();
            AddRow(0, "رصيد البداية", Money.Format(shift.StartCash), false);
            AddRow(1, "المبيعات", Money.Format(totals.SalesTotal), true);
            AddRow(2, "كاش", Money.Format(totals.CashSales), false);
            AddRow(3, "تحويل", Money.Format(totals.TransferSales), false);
            AddRow(4, "الخصومات", Money.Format(totals.DiscountTotal), false);
            AddRow(5, "إيداع نقدي", Money.Format(totals.CashIn), false);
            AddRow(6, "سحب نقدي", Money.Format(totals.CashOut), false);
            AddRow(7, "المتوقع في الدرج", Money.Format(totals.ExpectedDrawer), true);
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
            if (MovesTitle != null)
                MovesTitle.Text = moves.Count == 0 ? "حركة الخزنة" : "حركة الخزنة · " + moves.Count.ToString();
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
                    Text = Money.FormatWithCurrency(isIn ? move.Amount : -move.Amount),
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

        /// <summary>
        /// The counted cash is the cashier's own figure: the box starts empty and nothing is said
        /// about the drawer until a number is actually typed.
        /// </summary>
        private void UpdateDifference()
        {
            var shift = ShiftRepo.Active();
            if (shift == null) return;
            var totals = ShiftRepo.Totals(shift);
            var typed = (CountedBox.Text ?? "").Trim();
            // No count, no close: the drawer is never closed on a number nobody counted.
            CloseShiftButton.IsEnabled = typed.Length > 0;
            if (typed.Length == 0)
            {
                DifferenceText.Text = "اكتب النقدية المعدودة في الدرج.";
                DifferenceText.Foreground = (Brush)FindResource("MutedBrush");
                return;
            }
            var counted = Money.Parse(typed);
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

        /// <summary>The deposit and withdraw buttons stay dead until there is a real amount to move.</summary>
        private void MoveAmountBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            var amount = Money.Parse(MoveAmountBox.Text);
            var live = amount > 0m;
            CashInButton.IsEnabled = live;
            CashOutButton.IsEnabled = live;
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
                Messages.Error("تعذر فتح الوردية", ex.Message);
            }
        }

                private void CloseShift_Click(object sender, RoutedEventArgs e)
        {
            // A shift being closed is never interrupted by an update.
            UpdateGate.Enter();
            try { CloseShiftCore(sender, e); }
            finally { UpdateGate.Exit(); }
        }

        private void CloseShiftCore(object sender, RoutedEventArgs e)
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

            if (!Messages.Confirm("تأكيد إغلاق الوردية", message))
                return;

            try
            {
                var slip = ShiftRepo.CloseSlip(shift, counted);
                ShiftRepo.Close(shift.ShiftId, counted);
                Refresh();
                _lastExpected = null;
                if (ShiftChanged != null) ShiftChanged();
                if (slip != null)
                {
                    try { new ReceiptPreviewWindow(slip).Show(); } catch { }
                }
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إغلاق الوردية", ex.Message);
            }
        }

        private void CashIn_Click(object sender, RoutedEventArgs e) { AddMove("in"); }
        private void CashOut_Click(object sender, RoutedEventArgs e) { AddMove("out"); }

        private void AddMove(string kind)
        {
            var shift = ShiftRepo.Active();
            if (shift == null)
            {
                Messages.Warn("الوردية مغلقة", "افتح الوردية أولاً.");
                return;
            }

            var amount = Money.Parse(MoveAmountBox.Text);
            if (amount <= 0)
            {
                Messages.Warn("المبلغ", "أدخل مبلغاً صحيحاً.");
                return;
            }

            ShiftRepo.AddMove(shift.ShiftId, kind, amount, MoveReasonBox.Text);
            MoveAmountBox.Text = "0";
            MoveReasonBox.Text = "";
            Refresh();
        }
    }
}
