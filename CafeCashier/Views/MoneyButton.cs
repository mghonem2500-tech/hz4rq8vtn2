using System;
using System.Windows.Controls;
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
}
