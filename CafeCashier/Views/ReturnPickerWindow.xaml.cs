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
    /// Sending part of a purchase back. Every line starts at the quantity that came in, so one tap
    /// still returns the whole invoice; whatever is left in the boxes is exactly what leaves the
    /// shelf and comes off the supplier's account.
    /// </summary>
    public partial class ReturnPickerWindow : Window
    {
        private readonly List<PurchaseLine> _lines = new List<PurchaseLine>();
        private readonly List<TextBox> _boxes = new List<TextBox>();

        public List<PurchaseLine> Chosen { get; private set; }

        public ReturnPickerWindow()
        {
            InitializeComponent();
            Chosen = new List<PurchaseLine>();
        }

        public static List<PurchaseLine> Pick(Window owner, string invoiceLabel, List<PurchaseLine> lines)
        {
            var window = new ReturnPickerWindow();
            window.TitleText.Text = "مرتجع من فاتورة " + invoiceLabel;
            window.HintText.Text = "عدّل الكمية لو رجع جزء من البند فقط. اللي تسبه بلا تعديل يرجع بالكامل.";
            window.Load(lines);
            if (owner != null && owner.IsVisible) window.Owner = owner;
            var result = window.ShowDialog();
            return result == true ? window.Chosen : null;
        }

        /// <summary>Fills the window for a screenshot without opening it.</summary>
        internal void PrepareForRender(string invoiceLabel, List<PurchaseLine> lines)
        {
            TitleText.Text = "مرتجع من فاتورة " + invoiceLabel;
            HintText.Text = "عدّل الكمية لو رجع جزء من البند فقط. اللي تسبه بلا تعديل يرجع بالكامل.";
            Load(lines);
        }

        private void Load(List<PurchaseLine> lines)
        {
            _lines.Clear();
            _boxes.Clear();
            RowsPanel.Children.Clear();

            foreach (var line in lines)
            {
                _lines.Add(line);

                var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });

                var name = new TextBlock
                {
                    Text = line.MaterialName + " · " + Money.Format(line.UnitCost) + " للوحدة",
                    FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)Application.Current.TryFindResource("TextBrush"),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };

                var had = new TextBlock
                {
                    Text = Money.Qty(line.Qty),
                    FontSize = 13,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = (Brush)Application.Current.TryFindResource("MutedBrush")
                };

                var box = new TextBox
                {
                    Text = Money.Qty(line.Qty),
                    Height = 32,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    TextAlignment = TextAlignment.Center,
                    Tag = "num"
                };
                box.TextChanged += (s, e) => UpdateTotal();
                _boxes.Add(box);

                Grid.SetColumn(had, 1);
                Grid.SetColumn(box, 2);
                row.Children.Add(name);
                row.Children.Add(had);
                row.Children.Add(box);
                RowsPanel.Children.Add(row);
            }

            UpdateTotal();
        }

        private decimal QtyAt(int index)
        {
            var text = _boxes[index].Text;
            var qty = Money.Parse(text);
            if (qty < 0m) return 0m;
            return qty > _lines[index].Qty ? _lines[index].Qty : qty;
        }

        private void UpdateTotal()
        {
            if (_boxes.Count != _lines.Count) return;
            var total = 0m;
            var any = false;
            for (var i = 0; i < _lines.Count; i++)
            {
                var qty = QtyAt(i);
                if (qty > 0m) any = true;
                total += qty * _lines[i].UnitCost;
            }
            TotalText.Text = "قيمة المرتجع " + Money.FormatWithCurrency(total);
            OkButton.IsEnabled = any;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            var chosen = new List<PurchaseLine>();
            for (var i = 0; i < _lines.Count; i++)
            {
                var qty = QtyAt(i);
                if (qty <= 0m) continue;
                chosen.Add(new PurchaseLine
                {
                    MaterialId = _lines[i].MaterialId,
                    MaterialName = _lines[i].MaterialName,
                    Qty = qty,
                    UnitCost = _lines[i].UnitCost
                });
            }

            if (chosen.Count == 0)
            {
                Messages.Warn("المرتجع", "حدد كمية في بند واحد على الأقل.");
                return;
            }

            Chosen = chosen;
            DialogResult = true;
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
