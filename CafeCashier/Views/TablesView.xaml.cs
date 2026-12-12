using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class TablesView : UserControl
    {
        public event Action<string> TableOpened;

        private readonly DispatcherTimer _timer;
        private readonly Dictionary<string, TextBlock> _timerTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, TextBlock> _amountTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, Rental> _rentals = new Dictionary<string, Rental>();

        public TablesView()
        {
            InitializeComponent();
            Loaded += (s, e) => { Build(); StartTimer(); };
            Unloaded += (s, e) => { if (_timer != null) _timer.Stop(); };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => UpdateTimers();
        }

        private void StartTimer()
        {
            if (_timer != null && !_timer.IsEnabled) _timer.Start();
        }

        public void Build()
        {
            TablesPanel.Children.Clear();
            _timerTexts.Clear();
            _amountTexts.Clear();
            _rentals.Clear();

            List<TableStatus> statuses;
            try { statuses = TableRepo.Statuses(); }
            catch (Exception ex)
            {
                TablesPanel.Children.Add(new TextBlock { Text = "تعذر تحميل الترابيزات: " + ex.Message, Margin = new Thickness(8) });
                return;
            }

            int occupied = statuses.Count(s => s.IsOccupied);
            var late = 0;
            var now = DateTime.Now;
            foreach (var status in statuses)
                if (status.ActiveRental != null && RentalMath.Overtime(status.ActiveRental, now) > TimeSpan.Zero) late++;

            SummaryText.Text = statuses.Count + " ترابيزة · مشغولة " + occupied + " · فاضية " + (statuses.Count - occupied)
                               + (late > 0 ? " · متأخر " + late : "");
            if (late > 0) SummaryText.Foreground = (Brush)FindResource("DangerBrush");
            else SummaryText.Foreground = (Brush)FindResource("MutedBrush");

            foreach (var status in statuses)
                TablesPanel.Children.Add(BuildCard(status));

            UpdateTimers();
        }

        private Border BuildCard(TableStatus status)
        {
            var isRental = status.Table.IsRental;
            var occupied = status.IsOccupied;

            Brush background = (Brush)FindResource("SurfaceBrush");
            Brush border = (Brush)FindResource("BorderBrush2");
            if (status.ActiveRental != null)
            {
                background = (Brush)FindResource("RentalBgBrush");
                border = (Brush)FindResource("RentalBorderBrush");
            }
            else if (occupied)
            {
                background = (Brush)FindResource("OccupiedBgBrush");
                border = (Brush)FindResource("OccupiedBorderBrush");
            }

            var card = new Border
            {
                Width = 218,
                Height = 142,
                Margin = new Thickness(6),
                CornerRadius = new CornerRadius(16),
                Padding = new Thickness(14, 12, 14, 12),
                Background = background,
                BorderBrush = border,
                BorderThickness = new Thickness(1.4),
                Cursor = Cursors.Hand,
                Tag = status.Table.Id
            };
            card.MouseLeftButtonUp += (s, e) => { if (TableOpened != null) TableOpened(status.Table.Id); };

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock
            {
                Text = status.Table.Name,
                FontSize = 17,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextBrush")
            };
            top.Children.Add(name);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 2, 8, 2),
                Background = occupied ? (Brush)FindResource("BrassBrush") : (Brush)FindResource("SurfaceAltBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock
            {
                Text = isRental ? "بلايستيشن" : (occupied ? "مشغولة" : "فاضية"),
                FontSize = 11,
                Foreground = occupied ? (Brush)FindResource("InkBrush") : (Brush)FindResource("MutedBrush")
            };
            Grid.SetColumn(badge, 1);
            top.Children.Add(badge);
            Grid.SetRow(top, 0);
            grid.Children.Add(top);

            var customer = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(status.CustomerName) ? (occupied ? "بدون اسم" : "متاحة") : status.CustomerName,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
                Foreground = (Brush)FindResource("MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(customer, 1);
            grid.Children.Add(customer);

            if (status.ActiveRental != null)
            {
                _rentals[status.Table.Id] = status.ActiveRental;
                var timer = new TextBlock
                {
                    Text = "00:00:00",
                    FontSize = 20,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 6, 0, 0),
                    Foreground = (Brush)FindResource("RentalTextBrush")
                };
                Grid.SetRow(timer, 2);
                grid.Children.Add(timer);
                _timerTexts[status.Table.Id] = timer;
            }
            else
            {
                var spacer = new Border();
                Grid.SetRow(spacer, 2);
                grid.Children.Add(spacer);
            }

            var bottom = new Grid();
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var totalText = new TextBlock
            {
                Text = status.OrdersTotal > 0 ? Money.FormatWithCurrency(status.OrdersTotal) : "",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("BrassBrush"),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            bottom.Children.Add(totalText);
            _amountTexts[status.Table.Id] = totalText;

            var countText = new TextBlock
            {
                Text = status.OrderCount > 0 ? status.OrderCount + " صنف" : "",
                FontSize = 11,
                Foreground = (Brush)FindResource("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            Grid.SetColumn(countText, 1);
            bottom.Children.Add(countText);
            Grid.SetRow(bottom, 3);
            grid.Children.Add(bottom);

            card.Child = grid;
            return card;
        }

        private void UpdateTimers()
        {
            if (_rentals.Count == 0) return;
            var now = DateTime.Now;
            foreach (var pair in _rentals)
            {
                TextBlock timerText;
                if (_timerTexts.TryGetValue(pair.Key, out timerText))
                {
                    var quote = RentalMath.Quote(pair.Value, now);
                    timerText.Text = quote.CountUp ? Money.Time(quote.Display) : Money.Time(quote.Display);
                    if (!quote.CountUp && quote.Expired)
                    {
                        var late = RentalMath.Overtime(pair.Value, now);
                        var minutes = (int)Math.Floor(late.TotalMinutes);
                        timerText.Text = minutes <= 0 ? "انتهى الوقت" : "متأخر " + RentalMath.MinutesWord(minutes);
                        timerText.Foreground = (Brush)FindResource("DangerBrush");
                        if (minutes > 0) Announce(pair.Key, pair.Value);
                    }
                }
                TextBlock amountText;
                if (_amountTexts.TryGetValue(pair.Key, out amountText))
                {
                    var quote = RentalMath.Quote(pair.Value, now);
                    var orders = 0m;
                    if (_amountTexts.ContainsKey(pair.Key)) { }
                    amountText.Text = Money.FormatWithCurrency(quote.Amount + OrdersTotalOf(pair.Key));
                }
            }
        }

        private readonly HashSet<string> _announcedLate = new HashSet<string>();

        /// <summary>
        /// One sound per rental the first time it goes past its time, never again for the same one,
        /// so the counter hears it once and the board does not beep every tick.
        /// </summary>
        private void Announce(string tableId, Rental rental)
        {
            if (_announcedLate.Contains(rental.Id)) return;
            _announcedLate.Add(rental.Id);
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { }
        }

        private decimal OrdersTotalOf(string tableId)
        {
            try { return OrderRepo.Total(tableId); }
            catch { return 0m; }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Build();
        }
    }
}
