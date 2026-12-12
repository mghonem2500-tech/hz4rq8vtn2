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
    /// الجرد السريع: a page of its own. Every material gets a box for what was actually counted; on save
    /// each difference becomes a counted stock movement with the user, the time and the reason on it,
    /// so the shelf and the log agree and nothing changes silently.
    /// </summary>
    public partial class QuickCountView : UserControl
    {
        private readonly List<Material> _materials = new List<Material>();
        private readonly Dictionary<string, TextBox> _boxes = new Dictionary<string, TextBox>();
        private readonly Dictionary<string, TextBlock> _diffs = new Dictionary<string, TextBlock>();

        public QuickCountView()
        {
            InitializeComponent();
            Loaded += (s, e) => Refresh();
        }

        public void Refresh()
        {
            if (RowsPanel == null) return;
            _materials.Clear();
            _boxes.Clear();
            _diffs.Clear();
            RowsPanel.Children.Clear();

            var materials = MaterialRepo.All(true);
            _materials.AddRange(materials);

            if (materials.Count == 0)
            {
                HintText.Text = "";
                SummaryText.Text = "";
                RowsPanel.Children.Add(new TextBlock
                {
                    Text = "لا توجد مواد مسجَّلة. أضف المواد من صفحة المخزون أولاً.",
                    FontSize = 12,
                    Foreground = (Brush)FindResource("MutedBrush")
                });
                return;
            }

            HintText.Text = ArabicWords.Materials(materials.Count);
            foreach (var material in materials) RowsPanel.Children.Add(BuildRow(material));
            ListRows.Shade(RowsPanel);
            UpdateSummary();
        }

        private Border BuildRow(Material material)
        {
            var border = new Border
            {
                Background = (Brush)FindResource("SurfaceAltBrush"),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(4, 5, 4, 5),
                Margin = new Thickness(0, 0, 0, 5)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });

            grid.Children.Add(new TextBlock
            {
                Text = material.Name,
                FontSize = 12,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = (Brush)FindResource("TextBrush")
            });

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
                TextAlignment = TextAlignment.Left,
                Margin = new Thickness(4, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)FindResource("MutedBrush")
            };
            Grid.SetColumn(stock, 2);
            grid.Children.Add(stock);

            var cell = new Grid();
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });

            var box = new TextBox
            {
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Tag = material.Id,
                Text = "",
                FontSize = 12
            };
            box.TextChanged += (s, e) => UpdateSummary();
            cell.Children.Add(box);

            var diff = new TextBlock
            {
                Text = "",
                FontSize = 11,
                TextAlignment = TextAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0)
            };
            Grid.SetColumn(diff, 1);
            cell.Children.Add(diff);

            Grid.SetColumn(cell, 3);
            grid.Children.Add(cell);

            _boxes[material.Id] = box;
            _diffs[material.Id] = diff;
            border.Child = grid;
            return border;
        }

        private decimal? Counted(Material material)
        {
            TextBox box;
            if (!_boxes.TryGetValue(material.Id, out box)) return null;
            var text = (box.Text ?? "").Trim();
            if (text.Length == 0) return null;
            decimal value;
            if (decimal.TryParse(text.Replace("٫", ".").Replace(",", "."), NumberStyles.Any, CultureInfo.InvariantCulture, out value))
                return value;
            return null;
        }

        private void UpdateSummary()
        {
            var counted = 0;
            var value = 0m;
            foreach (var material in _materials)
            {
                var actual = Counted(material);
                TextBlock diff;
                _diffs.TryGetValue(material.Id, out diff);
                if (diff == null) continue;

                if (actual == null)
                {
                    diff.Text = "";
                    continue;
                }

                var delta = actual.Value - material.Stock;
                if (Math.Abs(delta) < 0.0001m)
                {
                    diff.Text = "مطابق";
                    diff.Foreground = (Brush)FindResource("MutedBrush");
                    continue;
                }

                counted++;
                value += delta * material.Cost;
                diff.Text = (delta > 0 ? "+" : "") + Money.Format(delta);
                diff.Foreground = (Brush)FindResource(delta > 0 ? "SuccessBrush" : "DangerBrush");
            }

            SummaryText.Text = counted == 0
                ? "اكتب الكمية الفعلية في الخانة المقابلة. لا فروق مسجَّلة حتى الآن."
                : "فروق مسجَّلة " + counted.ToString(CultureInfo.InvariantCulture) + " · قيمتها " + Money.FormatWithCurrency(value) +
                  ". الحفظ يسجّل حركة جرد لكل مادة موثقة بالمستخدم والتاريخ والسبب.";
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var changes = new List<Material>();
            var counted = new List<decimal>();
            foreach (var material in _materials)
            {
                var actual = Counted(material);
                if (actual == null) continue;
                if (Math.Abs(actual.Value - material.Stock) < 0.0001m) continue;
                changes.Add(material);
                counted.Add(actual.Value);
            }

            if (changes.Count == 0)
            {
                Messages.Warn("لا فروق", "لم تُكتب كمية فعلية تختلف عن رصيد النظام.");
                return;
            }

            if (!Messages.Confirm("حفظ الجرد", "سيتم تعديل رصيد " + changes.Count.ToString(CultureInfo.InvariantCulture) + " مادة وتسجيل حركة جرد لكل واحدة. متابعة؟"))
                return;

            var reason = (ReasonBox.Text ?? "").Trim();
            if (reason.Length == 0) reason = "جرد سريع";
            var who = Session.Name;

            try
            {
                Db.Tx(conn =>
                {
                    for (var i = 0; i < changes.Count; i++)
                    {
                        var material = changes[i];
                        var actual = counted[i];
                        var delta = actual - material.Stock;
                        using (var cmd = Db.Cmd(conn, "UPDATE materials SET stock = @p1 WHERE id = @p0", material.Id, actual))
                            cmd.ExecuteNonQuery();
                        StockMoveRepo.Record(conn, material.Id, material.Name, delta, "count", reason + " — " + who);
                        AuditRepo.Write(conn, who, "inventory", "count",
                            "جرد " + material.Name + ": من " + Money.Qty(material.Stock) + " إلى " + Money.Qty(actual) + " — " + reason);
                    }
                });
            }
            catch (Exception ex)
            {
                Messages.Error("تعذر حفظ الجرد", ex.Message);
                return;
            }

            Messages.Info("تم حفظ الجرد", "سُجّلت " + changes.Count.ToString(CultureInfo.InvariantCulture) + " حركة جرد.");
            ReasonBox.Text = "";
            Refresh();
        }
    }
}
