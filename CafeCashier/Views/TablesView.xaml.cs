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
    /// <summary>
    /// The floor. One tile per table, coloured by what that table is doing at this moment, with the
    /// money and the clock on the tile so the cashier never opens a table to find out. A section
    /// strip across the top narrows the board to one part of the shop, and a strip above it carries
    /// the shop's totals and the four things a cashier does to the floor: a new table, moving a
    /// session, merging two, and closing one.
    ///
    /// The board is drawn once per change and then only its words are refreshed, so a cheap machine
    /// pays for twenty-three tiles once, not once a second.
    /// </summary>
    public partial class TablesView : UserControl
    {
        public event Action<string> TableOpened;

        private const string AllGroup = "*";
        private const double BaseWidth = 224;
        private const double BaseHeight = 164;
        private const double Gap = 7;
        private const double MinScale = 0.55;
        private const double MaxScale = 1.2;
        private const int WarnMinutes = 5;

        private readonly DispatcherTimer _timer;
        private readonly Dictionary<string, TextBlock> _timeTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, TextBlock> _amountTexts = new Dictionary<string, TextBlock>();
        private readonly Dictionary<string, Rental> _rentals = new Dictionary<string, Rental>();
        private readonly Dictionary<string, decimal> _rentalOrderTotals = new Dictionary<string, decimal>();
        private readonly Dictionary<string, bool> _rentalWarned = new Dictionary<string, bool>();
        private readonly Dictionary<string, DateTime> _sessions = new Dictionary<string, DateTime>();
        private readonly HashSet<string> _announcedLate = new HashSet<string>();

        private List<TableStatus> _statuses = new List<TableStatus>();
        private string _group = AllGroup;
        private string _mode;
        private string _sourceId;
        private string _builtKey = "";

        public TablesView()
        {
            InitializeComponent();
            Loaded += (s, e) => { Build(); StartTimer(); };
            Unloaded += (s, e) => { if (_timer != null) _timer.Stop(); };
            TablesScroll.SizeChanged += (s, e) => { if (IsLoaded || TablesScroll.ActualWidth > 240) Build(); };
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => UpdateTimers();
        }

        private void StartTimer()
        {
            if (_timer != null && !_timer.IsEnabled) _timer.Start();
        }

        // ---------------- groups ----------------

        private sealed class FloorGroup
        {
            public string Key;
            public string Label;
            public List<TableStatus> Tables = new List<TableStatus>();
        }

        /// <summary>
        /// A regular table sits in the section the shop put it in. A rental machine belongs to its
        /// machine instead, because that is what the counter calls it: بلياردو and بلايستيشن are the
        /// two groups he asked to see across the top, and both of them are machines, not rooms.
        /// </summary>
        private static string GroupKey(TableStatus status)
        {
            if (status.Table.IsRental) return "m:" + RentalMath.MachineLabel(status.Table.Name);
            var section = (status.Table.Section ?? "").Trim();
            return "s:" + (section.Length == 0 ? "بدون قسم" : section);
        }

        private static string GroupLabel(TableStatus status)
        {
            if (status.Table.IsRental) return RentalMath.MachineLabel(status.Table.Name);
            var section = (status.Table.Section ?? "").Trim();
            return section.Length == 0 ? "بدون قسم" : section;
        }

        private List<FloorGroup> Groups()
        {
            var groups = new List<FloorGroup>();
            var byKey = new Dictionary<string, FloorGroup>();
            foreach (var name in TableRepo.Sections())
            {
                var key = "s:" + name;
                if (byKey.ContainsKey(key)) continue;
                var group = new FloorGroup { Key = key, Label = name };
                groups.Add(group);
                byKey[key] = group;
            }
            foreach (var status in _statuses)
            {
                var key = GroupKey(status);
                FloorGroup group;
                if (!byKey.TryGetValue(key, out group))
                {
                    group = new FloorGroup { Key = key, Label = GroupLabel(status) };
                    groups.Add(group);
                    byKey[key] = group;
                }
                group.Tables.Add(status);
            }
            return groups.Where(g => g.Tables.Count > 0).ToList();
        }

        private List<TableStatus> SelectedTables()
        {
            if (_group == AllGroup) return _statuses;
            return _statuses.Where(s => GroupKey(s) == _group).ToList();
        }

        // ---------------- build ----------------

        public void Build()
        {
            try { _statuses = TableRepo.Statuses(); }
            catch (Exception ex)
            {
                _statuses = new List<TableStatus>();
                EmptyText.Text = "تعذر تحميل الترابيزات: " + ex.Message;
                EmptyText.Visibility = Visibility.Visible;
                TablesGrid.Visibility = Visibility.Collapsed;
                return;
            }

            LoadSessions();
            var groups = Groups();
            var tabs = new List<FloorGroup> { new FloorGroup { Key = AllGroup, Label = "الكل" } };
            tabs[0].Tables.AddRange(_statuses);
            tabs.AddRange(groups);
            if (!tabs.Any(t => t.Key == _group)) _group = AllGroup;

            BuildStrip();
            BuildTabs(tabs);
            BuildBoard();
            UpdateTimers();
        }

        /// <summary>
        /// When a table's session began. The program has no separate "opened at" column, and the
        /// honest record of when somebody sat down is the first thing they ordered, so the clock on
        /// a table counts from the first line still open on it.
        /// </summary>
        private void LoadSessions()
        {
            _sessions.Clear();
            try
            {
                foreach (var row in Db.Query(
                    "SELECT table_id, MIN(created_at) AS started FROM order_lines GROUP BY table_id",
                    r => new { Id = Db.S(r, "table_id"), Started = Db.Dt(r, "started") }))
                {
                    if (row.Started > DateTime.MinValue) _sessions[row.Id] = row.Started;
                }
            }
            catch { _sessions.Clear(); }
        }

        private void BuildStrip()
        {
            var busy = _statuses.Count(s => s.IsOccupied);
            decimal open = 0;
            foreach (var status in _statuses)
            {
                open += status.OrdersTotal;
                if (status.ActiveRental != null) open += RentalMath.Quote(status.ActiveRental, DateTime.Now).Amount;
            }

            BusyText.Text = busy + " مشغولة من " + _statuses.Count;
            BusyText.Foreground = (Brush)FindResource(busy > 0 ? "TextBrush" : "MutedBrush");
            OpenText.Text = "المفتوح " + Money.FormatWithCurrency(open);

            var soon = new List<string>();
            foreach (var status in _statuses)
            {
                if (status.ActiveRental == null) continue;
                var quote = RentalMath.Quote(status.ActiveRental, DateTime.Now);
                if (quote.CountUp) continue;
                if (quote.Expired || quote.Display.TotalSeconds <= WarnMinutes * 60) soon.Add(status.Table.Name);
            }
            if (soon.Count > 0)
            {
                WarnText.Text = "الوقت قرب يخلص: " + string.Join("، ", soon.ToArray());
                WarnChip.Visibility = Visibility.Visible;
            }
            else
            {
                WarnChip.Visibility = Visibility.Collapsed;
            }

            if (_mode == null)
            {
                ModeHint.Visibility = Visibility.Collapsed;
                CancelModeButton.Visibility = Visibility.Collapsed;
            }
            else
            {
                ModeHint.Text = ModeHintFor();
                ModeHint.Visibility = Visibility.Visible;
                CancelModeButton.Visibility = Visibility.Visible;
            }
            NewTableButton.IsEnabled = _mode == null;
        }

        private string ModeHintFor()
        {
            var source = SourceName();
            if (_mode == "close") return "الإغلاق: اختر الترابيزة اللي هتقفلها";
            if (_mode == "move")
                return source == null ? "النقل: اختر الترابيزة اللي عليها الحساب" : "النقل: اختر الترابيزة الجديدة بعد " + source;
            if (_mode == "merge")
                return source == null ? "الدمج: اختر الترابيزة اللي هتتضم" : "الدمج: اختر الترابيزة اللي هتستقبل بعد " + source;
            return "";
        }

        private string SourceName()
        {
            if (_sourceId == null) return null;
            var status = _statuses.FirstOrDefault(s => s.Table.Id == _sourceId);
            return status == null ? null : status.Table.Name;
        }

        private void BuildTabs(List<FloorGroup> tabs)
        {
            SectionPanel.Children.Clear();
            foreach (var tab in tabs)
            {
                var selected = tab.Key == _group;
                var busy = tab.Tables.Count(t => t.IsOccupied);
                var button = new Button
                {
                    Style = (Style)FindResource(selected ? "PrimaryButton" : "GhostButton"),
                    Margin = new Thickness(0, 0, 6, 6),
                    Padding = new Thickness(14, 7, 14, 7),
                    Tag = tab.Key
                };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock
                {
                    Text = tab.Label,
                    FontSize = 13.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource(selected ? "InkBrush" : "TextBrush")
                });
                row.Children.Add(new TextBlock
                {
                    // The word between the two numbers is what makes the chip readable in one
                    // direction only: "3 مشغولة من 20" cannot be read as 20 busy of 3.
                    Text = busy + " مشغولة من " + tab.Tables.Count,
                    FontSize = 11.5,
                    Margin = new Thickness(8, 0, 0, 0),
                    Foreground = (Brush)FindResource(selected ? "InkBrush" : "MutedBrush")
                });
                button.Content = row;
                button.Click += (s, e) =>
                {
                    _group = (string)((Button)s).Tag;
                    _mode = null;
                    _sourceId = null;
                    Build();
                };
                SectionPanel.Children.Add(button);
            }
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
            if (double.IsNaN(availH) || availH < 240) availH = 620;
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

        private void BuildBoard()
        {
            var tables = SelectedTables();

            _timeTexts.Clear();
            _amountTexts.Clear();
            _rentals.Clear();
            _rentalOrderTotals.Clear();
            _rentalWarned.Clear();

            if (tables.Count == 0)
            {
                TablesGrid.Children.Clear();
                TablesGrid.RowDefinitions.Clear();
                TablesGrid.ColumnDefinitions.Clear();
                EmptyText.Visibility = Visibility.Visible;
                TablesGrid.Visibility = Visibility.Collapsed;
                _builtKey = "";
                return;
            }
            EmptyText.Visibility = Visibility.Collapsed;
            TablesGrid.Visibility = Visibility.Visible;

            var layout = LayoutFor(tables.Count);
            var key = _group + "|" + layout.Cols + "x" + (int)Math.Round(layout.Scale * 100) + "|" + _mode + "|" + _sourceId + "|" + DataKey(tables);
            if (key == _builtKey && TablesGrid.Children.Count == tables.Count) return;
            _builtKey = key;

            TablesGrid.Children.Clear();
            TablesGrid.RowDefinitions.Clear();
            TablesGrid.ColumnDefinitions.Clear();
            for (var c = 0; c < layout.Cols; c++)
                TablesGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(layout.Width + Gap * 2) });
            for (var r = 0; r < layout.Rows; r++)
                TablesGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(layout.Height + Gap * 2) });

            for (var i = 0; i < tables.Count; i++)
            {
                var card = BuildCard(tables[i], layout);
                Grid.SetColumn(card, i % layout.Cols);
                Grid.SetRow(card, i / layout.Cols);
                TablesGrid.Children.Add(card);
            }
        }

        /// <summary>The facts a tile prints. A change here is the only reason to redraw the board.</summary>
        private static string DataKey(List<TableStatus> tables)
        {
            var parts = new List<string>();
            foreach (var status in tables)
            {
                parts.Add(status.Table.Id + ":" + status.OrderCount + ":" + status.OrdersTotal.ToString("0.##")
                          + ":" + (status.CustomerName ?? "") + ":" + (status.ActiveRental == null ? "" : status.ActiveRental.Id));
            }
            return string.Join(",", parts.ToArray());
        }

        // ---------------- tiles ----------------

        private enum TileState { Free, Seated, Order, Billiard, Station }

        private static bool IsBilliard(string tableName)
        {
            return (tableName ?? "").IndexOf("بليارد", StringComparison.Ordinal) >= 0;
        }

        private static TileState StateOf(TableStatus status)
        {
            if (status.Table.IsRental) return IsBilliard(status.Table.Name) ? TileState.Billiard : TileState.Station;
            if (status.OrderCount > 0) return TileState.Order;
            if (!string.IsNullOrWhiteSpace(status.CustomerName)) return TileState.Seated;
            return TileState.Free;
        }

        private Border BuildCard(TableStatus status, BoardLayout layout)
        {
            var s = layout.Scale;
            var state = StateOf(status);
            var rental = status.ActiveRental;
            var now = DateTime.Now;

            var background = (Brush)FindResource("SurfaceBrush");
            var borderBrush = (Brush)FindResource("BorderBrush2");
            var accent = (Brush)FindResource("MutedBrush");
            var badgeBg = (Brush)FindResource("SurfaceAltBrush");
            var badgeFg = (Brush)FindResource("MutedBrush");
            var badgeWord = "فاضية";

            switch (state)
            {
                case TileState.Seated:
                    background = (Brush)FindResource("OccupiedBgBrush");
                    borderBrush = (Brush)FindResource("OccupiedBorderBrush");
                    badgeBg = (Brush)FindResource("OccupiedBorderBrush");
                    badgeFg = (Brush)FindResource("InkBrush");
                    badgeWord = "مشغولة";
                    break;
                case TileState.Order:
                    background = (Brush)FindResource("OrderBgBrush");
                    borderBrush = (Brush)FindResource("OrderBorderBrush");
                    badgeBg = (Brush)FindResource("BrassBrush");
                    badgeFg = (Brush)FindResource("InkBrush");
                    badgeWord = "فيها أوردر";
                    break;
                case TileState.Billiard:
                    background = (Brush)FindResource("RentalBgBrush");
                    borderBrush = (Brush)FindResource("RentalBorderBrush");
                    accent = (Brush)FindResource("RentalTextBrush");
                    if (rental != null)
                    {
                        badgeBg = (Brush)FindResource("RentalBorderBrush");
                        badgeFg = Brushes.White;
                        badgeWord = "شغالة";
                    }
                    break;
                case TileState.Station:
                    background = (Brush)FindResource("StationBgBrush");
                    borderBrush = (Brush)FindResource("StationBorderBrush");
                    accent = (Brush)FindResource("StationTextBrush");
                    if (rental != null)
                    {
                        badgeBg = (Brush)FindResource("StationBorderBrush");
                        badgeFg = Brushes.White;
                        badgeWord = "شغالة";
                    }
                    break;
            }

            var warn = false;
            var quote = rental == null ? null : RentalMath.Quote(rental, now);
            if (quote != null && !quote.CountUp)
            {
                if (quote.Expired)
                {
                    warn = true;
                    badgeWord = "متأخر";
                }
                else if (quote.Display.TotalSeconds <= WarnMinutes * 60)
                {
                    warn = true;
                    badgeWord = "قرب يخلص";
                }
            }
            if (warn)
            {
                badgeBg = (Brush)FindResource("DangerBrush");
                badgeFg = Brushes.White;
                borderBrush = (Brush)FindResource("DangerBrush");
            }

            var card = new Border
            {
                Width = layout.Width,
                Height = layout.Height,
                Margin = new Thickness(Gap),
                CornerRadius = new CornerRadius(Math.Max(10, 16 * s)),
                Padding = new Thickness(13 * s, 10 * s, 13 * s, 9 * s),
                Background = background,
                BorderBrush = borderBrush,
                BorderThickness = new Thickness(warn ? 2.2 : 1.4),
                Cursor = Cursors.Hand,
                Tag = status.Table.Id
            };
            if (!IsEligible(status))
            {
                card.Opacity = 0.45;
            }
            if (status.Table.Id == _sourceId)
            {
                card.BorderBrush = (Brush)FindResource("BrassBrush");
                card.BorderThickness = new Thickness(2.8);
                card.Opacity = 1.0;
            }
            card.MouseLeftButtonUp += (s2, e) => OnTileClick(status.Table.Id);

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            top.Children.Add(new TextBlock
            {
                Text = status.Table.Name,
                FontSize = Math.Max(11.5, 17 * s),
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var badge = new Border
            {
                CornerRadius = new CornerRadius(9 * s),
                Padding = new Thickness(8 * s, 2.5 * s, 8 * s, 2.5 * s),
                Background = badgeBg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6 * s, 0, 0, 0)
            };
            badge.Child = new TextBlock
            {
                Text = badgeWord,
                FontSize = Math.Max(9.5, 11.5 * s),
                FontWeight = FontWeights.SemiBold,
                Foreground = badgeFg,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(badge, 1);
            top.Children.Add(badge);
            Grid.SetRow(top, 0);
            grid.Children.Add(top);

            var middle = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4 * s, 0, 4 * s)
            };

            var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var secondary = "";
            var money = "";

            if (state == TileState.Order)
            {
                middle.Children.Add(new TextBlock
                {
                    Text = Money.FormatWithCurrency(status.OrdersTotal),
                    FontSize = Math.Max(13, 21 * s),
                    FontWeight = FontWeights.Bold,
                    Foreground = (Brush)FindResource("BrassBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                var clock = new TextBlock
                {
                    Text = "الجلسة 00:00:00",
                    FontSize = Math.Max(10, 11.5 * s),
                    Foreground = (Brush)FindResource("TextBrush"),
                    Margin = new Thickness(0, 3 * s, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                middle.Children.Add(clock);
                _timeTexts[status.Table.Id] = clock;
                secondary = ArabicWords.Items(status.OrderCount);
            }
            else if (state == TileState.Seated)
            {
                middle.Children.Add(new TextBlock
                {
                    Text = status.CustomerName,
                    FontSize = Math.Max(11, 15 * s),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = Math.Max(60, layout.Width - 20)
                });
                middle.Children.Add(new TextBlock
                {
                    Text = "من غير أوردر",
                    FontSize = Math.Max(9.5, 11.5 * s),
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(0, 3 * s, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }
            else if (state == TileState.Free)
            {
                middle.Children.Add(new TextBlock
                {
                    Text = ArabicWords.Chairs(status.Table.Capacity),
                    FontSize = Math.Max(10.5, 13.5 * s),
                    Foreground = (Brush)FindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }
            else if (rental == null)
            {
                middle.Children.Add(new TextBlock
                {
                    Text = "نص ساعة " + Money.Format(RentalRepo.Rate30) + " · ساعة " + Money.Format(RentalRepo.Rate60),
                    FontSize = Math.Max(10, 12.5 * s),
                    Foreground = (Brush)FindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
            }
            else
            {
                var clock = new TextBlock
                {
                    Text = "00:00:00",
                    FontSize = Math.Max(13, 21 * s),
                    FontWeight = FontWeights.Bold,
                    Foreground = accent,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                middle.Children.Add(clock);
                _timeTexts[status.Table.Id] = clock;
                middle.Children.Add(new TextBlock
                {
                    Text = RentalMath.TypeLabel(rental.RentalType),
                    FontSize = Math.Max(9.5, 11.5 * s),
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(0, 3 * s, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                _rentals[status.Table.Id] = rental;
                _rentalWarned[status.Table.Id] = warn;
                var orders = OrdersTotalOf(status.Table.Id);
                _rentalOrderTotals[status.Table.Id] = orders;
                money = Money.FormatWithCurrency(quote.Amount + orders);
                secondary = "";
            }

            if (!string.IsNullOrEmpty(secondary))
            {
                bottom.Children.Add(new TextBlock
                {
                    Text = secondary,
                    FontSize = Math.Max(9.5, 11.5 * s),
                    Foreground = (Brush)FindResource("MutedBrush"),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 8 * s, 0)
                });
            }
            if (!string.IsNullOrEmpty(money))
            {
                var amount = new TextBlock
                {
                    Text = money,
                    FontSize = Math.Max(11, 15 * s),
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("BrassBrush"),
                    VerticalAlignment = VerticalAlignment.Bottom
                };
                bottom.Children.Add(amount);
                _amountTexts[status.Table.Id] = amount;
            }

            Grid.SetRow(middle, 1);
            grid.Children.Add(middle);
            Grid.SetRow(bottom, 2);
            grid.Children.Add(bottom);

            card.Child = grid;
            return card;
        }

        /// <summary>
        /// Which tiles the button in the strip can be used on right now. Outside a mode every tile
        /// is live, because tapping it opens the table.
        /// </summary>
        private bool IsEligible(TableStatus status)
        {
            if (_mode == null) return true;
            var id = status.Table.Id;
            if (_mode == "close") return status.IsOccupied;
            if (_sourceId == null) return status.IsOccupied;
            if (id == _sourceId) return true;
            if (_mode == "merge") return status.IsOccupied;
            return !status.IsOccupied;
        }

        // ---------------- actions ----------------

        private void OnTileClick(string tableId)
        {
            var status = _statuses.FirstOrDefault(s => s.Table.Id == tableId);
            if (status == null) return;

            if (_mode == null)
            {
                if (TableOpened != null) TableOpened(tableId);
                return;
            }

            if (_mode == "close")
            {
                if (!status.IsOccupied)
                {
                    Messages.Notice("الترابيزة " + status.Table.Name + " فاضية، مفيش حاجة تتقفل.");
                    return;
                }
                // Closing a table is the bill screen's job, with its payment method, discount and
                // printed receipt. The board only takes the cashier there; it never settles a bill.
                _mode = null;
                Build();
                if (TableOpened != null) TableOpened(tableId);
                return;
            }

            if (_sourceId == null)
            {
                if (!status.IsOccupied)
                {
                    Messages.Notice("اختار ترابيزة عليها حساب الأول.");
                    return;
                }
                _sourceId = tableId;
                Build();
                return;
            }

            if (tableId == _sourceId)
            {
                _sourceId = null;
                Build();
                return;
            }

            var source = _statuses.FirstOrDefault(s => s.Table.Id == _sourceId);
            if (source == null)
            {
                _sourceId = null;
                Build();
                return;
            }

            if (_mode == "merge" && !status.IsOccupied)
            {
                Messages.Notice("الدمج بيحتاج ترابيزة عليها حساب. للنقل استخدم «نقل».");
                return;
            }
            if (_mode == "move" && status.IsOccupied)
            {
                Messages.Notice("الترابيزة " + status.Table.Name + " مشغولة. النقل بيحتاج ترابيزة فاضية، وللضم استخدم «دمج».");
                return;
            }

            var merge = _mode == "merge";
            var question = merge
                ? "هيتم ضم أصناف «" + source.Table.Name + "» على «" + status.Table.Name + "» وتبقى الترابيزة " + source.Table.Name + " فاضية. تمام؟"
                : "هيتم نقل كل أصناف «" + source.Table.Name + "» والعميل إلى «" + status.Table.Name + "» وتبقى الترابيزة " + source.Table.Name + " فاضية. تمام؟";
            if (!Messages.Confirm(merge ? "تأكيد الدمج" : "تأكيد النقل", question)) return;

            try
            {
                if (merge) TableRepo.MergeSession(_sourceId, tableId);
                else TableRepo.MoveSession(_sourceId, tableId);
                _mode = null;
                _sourceId = null;
                Build();
                Messages.Notice(merge ? "تم الدمج." : "تم النقل.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر تنفيذ العملية", ex.Message);
            }
        }

        private void EnterMode(string mode)
        {
            if (_mode == mode)
            {
                _mode = null;
                _sourceId = null;
            }
            else
            {
                _mode = mode;
                _sourceId = null;
            }
            Build();
        }

        private void Move_Click(object sender, RoutedEventArgs e) { EnterMode("move"); }
        private void Merge_Click(object sender, RoutedEventArgs e) { EnterMode("merge"); }
        private void Close_Click(object sender, RoutedEventArgs e) { EnterMode("close"); }

        private void CancelMode_Click(object sender, RoutedEventArgs e)
        {
            _mode = null;
            _sourceId = null;
            Build();
        }

        private void NewTable_Click(object sender, RoutedEventArgs e)
        {
            var name = PromptWindow.Ask(Window.GetWindow(this), "اسم الترابيزة الجديدة", "");
            if (name == null) return;
            name = name.Trim();
            if (name.Length == 0) return;

            var section = _group != null && _group.StartsWith("s:") ? _group.Substring(2) : null;
            if (string.IsNullOrEmpty(section) || section == "بدون قسم")
            {
                var sections = TableRepo.Sections();
                section = sections.Count > 0 ? sections[0] : "الصالة";
            }
            try
            {
                TableRepo.AddTable(name, section, 4, "regular");
                _group = "s:" + section;
                _mode = null;
                _sourceId = null;
                Build();
                Messages.Notice("تمت إضافة " + name + " في «" + section + "». الكراسي والنوع بيتعدلوا من صفحة الأقسام.");
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر إضافة الترابيزة", ex.Message);
            }
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Build();
        }

        // ---------------- clock ----------------

        private void UpdateTimers()
        {
            if (_timeTexts.Count == 0) return;
            var now = DateTime.Now;
            var rebuild = false;

            foreach (var pair in _timeTexts)
            {
                var text = pair.Value;
                Rental rental;
                if (_rentals.TryGetValue(pair.Key, out rental))
                {
                    var quote = RentalMath.Quote(rental, now);
                    if (quote.CountUp)
                    {
                        text.Text = Money.Time(quote.Display);
                        continue;
                    }
                    if (quote.Expired)
                    {
                        var late = (int)Math.Floor(RentalMath.Overtime(rental, now).TotalMinutes);
                        text.Text = late <= 0 ? "انتهى الوقت" : "متأخر " + RentalMath.MinutesWord(late);
                        text.Foreground = (Brush)FindResource("DangerBrush");
                        if (late > 0) Announce(pair.Key, rental);
                        if (!WarnedAt(pair.Key))
                        {
                            _rentalWarned[pair.Key] = true;
                            rebuild = true;
                        }
                        continue;
                    }
                    text.Text = Money.Time(quote.Display);
                    if (quote.Display.TotalSeconds <= WarnMinutes * 60)
                    {
                        text.Foreground = (Brush)FindResource("DangerBrush");
                        if (!WarnedAt(pair.Key))
                        {
                            _rentalWarned[pair.Key] = true;
                            rebuild = true;
                        }
                    }
                    continue;
                }

                DateTime started;
                if (_sessions.TryGetValue(pair.Key, out started))
                    text.Text = "الجلسة " + Money.Time(now - started);
            }

            foreach (var pair in _amountTexts)
            {
                decimal orders;
                if (!_rentalOrderTotals.TryGetValue(pair.Key, out orders)) continue;
                Rental rental;
                if (!_rentals.TryGetValue(pair.Key, out rental)) continue;
                var quote = RentalMath.Quote(rental, now);
                if (quote.CountUp) pair.Value.Text = Money.FormatWithCurrency(quote.Amount + orders);
            }

            // A rental that has just crossed its warning line changes its badge and its edge, and
            // that is a redraw, not a new word. It happens once per rental.
            if (rebuild) Build();
        }

        private bool WarnedAt(string tableId)
        {
            bool warned;
            return _rentalWarned.TryGetValue(tableId, out warned) && warned;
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
    }
}
