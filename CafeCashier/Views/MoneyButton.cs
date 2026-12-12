using System;
using System.Windows.Controls;
using System.Windows.Media;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// One rule for every money button in the program: it stays off until its amount box holds a
    /// figure above zero, so a tap can never record an empty movement or a zero one.
    /// </summary>
    public static class MoneyButton
    {
        public static void Bind(TextBox amountBox, params Button[] buttons)
        {
            if (amountBox == null) return;
            Action sync = delegate
            {
                var live = Money.Parse(amountBox.Text) > 0m;
                foreach (var button in buttons) if (button != null) button.IsEnabled = live;
            };
            amountBox.TextChanged += delegate { sync(); };
            sync();
        }
    }

    /// <summary>
    /// Every plain list gets the same gentle stripe, so a long column of rows can be read across
    /// without losing the line. The screens build their own rows; this only shades them, and it
    /// leaves anything that is not a row alone: a heading, an empty-state line, a button.
    /// </summary>
    public static class ListRows
    {
        public static void Shade(Panel panel)
        {
            if (panel == null) return;
            var index = 0;
            foreach (var child in panel.Children)
            {
                var border = child as Border;
                if (border == null) continue;
                border.Background = (Brush)panel.FindResource(index % 2 == 0 ? "SurfaceAltBrush" : "RowAltBrush");
                index++;
            }
        }
    }
}
