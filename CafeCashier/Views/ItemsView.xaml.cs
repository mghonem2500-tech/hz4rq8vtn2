using MenuItem = CafeCashier.Data.MenuItem;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// المنتجات: the food and drink list the point of sale shows, in his words - name, price, category,
    /// cost, availability and whether the item is tied to stock - with the products log beside it.
    /// A product is deactivated rather than deleted, so a sold item keeps its history.
    /// </summary>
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
            var search = (SearchBox.Text ?? "").Trim();

            ItemsPanel.Children.Clear();
            var shown = 0;
            foreach (var group in items.GroupBy(i => string.IsNullOrWhiteSpace(i.Category) ? "بدون قسم" : i.Category))
            {
                var rows = group.Where(i => Matches(i, search)).ToList();
                if (rows.Count == 0) continue;

                var header = new TextBlock
                {
                    Text = group.Key,
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("BrassBrush"),
                    Margin = new Thickness(4, 12, 0, 6)
                };
                ItemsPanel.Children.Add(header);

                foreach (var item in rows)
                {
                    ItemsPanel.Children.Add(BuildRow(item));
                    shown++;
                }
            }

            if (shown == 0)
            {
                ItemsPanel.Children.Add(new TextBlock
                {
                    Text = items.Count == 0
                        ? "لا توجد أصناف بعد. أضف أول صنف من النموذج."
                        : "لا يوجد صنف بهذا البحث.",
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

            RefreshLog();
        }

        private static bool Matches(MenuItem item, string search)
        {
            if (search.Length == 0) return true;
            return (item.Name ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                || (item.Category ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;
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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });

            var name = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 14,
                Foreground = (Brush)FindResource("TextBrush")
            });
            name.Children.Add(new TextBlock
            {
                Text = item.IsActive ? "متاح للبيع" : "غير متاح",
                FontSize = 10,
                Foreground = (Brush)FindResource(item.IsActive ? "SuccessBrush" : "MutedBrush")
            });
            grid.Children.Add(name);

            var category = new TextBlock
            {
                Text = item.Category ?? "",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(category, 1);
            grid.Children.Add(category);

            var cost = new TextBlock
            {
                Text = Money.Format(item.Cost),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush")
            };
            Grid.SetColumn(cost, 2);
            grid.Children.Add(cost);

            var price = new TextBlock
            {
                Text = Money.Format(item.Price),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("BrassBrush")
            };
            Grid.SetColumn(price, 3);
            grid.Children.Add(price);

            var badges = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
            var linked = RecipeRepo.ForItem(item.Id).Count > 0;
            badges.Children.Add(Badge(linked ? "مرتبط بالمخزون" : "غير مرتبط", linked ? "BrassBrush" : "MutedBrush"));
            if (item.Quick) badges.Children.Add(Badge("سريع", "InfoBrush"));
            Grid.SetColumn(badges, 4);
            grid.Children.Add(badges);

            row.Child = grid;
            row.MouseLeftButtonUp += (s, e) => Edit(item);
            return row;
        }

        private Border Badge(string text, string brushKey)
        {
            return new Border
            {
                Style = (Style)FindResource("Chip"),
                Margin = new Thickness(4, 0, 0, 0),
                Padding = new Thickness(8, 2, 8, 2),
                Child = new TextBlock
                {
                    Text = text,
                    FontSize = 10,
                    Foreground = (Brush)FindResource(brushKey)
                }
            };
        }

        private void RefreshLog()
        {
            if (LogPanel == null) return;
            LogPanel.Children.Clear();
            var search = (LogSearchBox.Text ?? "").Trim();
            var rows = AuditRepo.Recent("items", 300)
                .Where(r => search.Length == 0
                    || (r.Details ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (r.UserName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();

            if (rows.Count == 0)
            {
                LogPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد عمليات مسجَّلة على الأصناف بعد.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush"),
                    Margin = new Thickness(4, 6, 0, 0)
                });
                return;
            }

            LogPanel.Children.Add(LogRow(new[] { "التاريخ", "المستخدم", "الحركة", "التفاصيل" }, true));
            foreach (var row in rows)
                LogPanel.Children.Add(LogRow(new[]
                {
                    row.At.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                    row.UserName ?? "",
                    row.Action == "deactivate" ? "تعطيل" : "حفظ",
                    row.Details ?? ""
                }, false));
            ListRows.Shade(LogPanel);
        }

        private Grid LogRow(string[] cells, bool header)
        {
            var widths = new[] { 130, 110, 70 };
            var grid = new Grid { Margin = new Thickness(0, header ? 0 : 2, 0, header ? 6 : 2) };
            for (var i = 0; i < cells.Length; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = i == cells.Length - 1
                        ? new GridLength(1, GridUnitType.Star)
                        : new GridLength(widths[i])
                });

            for (var i = 0; i < cells.Length; i++)
            {
                var text = new TextBlock
                {
                    Text = cells[i],
                    FontSize = header ? 11 : 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    TextAlignment = i == 0 || i == cells.Length - 1 ? TextAlignment.Right : TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(header ? "MutedBrush" : "TextBrush")
                };
                Grid.SetColumn(text, i);
                grid.Children.Add(text);
            }
            return grid;
        }

        private void Edit(MenuItem item)
        {
            _editingId = item.Id;
            FormTitle.Text = "تعديل صنف";
            NameBox.Text = item.Name;
            CategoryBox.Text = item.Category;
            PriceBox.Text = Money.Format(item.Price);
            CostBox.Text = Money.Format(item.Cost);
            ActiveCheck.IsChecked = item.IsActive;
            QuickCheck.IsChecked = item.Quick;
            ItemsTabs.SelectedIndex = 0;
        }

        private void New_Click(object sender, RoutedEventArgs e)
        {
            _editingId = null;
            FormTitle.Text = "صنف جديد";
            NameBox.Text = "";
            CategoryBox.Text = "";
            PriceBox.Text = "0";
            CostBox.Text = "0";
            ActiveCheck.IsChecked = true;
            QuickCheck.IsChecked = false;
            NameBox.Focus();
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NameBox.Text))
            {
                Messages.Warn("بيانات ناقصة", "اكتب اسم الصنف.");
                return;
            }

            var price = Money.Parse(PriceBox.Text);
            var cost = Money.Parse(CostBox.Text);
            if (cost > price && price > 0m)
            {
                Messages.Warn("تكلفة أعلى من السعر", "التكلفة " + Money.Format(cost) + " أعلى من سعر البيع " + Money.Format(price) + ". راجع الرقمين قبل الحفظ.");
                return;
            }

            var item = new MenuItem
            {
                Id = _editingId,
                Name = NameBox.Text.Trim(),
                Category = CategoryBox.Text.Trim(),
                Price = price,
                Cost = cost,
                Quick = QuickCheck.IsChecked == true,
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

        private void Search_Changed(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            Refresh();
        }

        private void LogSearch_Changed(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            RefreshLog();
        }
    }
}
