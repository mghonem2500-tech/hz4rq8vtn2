using System;
using System.Globalization;

namespace CafeCashier.Services
{
    public static class Money
    {
        public static string Currency
        {
            get
            {
                var c = Data.SettingsRepo.Get("currency", "ج.م");
                return string.IsNullOrWhiteSpace(c) ? "ج.م" : c;
            }
        }

        /// <summary>
        /// Digits are written left to right even inside a right-to-left sentence. Without this marker a
        /// negative amount puts its minus on the wrong side and reads as 300.00- instead of -300.00,
        /// which is the kind of number nobody should have to decode.
        /// </summary>
        public static string Format(decimal value)
        {
            return "\u200E" + value.ToString("N2", CultureInfo.InvariantCulture) + "\u200E";
        }

        public static string FormatWithCurrency(decimal value)
        {
            return Format(value) + " " + Currency;
        }

        public static string Qty(decimal value)
        {
            if (value == decimal.Truncate(value)) return value.ToString("0", CultureInfo.InvariantCulture);
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static decimal Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0m;
            text = text.Trim().Replace("٫", ".").Replace(",", ".");
            decimal v;
            if (decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out v)) return v;
            return 0m;
        }

        public static string Time(TimeSpan span)
        {
            if (span < TimeSpan.Zero) span = TimeSpan.Zero;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}",
                (int)span.TotalHours, span.Minutes, span.Seconds);
        }
    }
}
