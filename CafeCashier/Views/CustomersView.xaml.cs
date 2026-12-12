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
    /// The customers he keeps for points: who they are, what they hold, and every point that moved.
    /// No credit and no discounts live here.
    /// </summary>
    public partial class CustomersView : UserControl
    {
        private string _selectedId;

        public CustomersView()
        {
            InitializeComponent();
            Loaded += (s, e) => Load();
        }

        public void Load()
        {
            var all = CustomerRepo.All();
            var filter = (SearchBox.Text ?? "").Trim();
            var shown = new List<Customer>();
            foreach (var customer in all)
            {
                if (filter.Length == 0
                    || (customer.Name ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0
                    || (customer.Phone ?? "").IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    shown.Add(customer);
            }

            CountText.Text = all.Count == 0 ? "لا يوجد عملاء بعد" : CustomerRepo.CustomersWord(all.Count);
            ListPanel.Children.Clear();
            if (shown.Count == 0)
            {
                ListPanel.Children.Add(new TextBlock
                {
                    Text = all.Count == 0 ? "أضف أول عميل من اليمين." : "لا يوجد عميل بهذا البحث.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
            }

            foreach (var customer in shown)
            {
                var row = new Button
                {
                    Style = (Style)FindResource(customer.Id == _selectedId ? "PrimaryButton" : "GhostButton"),
                    Margin = new Thickness(0, 0, 0, 6),
                    Padding = new Thickness(12, 8, 12, 8),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Tag = customer.Id
                };

                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var left = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
                left.Children.Add(new TextBlock
                {
                    Text = customer.Name,
                    FontSize = 13,
                    TextAlignment = TextAlignment.Right,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource(customer.Id == _selectedId ? "InkBrush" : "TextBrush")
                });
                left.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrWhiteSpace(customer.Phone) ? "بدون رقم" : customer.Phone,
                    FontSize = 11,
                    TextAlignment = TextAlignment.Right,
                    Foreground = (Brush)FindResource(customer.Id == _selectedId ? "InkBrush" : "MutedBrush")
                });

                var points = new TextBlock
                {
                    Text = CustomerRepo.PointsWord(customer.Points),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource(customer.Id == _selectedId ? "InkBrush" : "TextBrush")
                };
                Grid.SetColumn(points, 1);

                line.Children.Add(left);
                line.Children.Add(points);
                row.Content = line;
                row.Click += Customer_Click;
                ListPanel.Children.Add(row);
            }

            BuildEditor();
        }

        private void BuildEditor()
        {
            var customer = string.IsNullOrEmpty(_selectedId) ? null : CustomerRepo.Get(_selectedId);
            FormTitle.Text = customer == null ? "عميل جديد" : "تعديل " + customer.Name;
            NameBox.Text = customer == null ? "" : customer.Name;
            PhoneBox.Text = customer == null ? "" : customer.Phone;
            NotesBox.Text = customer == null ? "" : customer.Notes;
            DeleteButton.IsEnabled = customer != null;
            SaveButton.IsEnabled = true;

            HistoryPanel.Children.Clear();
            if (customer == null)
            {
                PointsText.Text = "اختار عميل تشوف نقاطه وحركتها.";
                return;
            }

            PointsText.Text = "رصيده " + CustomerRepo.PointsWord(customer.Points);
            var moves = CustomerRepo.History(customer.Id, 40);
            if (moves.Count == 0)
            {
                HistoryPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد نقاط تحركت بعد.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            foreach (var move in moves)
            {
                var line = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var what = new TextBlock
                {
                    Text = move.At.ToString("MM/dd HH:mm") + " · " + move.Reason,
                    FontSize = 11,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                var delta = new TextBlock
                {
                    Text = (move.Delta > 0m ? "+" : "") + Money.Qty(move.Delta) + " · الرصيد " + Money.Qty(move.Balance),
                    FontSize = 11,
                    MinWidth = 130,
                    TextAlignment = TextAlignment.Left,
                    Foreground = (Brush)FindResource(move.Delta > 0m ? "SuccessBrush" : "MutedBrush")
                };
                Grid.SetColumn(delta, 1);
                line.Children.Add(what);
                line.Children.Add(delta);
                HistoryPanel.Children.Add(line);
            }
        }

        private void Customer_Click(object sender, RoutedEventArgs e)
        {
            _selectedId = (sender as Button).Tag as string;
            Load();
        }

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (IsLoaded) Load();
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            _selectedId = null;
            Load();
            NameBox.Focus();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_selectedId))
                {
                    _selectedId = CustomerRepo.Add(NameBox.Text, PhoneBox.Text, NotesBox.Text);
                }
                else
                {
                    CustomerRepo.Update(_selectedId, NameBox.Text, PhoneBox.Text, NotesBox.Text);
                }
                Load();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر الحفظ", ex.Message);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(_selectedId)) return;
            var customer = CustomerRepo.Get(_selectedId);
            if (customer == null) return;

            if (!Messages.Ask("مسح العميل",
                    "هيمسح " + customer.Name + " و" + CustomerRepo.PointsWord(customer.Points) + " اللي في حسابه، وكل حركة نقاطه. مش هينفع ترجع.",
                    "امسح العميل", "رجوع")) return;
            try
            {
                CustomerRepo.Delete(_selectedId);
                _selectedId = null;
                Load();
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر المسح", ex.Message);
            }
        }

        /// <summary>Selects a customer with points so a screenshot shows a real history.</summary>
        internal void SelectFirstWithPointsForRender()
        {
            Load();
            foreach (var customer in CustomerRepo.All())
            {
                if (customer.Points > 0m) { _selectedId = customer.Id; break; }
            }
            if (string.IsNullOrEmpty(_selectedId))
            {
                var all = CustomerRepo.All();
                if (all.Count > 0) _selectedId = all[0].Id;
            }
            Load();
        }
    }
}
