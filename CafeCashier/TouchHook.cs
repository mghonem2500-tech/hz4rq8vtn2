using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CafeCashier.Services;
using CafeCashier.Views;

namespace CafeCashier
{
    /// <summary>
    /// Opens the on-screen pad when a field takes focus, on touch machines or when forced on.
    /// A real keyboard and mouse keep working: the pad only types into the focused field.
    /// </summary>
    public static class TouchHook
    {
        private static OnScreenInput _open;

        public static void Install()
        {
            EventManager.RegisterClassHandler(typeof(TextBox), UIElement.GotKeyboardFocusEvent,
                new KeyboardFocusChangedEventHandler(OnFocus));
        }

        public static void CloseOpen()
        {
            try { if (_open != null) _open.Close(); } catch { }
            _open = null;
        }

        private static void OnFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            var box = sender as TextBox;
            if (box == null) return;
            if (!TouchSettings.Enabled) return;
            if (!box.IsVisible || box.IsReadOnly) return;
            if (box.Tag as string == "no-touch") return;

            CloseOpen();
            var kind = LooksNumeric(box) ? OnScreenInput.PadKind.Number : OnScreenInput.PadKind.Text;
            try
            {
                _open = new OnScreenInput(kind, box);
                _open.Closed += (s, args) => { _open = null; };
                _open.Show();
            }
            catch { _open = null; }
        }

        private static bool LooksNumeric(TextBox box)
        {
            var tag = box.Tag as string;
            if (tag == "num") return true;
            if (tag == "text") return false;

            var name = box.Name ?? "";
            var hints = new[] { "Amount", "Price", "Cash", "Qty", "Pin", "Rate", "Count", "Day", "Port", "Stock", "Cost", "Paid", "Total", "Discount", "Percent", "Box" };
            foreach (var hint in hints)
            {
                if (name.IndexOf(hint, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }

            var text = (box.Text ?? "").Trim();
            if (text.Length == 0) return false;
            decimal parsed;
            return decimal.TryParse(text, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out parsed);
        }
    }
}
