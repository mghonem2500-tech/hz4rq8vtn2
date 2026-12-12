using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// What the kitchen sees: every line that has not been carried out yet, with how long it has
    /// been waiting. Tapping a line moves it along; nothing here touches money or stock.
    /// </summary>
    public partial class KitchenView : UserControl
    {
        private string _filter = "all";

        public KitchenView()
        {
            InitializeComponent();
        }

        public void Load()
        {
            Build();
        }

        private Brush Brush(string key)
        {
            return (Brush)Application.Current.TryFindResource(key);
        }

        private void Filter_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            if (button != null && button.Tag is string) _filter = (string)button.Tag;
            Build();
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            Build();
        }

        private void Build()
        {
            FilterAll.Style = (Style)Application.Current.TryFindResource(_filter == "all" ? "PrimaryButton" : "GhostButton");
            FilterNew.Style = (Style)Application.Current.TryFindResource(_filter == "new" ? "PrimaryButton" : "GhostButton");
            FilterPreparing.Style = (Style)Application.Current.TryFindResource(_filter == "preparing" ? "PrimaryButton" : "GhostButton");
            FilterReady.Style = (Style)Application.Current.TryFindResource(_filter == "ready" ? "PrimaryButton" : "GhostButton");

            LinePanel.Children.Clear();
            var lines = KitchenRepo.Open();
            var shown = new List<KitchenLine>();
            foreach (var line in lines)
            {
                var state = string.IsNullOrEmpty(line.State) ? "new" : line.State;
                if (_filter != "all" && state != _filter) continue;
                shown.Add(line);
            }

            Hint.Text = lines.Count == 0
                ? "لا يوجد شيء في المطبخ الآن"
                : lines.Count + " سطر مفتوح · " + KitchenRepo.NewCount() + " جديد";

            if (shown.Count == 0)
            {
                LinePanel.Children.Add(new TextBlock
                {
                    Text = lines.Count == 0 ? "أي طلب جديد يظهر هنا لحظة تسجيله." : "لا يوجد سطر بهذه الحالة.",
                    FontSize = 13,
                    Foreground = Brush("MutedBrush")
                });
                return;
            }

            foreach (var line in shown)
            {
                var card = new Border
                {
                    Background = Brush("SurfaceAltBrush"),
                    BorderBrush = Brush("BorderBrush2"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 10, 14, 10),
                    Margin = new Thickness(0, 0, 0, 8)
                };

                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock
                {
                    Text = Money.Qty(line.Quantity) + " × " + line.ItemName,
                    FontSize = 15,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush("TextBrush")
                });
                var sub = line.TableName + " · " + line.AgeMinutes + " دقيقة";
                if (!string.IsNullOrWhiteSpace(line.Notes)) sub += " · " + line.Notes;
                text.Children.Add(new TextBlock
                {
                    Text = sub,
                    FontSize = 12,
                    Foreground = Brush(line.AgeMinutes >= 15 ? "DangerBrush" : "MutedBrush")
                });

                var stateChip = new Border
                {
                    Background = Brush(StateBackground(line.State)),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0)
                };
                stateChip.Child = new TextBlock
                {
                    Text = line.StateLabel,
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brush("TextBrush")
                };

                var advance = new Button
                {
                    Content = NextLabel(line.State),
                    Style = Application.Current.TryFindResource("PrimaryButton") as Style,
                    Padding = new Thickness(16, 8, 16, 8),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                var target = line;
                advance.Click += delegate { Advance(target); };

                Grid.SetColumn(stateChip, 1);
                Grid.SetColumn(advance, 2);
                row.Children.Add(text);
                row.Children.Add(stateChip);
                row.Children.Add(advance);
                card.Child = row;
                LinePanel.Children.Add(card);
            }
        }

        private static string StateBackground(string state)
        {
            if (state == "preparing") return "OccupiedBgBrush";
            if (state == "ready") return "SurfaceAltBrush";
            return "SurfaceBrush";
        }

        private static string NextLabel(string state)
        {
            if (state == "new") return "ابدأ التحضير";
            if (state == "preparing") return "جاهز";
            if (state == "ready") return "تم التسليم";
            return "تم";
        }

        private void Advance(KitchenLine line)
        {
            try
            {
                KitchenRepo.SetState(line.Id, KitchenRepo.Next(line.State));
                Build();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التحديث", ex.Message);
            }
        }

        internal void SetFilterForRender(string filter)
        {
            _filter = filter;
            Build();
        }
    }
}
