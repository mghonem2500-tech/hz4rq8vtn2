using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Data;
using CafeCashier.Services;
using MenuItem = CafeCashier.Data.MenuItem;

namespace CafeCashier.Views
{
    public partial class InventoryView : UserControl
    {
        private string _editingId;
        private bool _loadingRecipeItem;

        public InventoryView()
        {
            InitializeComponent();
            foreach (var unit in Units.All) UnitBox.Items.Add(unit);
            UnitBox.SelectedIndex = 0;
            Loaded += (s, e) => Refresh();
        }

        public void Refresh()
        {
            var materials = MaterialRepo.All(false);
            var low = MaterialRepo.Low();

            TotalText.Text = "قيمة المخزون " + Money.FormatWithCurrency(MaterialRepo.TotalValue());
            LowText.Text = low.Count == 0
                ? ArabicWords.Materials(materials.Count)
                : "تنبيه: " + ArabicWords.Materials(low.Count) + " تحت حد التنبيه";
            LowText.Foreground = (Brush)FindResource(low.Count == 0 ? "MutedBrush" : "DangerBrush");

            BuildMaterialRows(materials);
            BuildSelectors(materials);
            BuildRecipeRows();
            BuildMoves();
        }

        /// <summary>The last movements of every material, newest first, with the way out to Excel.</summary>
        private void BuildMoves()
        {
            MovesPanel.Children.Clear();
            var search = (MovesSearchBox.Text ?? "").Trim();
            var moves = StockMoveRepo.Recent(200);
            if (search.Length > 0)
                moves = moves.Where(m => (m.MaterialName ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (m.Reason ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
                    || (m.KindLabel ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            MovesHint.Text = moves.Count == 0 ? "لا توجد حركة بعد" : ArabicWords.Moves(moves.Count) + " أخيرة";
            if (moves.Count == 0)
            {
                MovesPanel.Children.Add(new TextBlock
                {
                    Text = "أي بيع أو توريد أو تعديل يسجل هنا.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            foreach (var move in moves)
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var when = new TextBlock
                {
                    Text = move.CreatedAt.ToString("HH:mm"),
                    FontSize = 11,
                    Width = 44,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("MutedBrush")
                };

                var what = new TextBlock
                {
                    Text = move.MaterialName + " · " + move.KindLabel + (string.IsNullOrWhiteSpace(move.Reason) ? "" : " · " + move.Reason),
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var amount = new TextBlock
                {
                    Text = (move.Delta > 0 ? "+" : "") + Money.Qty(move.Delta) + (string.IsNullOrWhiteSpace(move.Unit) ? "" : " " + move.Unit),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    MinWidth = 92,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource(move.Delta > 0 ? "SuccessBrush" : "DangerBrush")
                };

                var balance = new TextBlock
                {
                    Text = "الرصيد " + Money.Qty(move.Balance),
                    FontSize = 11,
                    MinWidth = 92,
                    TextAlignment = TextAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("MutedBrush")
                };

                Grid.SetColumn(what, 1);
                Grid.SetColumn(amount, 2);
                Grid.SetColumn(balance, 3);
                row.Children.Add(when);
                row.Children.Add(what);
                row.Children.Add(amount);
                row.Children.Add(balance);
                MovesPanel.Children.Add(row);
            }

            ListRows.Shade(MovesPanel);
        }

        private void MovesSearch_Changed(object sender, TextChangedEventArgs e)
        {
            if (!IsLoaded) return;
            BuildMoves();
        }

        private void ExportMoves_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var file = StockMoveRepo.Export(BusinessDate.Key());
                Messages.Info("تم التصدير", "تم حفظ حركة المخزون في:\n" + file);
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر التصدير", ex.Message);
            }
        }

        private void BuildMaterialRows(List<Material> materials)
        {
            MaterialPanel.Children.Clear();
            if (MaterialTitle != null)
                MaterialTitle.Text = materials.Count == 0 ? "المواد" : "المواد · " + materials.Count.ToString();

            if (materials.Count == 0)
            {
                MaterialPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد مواد بعد. أضف أول مادة من النموذج.",
                    Foreground = (Brush)FindResource("MutedBrush"),
                    FontSize = 12
                });
                return;
            }

            foreach (var material in materials)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(4, 7, 4, 7),
                    Margin = new Thickness(0, 0, 0, 5)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

                var name = new TextBlock
                {
                    Text = material.Name,
                    FontSize = 12,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = (Brush)FindResource(material.IsLow ? "DangerBrush" : "TextBrush")
                };
                grid.Children.Add(name);

                var unit = new TextBlock
                {
                    Text = material.Unit ?? "",
                    FontSize = 11,
                    TextAlignment = TextAlignment.Left,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("MutedBrush")
                };
                Grid.SetColumn(unit, 1);
                grid.Children.Add(unit);

                var stock = new TextBlock
                {
                    Text = Money.Format(material.Stock),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Left,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource(material.IsLow ? "DangerBrush" : "TextBrush")
                };
                Grid.SetColumn(stock, 2);
                grid.Children.Add(stock);

                var low = new TextBlock
                {
                    Text = material.LowStock > 0 ? Money.Format(material.LowStock) : "—",
                    FontSize = 11,
                    TextAlignment = TextAlignment.Left,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("MutedBrush")
                };
                Grid.SetColumn(low, 3);
                grid.Children.Add(low);

                var cost = new TextBlock
                {
                    Text = Money.FormatWithCurrency(material.Cost),
                    FontSize = 11,
                    TextAlignment = TextAlignment.Left,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("MutedBrush")
                };
                Grid.SetColumn(cost, 4);
                grid.Children.Add(cost);

                var value = new TextBlock
                {
                    Text = Money.FormatWithCurrency(material.Value),
                    FontSize = 12,
                    FontWeight = FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Left,
                    Margin = new Thickness(4, 0, 4, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("BrassDeepBrush")
                };
                Grid.SetColumn(value, 5);
                grid.Children.Add(value);

                var edit = new Button
                {
                    Content = "تعديل",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(12, 3, 12, 3),
                    FontSize = 11
                };
                var captured = material;
                edit.Click += (s, e) => LoadForEdit(captured);
                Grid.SetColumn(edit, 6);
                grid.Children.Add(edit);

                border.Child = grid;
                MaterialPanel.Children.Add(border);
            }

            ListRows.Shade(MaterialPanel);
        }

        private void BuildSelectors(List<Material> materials)
        {
            var selectedMaterial = RecipeMaterialBox.SelectedValue as string;
            RecipeMaterialBox.ItemsSource = null;
            RecipeMaterialBox.ItemsSource = materials;
            RecipeMaterialBox.SelectedValuePath = "Id";
            if (selectedMaterial != null) RecipeMaterialBox.SelectedValue = selectedMaterial;

            var selectedItem = RecipeItemBox.SelectedValue as string;
            _loadingRecipeItem = true;
            RecipeItemBox.ItemsSource = null;
            RecipeItemBox.ItemsSource = ItemRepo.All(false);
            RecipeItemBox.SelectedValuePath = "Id";
            if (selectedItem != null) RecipeItemBox.SelectedValue = selectedItem;
            if (RecipeItemBox.SelectedItem == null && RecipeItemBox.Items.Count > 0) RecipeItemBox.SelectedIndex = 0;
            _loadingRecipeItem = false;
        }

        private void BuildRecipeRows()
        {
            RecipePanel.Children.Clear();
            var item = RecipeItemBox.SelectedItem as MenuItem;
            if (item == null)
            {
                RecipeHint.Text = "أضف أصنافاً أولاً من صفحة الأصناف.";
                return;
            }

            var lines = RecipeRepo.ForItem(item.Id);
            if (lines.Count == 0)
            {
                RecipeHint.Text = "لا توجد مكونات مسجلة لهذا الصنف، البيع لا يخصم من المخزون.";
                return;
            }

            RecipeHint.Text = "تكلفة المكونات للصنف: " + Money.FormatWithCurrency(RecipeRepo.CostOf(item.Id));

            foreach (var line in lines)
            {
                var border = new Border
                {
                    Background = (Brush)FindResource("SurfaceAltBrush"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(10, 6, 10, 6),
                    Margin = new Thickness(0, 0, 0, 5)
                };

                var grid = new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var text = new TextBlock
                {
                    Text = line.MaterialName + " · " + Money.Format(line.Qty) + " " + line.Unit,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)FindResource("TextBrush")
                };
                grid.Children.Add(text);

                var remove = new Button
                {
                    Content = "حذف",
                    Style = (Style)FindResource("GhostButton"),
                    Padding = new Thickness(14, 3, 14, 3),
                    FontSize = 11
                };
                var captured = line;
                remove.Click += (s, e) =>
                {
                    RecipeRepo.Remove(captured.Id);
                    BuildRecipeRows();
                };
                Grid.SetColumn(remove, 1);
                grid.Children.Add(remove);

                border.Child = grid;
                RecipePanel.Children.Add(border);
            }

            ListRows.Shade(RecipePanel);
        }

        private void LoadForEdit(Material material)
        {
            _editingId = material.Id;
            FormTitle.Text = "تعديل: " + material.Name;
            NameBox.Text = material.Name;
            UnitBox.SelectedItem = material.Unit;
            StockBox.Text = Money.Format(material.Stock);
            LowBox.Text = Money.Format(material.LowStock);
            CostBox.Text = Money.Format(material.Cost);
            SaveButton.Content = "تحديث المادة";
            CancelButton.Visibility = Visibility.Visible;
        }

        private void ClearForm()
        {
            _editingId = null;
            FormTitle.Text = "مادة جديدة";
            NameBox.Text = "";
            StockBox.Text = "0";
            LowBox.Text = "0";
            CostBox.Text = "0";
            SaveButton.Content = "حفظ المادة";
            CancelButton.Visibility = Visibility.Collapsed;
        }

        private void CancelEdit_Click(object sender, RoutedEventArgs e)
        {
            ClearForm();
        }

        private void SaveMaterial_Click(object sender, RoutedEventArgs e)
        {
            var name = (NameBox.Text ?? "").Trim();
            if (name.Length == 0)
            {
                Messages.Warn("المادة", "أدخل اسم المادة.");
                return;
            }

            var unit = UnitBox.SelectedItem as string ?? "قطعة";
            var stock = Money.Parse(StockBox.Text);
            var low = Money.Parse(LowBox.Text);
            var cost = Money.Parse(CostBox.Text);

            if (_editingId == null)
            {
                MaterialRepo.Add(name, unit, stock, low, cost);
            }
            else
            {
                MaterialRepo.Update(_editingId, name, unit, low, cost);
                MaterialRepo.SetStock(_editingId, stock);
            }

            ClearForm();
            Refresh();
        }

        private void RecipeItem_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingRecipeItem) return;
            BuildRecipeRows();
        }

        private void AddRecipe_Click(object sender, RoutedEventArgs e)
        {
            var item = RecipeItemBox.SelectedItem as MenuItem;
            var material = RecipeMaterialBox.SelectedItem as Material;
            if (item == null || material == null)
            {
                Messages.Warn("الوصفة", "اختر الصنف والمادة أولاً.");
                return;
            }

            var qty = Money.Parse(RecipeQtyBox.Text);
            if (qty <= 0)
            {
                Messages.Warn("الوصفة", "أدخل كمية أكبر من صفر.");
                return;
            }

            RecipeRepo.Set(item.Id, material.Id, qty);
            RecipeQtyBox.Text = "1";
            BuildRecipeRows();
        }
    }
}
