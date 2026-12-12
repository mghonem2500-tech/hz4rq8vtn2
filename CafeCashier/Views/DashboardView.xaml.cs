using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// The home screen: today's real figures grouped into calm cards, with short lines that
    /// explain what the numbers mean. Every line is generated from the data and disappears
    /// when there is nothing true to say.
    /// </summary>
    public partial class DashboardView : UserControl
    {
        private DashboardRepo.Snapshot _data;

        public DashboardView()
        {
            InitializeComponent();
            Loaded += (s, e) => Load();
        }

        public void Load()
        {
            try
            {
                _data = DashboardRepo.Build();
            }
            catch (Exception ex)
            {
                InsightsPanel.Children.Clear();
                InsightsPanel.Children.Add(Line("تعذر قراءة الأرقام: " + ex.Message, true));
                return;
            }
            Render(_data);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Load();
        }

        private void Render(DashboardRepo.Snapshot s)
        {
            CurrencyText.Text = SettingsRepo.Get("currency", "ج.م");
            DateText.Text = s.BusinessDate;
            SalesText.Text = Money.Format(s.Sales);
            OrdersText.Text = s.Orders.ToString(CultureInfo.InvariantCulture);
            AverageText.Text = Money.Format(s.AverageBill);
            CashText.Text = Money.Format(s.Cash);
            TransferText.Text = Money.Format(s.Transfer);
            NetText.Text = Money.Format(s.Net);
            NetText.Foreground = s.Net < 0m
                ? (Brush)Application.Current.TryFindResource("DangerBrush")
                : (Brush)Application.Current.TryFindResource("TextBrush");
            DiscountsText.Text = Money.Format(s.Discounts);
            ExpensesText.Text = Money.Format(s.Expenses);
            TrailingText.Text = Money.Format(s.TrailingAverage);

            ShiftChipText.Text = s.ShiftOpen
                ? "وردية " + (s.ShiftCashier ?? "") + " · بداية " + Money.Format(s.ShiftFloat) + " · إجمالي " + Money.Format(s.ShiftTotal)
                : "لا توجد وردية مفتوحة";

            if (s.SameDayLastWeek > 0m)
            {
                var diff = s.Sales - s.SameDayLastWeek;
                var percent = Math.Round(Math.Abs(diff) / s.SameDayLastWeek * 100m, 0);
                CompareText.Text = diff >= 0m
                    ? "أعلى من نفس اليوم الأسبوع الماضي بـ " + Money.Format(Math.Abs(diff)) + " (" + percent + "٪)"
                    : "أقل من نفس اليوم الأسبوع الماضي بـ " + Money.Format(Math.Abs(diff)) + " (" + percent + "٪)";
            }
            else
            {
                CompareText.Text = s.Sales > 0m ? "أول يوم بمبيعات مسجّلة لهذا الأسبوع." : "لسه مفيش مبيعات النهاردة.";
            }

            InsightsPanel.Children.Clear();
            if (s.Insights.Count == 0)
            {
                InsightsPanel.Children.Add(Line("مفيش ملاحظات على أرقام النهاردة لحد الآن.", false));
            }
            else
            {
                foreach (var insight in s.Insights) InsightsPanel.Children.Add(Line(insight, false));
            }

            DrawHourly(s.Hourly);

            CardsPanel.Children.Clear();
            CardsPanel.Children.Add(Card("الترابيزات", new[]
            {
                Pair("مشغولة الآن", s.TablesOpen.ToString(CultureInfo.InvariantCulture) + " من " + s.TablesTotal.ToString(CultureInfo.InvariantCulture)),
                Pair("نسبة الإشغال", s.TablesTotal > 0 ? (s.TablesOpen * 100 / s.TablesTotal).ToString(CultureInfo.InvariantCulture) + "٪" : "—"),
                Pair("أطول ترابيزة", string.IsNullOrEmpty(s.LongestTableName)
                    ? "—"
                    : s.LongestTableName + " · " + (s.LongestTableMinutes / 60) + ":" + (s.LongestTableMinutes % 60).ToString("00", CultureInfo.InvariantCulture))
            }));

            CardsPanel.Children.Add(Card("البلايستيشن والبلياردو", new[]
            {
                Pair("إيجارات شغالة", s.RentalsRunning.ToString(CultureInfo.InvariantCulture)),
                Pair("أقدم إيجار شغال", s.RentalsRunning > 0
                    ? Math.Max(1, s.OldestRentalMinutes).ToString(CultureInfo.InvariantCulture) + " دقيقة"
                    : "—")
            }));

            var items = new List<KeyValuePair<string, string>>();
            foreach (var top in s.TopByQuantity)
                items.Add(Pair(top.Name, ((int)top.Value).ToString(CultureInfo.InvariantCulture) + " ×"));
            if (items.Count == 0) items.Add(Pair("لا مبيعات بعد", "—"));
            if (s.BestHours.Count > 0)
            {
                int bestHour;
                if (int.TryParse(s.BestHours[0].Name, out bestHour)) items.Add(Pair("أقوى ساعة", DashboardRepo.HourLabel(bestHour)));
            }
            CardsPanel.Children.Add(Card("الأصناف", items));

            var stock = new List<KeyValuePair<string, string>>();
            stock.Add(Pair("خلص", s.OutOfStock.Count.ToString(CultureInfo.InvariantCulture)));
            stock.Add(Pair("قارب على الخلاص", s.LowStock.Count.ToString(CultureInfo.InvariantCulture)));
            if (s.OutOfStock.Count > 0) stock.Add(Pair(s.OutOfStock[0].Name, "مطلوب شراء"));
            else if (s.RunningOut.Count > 0) stock.Add(Pair(s.RunningOut[0], "هيكفي أيام قليلة"));
            CardsPanel.Children.Add(Card("المخزون", stock));

            var staff = new List<KeyValuePair<string, string>>();
            foreach (var person in s.StaffToday)
                staff.Add(Pair(person.Name, Money.Format(person.Value) + " · " + person.Count.ToString(CultureInfo.InvariantCulture) + " فاتورة"));
            if (staff.Count == 0) staff.Add(Pair("لا مبيعات مسجّلة", "—"));
            CardsPanel.Children.Add(Card("الموظفون", staff));
        }

        /// <summary>
        /// Today's sales hour by hour. The bars answer "when did we sell" at a glance, which is the
        /// question the strongest-hour line raises.
        /// </summary>
        private void DrawHourly(List<DashboardRepo.NameQty> hourly)
        {
            HourlyChart.Children.Clear();
            if (hourly == null || hourly.Count == 0) return;

            var byHour = new decimal[24];
            foreach (var row in hourly)
            {
                int hour;
                if (int.TryParse(row.Name, out hour) && hour >= 0 && hour < 24) byHour[hour] = row.Value;
            }

            var peak = 0m;
            foreach (var value in byHour) if (value > peak) peak = value;
            if (peak <= 0m) return;

            var brass = (Brush)Application.Current.TryFindResource("BrassBrush");
            var brassDeep = (Brush)Application.Current.TryFindResource("BrassDeepBrush");
            var quiet = (Brush)Application.Current.TryFindResource("SurfaceAltBrush");
            var line = (Brush)Application.Current.TryFindResource("BorderBrush2");
            var muted = (Brush)Application.Current.TryFindResource("MutedBrush");

            var strongest = 0;
            for (var hour = 0; hour < 24; hour++) if (byHour[hour] == peak) { strongest = hour; break; }

            // The chart runs along the business day, from its first hour to its last, in reading order.
            var startHour = BusinessDate.StartHour;
            var bars = new UniformGrid { Rows = 1, VerticalAlignment = VerticalAlignment.Bottom, Height = 58 };
            var labels = new UniformGrid { Rows = 1, Height = 16, Margin = new Thickness(0, 2, 0, 0) };

            for (var slot = 0; slot < 24; slot++)
            {
                var hour = (startHour + slot) % 24;
                var value = byHour[hour];
                var isStrongest = hour == strongest && value > 0m;
                var bar = new Border
                {
                    Margin = new Thickness(1, 0, 1, 0),
                    CornerRadius = new CornerRadius(3),
                    Background = isStrongest ? brassDeep : (value > 0m ? brass : quiet),
                    BorderBrush = isStrongest ? brassDeep : line,
                    BorderThickness = new Thickness(isStrongest ? 1 : 0),
                    Height = value > 0m ? Math.Max(3, 58 * (double)(value / peak)) : 2,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    ToolTip = DashboardRepo.HourLabel(hour) + " · " + Money.Format(value)
                };
                bars.Children.Add(bar);

                labels.Children.Add(new TextBlock
                {
                    Text = slot % 3 == 0 ? ShortHour(hour) : "",
                    FontSize = 9,
                    Foreground = muted,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Top
                });
            }

            HourlyChart.Children.Add(bars);
            HourlyChart.Children.Add(labels);
        }

        private static string ShortHour(int hour)
        {
            var suffix = hour < 12 ? "ص" : "م";
            var shown = hour % 12;
            if (shown == 0) shown = 12;
            return shown.ToString(CultureInfo.InvariantCulture) + suffix;
        }

        private static KeyValuePair<string, string> Pair(string name, string value)
        {
            return new KeyValuePair<string, string>(name, value);
        }

        private FrameworkElement Card(string title, IEnumerable<KeyValuePair<string, string>> rows)
        {
            var card = new Border
            {
                Style = Application.Current.TryFindResource("Card") as Style,
                Padding = new Thickness(18, 16, 18, 16),
                Margin = new Thickness(0, 0, 12, 12),
                Width = 300
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)Application.Current.TryFindResource("TextBrush"),
                Margin = new Thickness(0, 0, 0, 10)
            });

            foreach (var row in rows)
            {
                var line = new Grid { Margin = new Thickness(0, 0, 0, 7) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var label = new TextBlock
                {
                    Text = row.Key,
                    FontSize = 12,
                    Foreground = (Brush)Application.Current.TryFindResource("MutedBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                var value = new TextBlock
                {
                    Text = row.Value,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)Application.Current.TryFindResource("TextBrush"),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                Grid.SetColumn(value, 1);
                line.Children.Add(label);
                line.Children.Add(value);
                stack.Children.Add(line);
            }

            card.Child = stack;
            return card;
        }

        private FrameworkElement Line(string text, bool danger)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            row.Children.Add(new TextBlock
            {
                Text = "•",
                FontSize = 13,
                Margin = new Thickness(0, 0, 8, 0),
                Foreground = (Brush)Application.Current.TryFindResource(danger ? "DangerBrush" : "BrassBrush")
            });
            row.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = (Brush)Application.Current.TryFindResource("TextBrush"),
                MaxWidth = 900
            });
            return row;
        }
    }
}
