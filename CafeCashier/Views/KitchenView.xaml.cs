using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// The kitchen board. One card per ticket (a table's order), newest first, refreshed on its own
    /// every few seconds, with a chime the first time a line appears so a cook across the room hears
    /// a new order land without watching the screen.
    /// </summary>
    public partial class KitchenView : UserControl
    {
        private string _filter = "all";
        private readonly DispatcherTimer _poll;
        private readonly HashSet<string> _seen = new HashSet<string>();
        private bool _loadedOnce;

        public KitchenView()
        {
            InitializeComponent();
            Loaded += (s, e) => StartPoll();
            Unloaded += (s, e) => { if (_poll != null) _poll.Stop(); };
            _poll = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            _poll.Tick += (s, e) => Build(true);
        }

        public void Load()
        {
            Build(false);
            StartPoll();
        }

        private void StartPoll()
        {
            if (_poll != null && !_poll.IsEnabled) _poll.Start();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null && button.Tag is string) _filter = (string)button.Tag;
            Build(false);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Build(false);
        }

        /// <summary>
        /// Rebuilds the board. A polled rebuild chimes once when a line it has never shown appears,
        /// so the sound marks a new order rather than every refresh.
        /// </summary>
        private void Build(bool polled)
        {
            FilterAll.Style = (Style)Application.Current.TryFindResource(_filter == "all" ? "PrimaryButton" : "GhostButton");
            FilterNew.Style = (Style)Application.Current.TryFindResource(_filter == "new" ? "PrimaryButton" : "GhostButton");
            FilterPreparing.Style = (Style)Application.Current.TryFindResource(_filter == "preparing" ? "PrimaryButton" : "GhostButton");
            FilterReady.Style = (Style)Application.Current.TryFindResource(_filter == "ready" ? "PrimaryButton" : "GhostButton");

            LinePanel.Children.Clear();
            var tickets = KitchenRepo.Tickets();
            var lines = KitchenRepo.Open();

            var arrived = 0;
            foreach (var line in lines)
            {
                if (_seen.Add(line.Id)) arrived++;
            }
            if (polled && _loadedOnce && arrived > 0)
            {
                Chime();
                PulseCount(arrived);
            }
            _loadedOnce = true;

            var shown = new List<KitchenTicket>();
            foreach (var ticket in tickets)
            {
                if (_filter != "all" && ticket.State != _filter) continue;
                shown.Add(ticket);
            }

            Hint.Text = tickets.Count == 0
                ? "لا يوجد شيء في المطبخ الآن"
                : tickets.Count + " طلب مفتوح · " + KitchenRepo.NewCount() + " سطر جديد";

            if (shown.Count == 0)
            {
                LinePanel.Children.Add(new TextBlock
                {
                    Text = tickets.Count == 0 ? "أي طلب جديد يظهر هنا لحظة تسجيله." : "لا يوجد طلب بهذه الحالة.",
                    FontSize = 13,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var ticket in shown) LinePanel.Children.Add(TicketCard(ticket));
        }

        private FrameworkElement TicketCard(KitchenTicket ticket)
        {
            var card = new Border
            {
                Background = Brush("SurfaceAltBrush"),
                BorderBrush = Brush(ticket.AgeMinutes >= 15 ? "DangerBrush" : "BorderBrush2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 10)
            };

            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var body = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock
            {
                Text = ticket.TableName,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = Brush("TextBrush")
            });
            head.Children.Add(new TextBlock
            {
                Text = " · " + ticket.Lines.Count + " " + ItemsWord(ticket.Lines.Count) + " · " + ticket.AgeMinutes + " دقيقة",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush(ticket.AgeMinutes >= 15 ? "DangerBrush" : "MutedBrush")
            });
            body.Children.Add(head);

            foreach (var line in ticket.Lines)
            {
                var text = "• " + Money.Qty(line.Quantity) + " × " + line.ItemName;
                if (!string.IsNullOrWhiteSpace(line.Notes)) text += " (" + line.Notes + ")";
                body.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = 14,
                    Margin = new Thickness(0, 4, 0, 0),
                    Foreground = Brush("TextBrush"),
                    TextWrapping = TextWrapping.Wrap
                });
            }

            var actions = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var stateChip = new Border
            {
                Background = Brush(ticket.State == "preparing" ? "OccupiedBgBrush" : "SurfaceBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 4, 10, 4),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            stateChip.Child = new TextBlock
            {
                Text = ticket.StateLabel,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brush("TextBrush")
            };
            actions.Children.Add(stateChip);

            var advance = new Button
            {
                Content = NextLabel(ticket.State),
                Style = Application.Current.TryFindResource("PrimaryButton") as Style,
                Padding = new Thickness(18, 9, 18, 9),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var target = ticket;
            advance.Click += delegate { Advance(target); };
            actions.Children.Add(advance);

            Grid.SetColumn(actions, 1);
            root.Children.Add(body);
            root.Children.Add(actions);
            card.Child = root;
            return card;
        }

        /// <summary>Arabic counts: one صنف, two صنفان, three to ten أصناف, and صنف again from eleven.</summary>
        private static string ItemsWord(int count)
        {
            if (count == 1) return "صنف";
            if (count == 2) return "صنفان";
            if (count >= 3 && count <= 10) return "أصناف";
            return "صنف";
        }

        private static string NextLabel(string state)
        {
            if (state == "new") return "ابدأ التحضير";
            if (state == "preparing") return "جاهز";
            if (state == "ready") return "تم التسليم";
            return "تم";
        }

        private void Advance(KitchenTicket ticket)
        {
            try
            {
                KitchenRepo.AdvanceTicket(ticket.TableId, KitchenRepo.Next(ticket.State));
                Build(false);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التحديث", ex.Message);
            }
        }

        private void Chime()
        {
            try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }

        private void PulseCount(int arrived)
        {
            try
            {
                var accent = (SolidColorBrush)FindResource("BrassBrush");
                var flash = new SolidColorBrush(Color.FromArgb(90, accent.Color.R, accent.Color.G, accent.Color.B));
                Hint.Background = flash;
                var fade = new System.Windows.Media.Animation.DoubleAnimation(1.0, 0.0, TimeSpan.FromSeconds(1.4));
                fade.Completed += delegate { Hint.Background = Brushes.Transparent; };
                flash.BeginAnimation(SolidColorBrush.OpacityProperty, fade);
            }
            catch { }
        }

        internal void SetFilterForRender(string filter)
        {
            _filter = filter;
            Build(false);
        }
    }
}
