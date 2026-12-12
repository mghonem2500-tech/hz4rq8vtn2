using System;
using System.Text;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    public class RentalQuote
    {
        public decimal Amount { get; set; }
        public TimeSpan Display { get; set; }
        public bool Expired { get; set; }
        public bool CountUp { get; set; }
        public int HalfHours { get; set; }
        public string TypeLabel { get; set; }
    }

    public static class RentalMath
    {
        public const int GraceMinutes = 5;

        public static string TypeLabel(string rentalType)
        {
            switch ((rentalType ?? "").ToLowerInvariant())
            {
                case "30min": return "نصف ساعة";
                case "60min": return "ساعة";
                case "open": return "مفتوح";
                default: return rentalType;
            }
        }

        /// <summary>How far past its booked time a fixed rental is. Zero when it still has time.</summary>
        public static TimeSpan Overtime(Rental rental, DateTime now)
        {
            if (rental == null || rental.IsOpenMode) return TimeSpan.Zero;
            var booked = TimeSpan.FromSeconds(rental.DurationSeconds);
            var elapsed = now - rental.StartTime;
            if (elapsed <= booked) return TimeSpan.Zero;
            return elapsed - booked;
        }

        /// <summary>
        /// The machine a rental table is, taken from the table's own name, so a billiards table says
        /// بلياردو and a PlayStation says بلايستيشن without a word hardcoded per kind. A third kind
        /// later needs no code: whatever the shop named the table is what the card says.
        /// </summary>
        public static string MachineLabel(string tableName)
        {
            var name = (tableName ?? "").Trim();
            if (name.Length == 0) return "إيجار";
            var kept = new StringBuilder();
            foreach (var ch in name)
            {
                if (char.IsDigit(ch)) break;
                kept.Append(ch);
            }
            var word = kept.ToString().Trim();
            if (word.Length == 0) word = name;
            return word.Length > 16 ? word.Substring(0, 16) : word;
        }

        /// <summary>Arabic counts its minutes: one, two, three to ten, then the singular again.</summary>
        public static string MinutesWord(int minutes)
        {
            if (minutes <= 0) return "";
            return ArabicWords.Minutes(minutes);
        }

        public static RentalQuote Quote(Rental rental, DateTime now)
        {
            var quote = new RentalQuote { TypeLabel = TypeLabel(rental.RentalType) };
            if (rental == null) return quote;

            var elapsed = now - rental.StartTime;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

            if (rental.IsOpenMode)
            {
                var minutes = (int)Math.Floor(elapsed.TotalMinutes);
                var chargeable = Math.Max(0, minutes - GraceMinutes);
                var halfHours = chargeable / 30;
                if (minutes > 0 && halfHours == 0) halfHours = 1;
                quote.HalfHours = halfHours;
                quote.Amount = halfHours * rental.Rate30;
                quote.Display = elapsed;
                quote.CountUp = true;
                quote.Expired = false;
            }
            else
            {
                var remaining = TimeSpan.FromSeconds(rental.DurationSeconds) - elapsed;
                quote.Display = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
                quote.Amount = rental.Price;
                quote.Expired = remaining <= TimeSpan.Zero;
                quote.CountUp = false;
            }
            return quote;
        }
    }
}
