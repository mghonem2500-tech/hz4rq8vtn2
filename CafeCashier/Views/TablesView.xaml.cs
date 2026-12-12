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

        /// <summary>
        /// A card is designed at this size. The board then scales the cards so the whole shop fits
        /// the screen the counter actually has, instead of making the cashier scroll a grid all day.
        /// </summary>
        private const double BaseWidth = 200;
        private const double BaseHeight = 132;
        private const double Gap = 6;
        private const double MinScale = 0.7;
        private const double MaxScale = 1.15;

        private readonly DispatcherTimer _timer;
        private readonly Dictionary<string, TextBlock> _timerTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, TextBlock> _amountTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, Rental> _rentals = new Dictionary<string, Rental>();
        private readonly HashSet<string> _announcedLate = new HashSet<string>();
        private int _layoutKey = -1;

        public TablesView()
        {
            InitializeComponent();
            Loaded += (s, e) => { Build(); StartTimer(); };
            Unloaded += (s, e) => { if (_timer != null) _timer.Stop(); };
            TablesScroll.SizeChanged += (s, e) => { if (IsLoaded) Build(); };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => UpdateTimers();
        }

        private void StartTimer()
        {
            if (_timer != null && !_timer.IsEnabled) _timer.Start();
        }

        /// <summary>How many cards sit on one row, and how big they get, for the space available.</summary>
        private sealed class BoardLayout
        {
            public int Cols;
            public int Rows;
            public double Width;
            public double Height;
            public double Scale;
        }

        private BoardLayout LayoutFor(int count)
        {
            var availW = TablesScroll.ActualWidth - 6;
            var availH = TablesScroll.ActualHeight - 6;
            if (double.IsNaN(availW) || availW < 240) availW = 970;
            if (double.IsNaN(availH) || availH < 240) availH = 654;
            if (count < 1) count = 1;

            var best = new BoardLayout { Cols = 1, Rows = count, Scale = MinScale };
            var bestScale = 0.0;
            for (var cols = 1; cols <= count; cols++)
            {
                var rows = (int)Math.Ceiling(count / (double)cols);
                var cardW = (availW - Gap * 2 * cols) / cols;
                var cardH = (availH - Gap * 2 * rows) / rows;
                var scale = Math.Min(MaxScale, Math.Min(cardW / BaseWidth, cardH / BaseHeight));
                if (scale > bestScale + 0.0001)
                {
                    bestScale = scale;
                    best = new BoardLayout { Cols = cols, Rows = rows, Scale = scale };
                }
            }
            if (best.Scale < MinScale) best.Scale = MinScale;
            best.Width = BaseWidth * best.Scale;
            best.Height = BaseHeight * best.Scale;
            return best;
        }

        public void Build()
        {
            List<TableStatus> statuses;
            try { statuses = TableRepo.Statuses(); }
            catch (Exception ex)
            {
                TablesGrid.Children.Clear();
                TablesGrid.RowDefinitions.Clear();
                TablesGrid.ColumnDefinitions.Clear();
                TablesGrid.Children.Add(new TextBlock { Text = "تعذر تحميل الترابيزات: " + ex.Message, Margin = new Thickness(8) });
                return;
            }

            _timerTexts.Clear();
            _amountTexts.Clear();
            _rentals.Clear();

            int occupied = statuses.Count(s => s.IsOccupied);
            var late = 0;
            var now = DateTime.Now;
            foreach (var status in statuses)
                if (status.ActiveRental != null && RentalMath.Overtime(status.ActiveRental, now) > TimeSpan.Zero) late++;

            SummaryText.Text = ArabicWords.Tables(statuses.Count) + " · مشغولة " + occupied + " · فاضية " + (statuses.Count - occupied)
                               + (late > 0 ? " · متأخر: " + late : "");
            SummaryText.Foreground = (Brush)FindResource(late > 0 ? "DangerBrush" : "MutedBrush");

            if (statuses.Count == 0)
            {
                TablesGrid.Children.Clear();
                TablesGrid.Children.Add(new TextBlock
                {
                    Text = "لا توجد ترابيزات بعد. أضفها من صفحة الأقسام.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(8)
                });
                return;
            }

            var layout = LayoutFor(statuses.Count);
            var key = layout.Cols * 1000 + (int)Math.Round(layout.Scale * 100);
            if (key != _layoutKey || TablesGrid.Children.Count != statuses.Count)
            {
                _layoutKey = key;
                TablesGrid.Children.Clear();
                TablesGrid.RowDefinitions.Clear();
                TablesGrid.ColumnDefinitions.Clear();
                for (var c = 0; c < layout.Cols; c++)
                    TablesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.Width + Gap * 2) });
                for (var r = 0; r < layout.Rows; r++)
                    TablesGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.Height + Gap * 2) });

                for (var i = 0; i < statuses.Count; i++)
                {
                    var card = BuildCard(statuses[i], layout);
                    Grid.SetColumn(card, i % layout.Cols);
                    Grid.SetRow(card, i / layout.Cols);
                    TablesGrid.Children.Add(card);
                }
            }
            else
            {
                RefreshCards(statuses);
            }

            UpdateTimers();
        }

        /// <summary>A rebuild at the same size only refreshes what a card says, so the board does not blink.</summary>
        private void RefreshCards(List<TableStatus> statuses)
        {
            foreach (var status in statuses)
            {
                var card = TablesGrid.Children.OfType<Border>().FirstOrDefault(b => Equals(b.Tag, status.Table.Id));
                if (card == null) continue;
                TextBlock countText;
                if (_countTexts.TryGetValue(status.Table.Id, out countText))
                    countText.Text = status.OrderCount > 0 ? ArabicWords.Items(status.OrderCount) : "";
            }
        }

        private readonly Dictionary<string, TextBlock> _countTexts = new Dictionary<string, TextBlock>();

        private Border BuildCard(TableStatus status, BoardLayout layout)
        {
            var isRental = status.Table.IsRental;
            var occupied = status.IsOccupied;
            var s = layout.Scale;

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
                Width = layout.Width,
                Height = layout.Height,
                Margin = new Thickness(Gap),
                CornerRadius = new CornerRadius(14 * s),
                Padding = new Thickness(12 * s, 9 * s, 12 * s, 9 * s),
                Background = background,
                BorderBrush = border,
                BorderThickness = new Thickness(1.4),
                Cursor = Cursors.Hand,
                Tag = status.Table.Id
            };
            card.MouseLeftButtonUp += (s2, e) => { if (TableOpened != null) TableOpened(status.Table.Id); };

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
                FontSize = Math.Max(10, 16 * s),
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            top.Children.Add(name);

            var badge = new Border
            {
                CornerRadius = new CornerRadius(8 * s),
                Padding = new Thickness(7 * s, 1.5 * s, 7 * s, 1.5 * s),
                Background = occupied ? (Brush)FindResource("BrassBrush") : (Brush)FindResource("SurfaceAltBrush"),
                VerticalAlignment = VerticalAlignment.Center
            };
            badge.Child = new TextBlock
            {
                Text = isRental ? RentalMath.MachineLabel(status.Table.Name) : (occupied ? "مشغولة" : "فاضية"),
                FontSize = Math.Max(8, 10.5 * s),
                Foreground = occupied ? (Brush)FindResource("InkBrush") : (Brush)FindResource("MutedBrush")
            };
            Grid.SetColumn(badge, 1);
            top.Children.Add(badge);
            Grid.SetRow(top, 0);
            grid.Children.Add(top);

            // One fact per card: a free table says فاضية in the badge and nothing under it. A rental
            // table's badge names the machine, so its own word for free sits underneath.
            var subtitle = "";
            if (occupied)
                subtitle = string.IsNullOrWhiteSpace(status.CustomerName) ? "بدون اسم" : status.CustomerName;
            else if (isRental)
                subtitle = "متاحة";

            var customer = new TextBlock
            {
                Text = subtitle,
                FontSize = Math.Max(9, 11.5 * s),
                Margin = new Thickness(0, 3 * s, 0, 0),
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
                    FontSize = Math.Max(11, 18 * s),
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 4 * s, 0, 0),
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
                FontSize = Math.Max(10, 14 * s),
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("BrassBrush"),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            bottom.Children.Add(totalText);
            _amountTexts[status.Table.Id] = totalText;

            var countText = new TextBlock
            {
                Text = status.OrderCount > 0 ? ArabicWords.Items(status.OrderCount) : "",
                FontSize = Math.Max(8, 10.5 * s),
                Foreground = (Brush)FindResource("MutedBrush"),
                VerticalAlignment = VerticalAlignment.Bottom
            };
            Grid.SetColumn(countText, 1);
            bottom.Children.Add(countText);
            _countTexts[status.Table.Id] = countText;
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
                    timerText.Text = Money.Time(quote.Display);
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
                    amountText.Text = Money.FormatWithCurrency(quote.Amount + OrdersTotalOf(pair.Key));
                }
            }
        }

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
