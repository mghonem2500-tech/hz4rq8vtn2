using MenuItem = CafeCashier.Data.MenuItem;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    public partial class ItemsView : UserControl
    {
        private string _editingId;

        public ItemsView()
        {
            InitializeComponent();
            Loaded += (s, e) => { Refresh(); };
        }

        public void Refresh()
        {
            var items = ItemRepo.All(false);
            CountText.Text = ArabicWords.Items(items.Count(i => i.IsActive)) + " متاح من " + items.Count;
            ItemsPanel.Children.Clear();

            foreach (var group in items.GroupBy(i => string.IsNullOrWhiteSpace(i.Category) ? "بدون قسم" : i.Category))
            {
                var header = new TextBlock
                {
                    Text = group.Key,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("BrassBrush"),
                    Margin = new Thickness(4, 12, 0, 6)
                };
                ItemsPanel.Children.Add(header);

                foreach (var item in group)
                    ItemsPanel.Children.Add(BuildRow(item));
            }

            if (items.Count == 0)
            {
                ItemsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد أصناف بعد. أضف أول صنف من النموذج.",
                    FontSize = 13,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(4, 8, 0, 0)
                });
            }

            var categories = ItemRepo.Categories();
            CategoryChips.Children.Clear();
            foreach (var category in categories)
            {
                var chip = new Button
                {
                    Content = category,
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(10, 4, 10, 4),
                    FontSize = 11,
                    Margin = new Thickness(0, 0, 6, 6),
                    Tag = category
                };
                chip.Click += (s, e) => { CategoryBox.Text = (string)((Button)s).Tag; };
                CategoryChips.Children.Add(chip);
            }
        }

        private Border BuildRow(MenuItem item)
        {
            var row = new Border
            {
                Background = (Brush)FindResource("SurfaceAltBrush"),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 0, 5),
                Cursor = System.Windows.Input.Cursors.Hand,
                Opacity = item.IsActive ? 1.0 : 0.5
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

            grid.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("TextBrush")
            });

            var category = new TextBlock
            {
                Text = item.Category ?? "",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush")
            };
            Grid.SetColumn(category, 1);
            grid.Children.Add(category);

            var price = new TextBlock
            {
                Text = Money.Format(item.Price),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("BrassBrush")
            };
            Grid.SetColumn(price, 2);
            grid.Children.Add(price);

            row.Child = grid;
            row.MouseLeftButtonUp += (s, e) => Edit(item);
            return row;
        }

        private void Edit(MenuItem item)
        {
            _editingId = item.Id;
            FormTitle.Text = "تعديل صنف";
            NameBox.Text = item.Name;
            CategoryBox.Text = item.Category;
            PriceBox.Text = Money.Format(item.Price);
            ActiveCheck.IsChecked = item.IsActive;
            DeleteButton.Visibility = Visibility.Visible;
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            _editingId = null;
            FormTitle.Text = "صنف جديد";
            NameBox.Text = "";
            CategoryBox.Text = "";
            PriceBox.Text = "0";
            ActiveCheck.IsChecked = true;
            DeleteButton.Visibility = Visibility.Collapsed;
            NameBox.Focus();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                Messages.Warn("بيانات ناقصة", "اكتب اسم الصنف.");
                return;
            }

            var item = new MenuItem
            {
                Id = _editingId,
                Name = NameBox.Text.Trim(),
                Category = CategoryBox.Text.Trim(),
                Price = Money.Parse(PriceBox.Text),
                IsActive = ActiveCheck.IsChecked == true,
                SortOrder = 100
            };

            if (_editingId == null)
            {
                var count = ItemRepo.All(false).Count;
                item.SortOrder = count + 1;
            }

            ItemRepo.Save(item);
            Refresh();
            New_Click(sender, e);
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId == null) return;
            if (!Messages.Confirm("تأكيد الحذف", "حذف الصنف نهائياً؟"))
                return;
            ItemRepo.Delete(_editingId);
            Refresh();
            New_Click(sender, e);
        }
    }
}
