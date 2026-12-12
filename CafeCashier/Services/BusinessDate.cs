using System;
using System.Globalization;

namespace CafeCashier.Services
{
    /// <summary>
    /// Business day runs 07:00 -> 07:00, exactly like the PHP system.
    /// </summary>
    public static class BusinessDate
    {
        public static int StartHour
        {
            get
            {
                var raw = Data.SettingsRepo.Get("business_day_start_hour", "7");
                int hour;
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out hour) && hour >= 0 && hour <= 23)
                    return hour;
                return 7;
            }
        }

        public static int EndHour
        {
            get
            {
                var raw = Data.SettingsRepo.Get("business_day_end_hour", "6");
                int hour;
                if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out hour) && hour >= 0 && hour <= 23)
                    return hour;
                return 6;
            }
        }

        /// <summary>
        /// True when the two hours describe a window that closes before it opens again, which is the
        /// normal cafe case (7 in the morning to 6 the next morning). Equal hours mean a full day.
        /// </summary>
        public static bool WindowWraps
        {
            get { return StartHour == EndHour || EndHour < StartHour; }
        }

        /// <summary>
        /// The window in the words a cashier uses, with the dates it covers. Anything recorded outside
        /// the window still belongs to the business day that is currently open, so no sale can fall
        /// out of every day.
        /// </summary>
        public static string WindowLabel(DateTime now)
        {
            var day = Today(now);
            var end = WindowWraps && EndHour < StartHour ? day.AddDays(1) : day;
            var culture = new CultureInfo("ar-EG");
            return "من " + HourText(StartHour) + " " + day.ToString("d MMMM", culture)
                + " لحد " + HourText(EndHour) + " " + end.ToString("d MMMM", culture);
        }

        public static string HourText(int hour)
        {
            var suffix = hour < 12 ? "صبح" : (hour < 18 ? "بعد الظهر" : "بالليل");
            var shown = hour % 12;
            if (shown == 0) shown = 12;
            return shown.ToString(CultureInfo.InvariantCulture) + " " + suffix;
        }

        public static bool ValidHours(int start, int end)
        {
            return start >= 0 && start <= 23 && end >= 0 && end <= 23;
        }

        public static DateTime Today(DateTime now)
        {
            return now.Hour < StartHour ? now.Date.AddDays(-1) : now.Date;
        }

        public static DateTime Today()
        {
            return Today(DateTime.Now);
        }

        public static string Key(DateTime now)
        {
            return Today(now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static string Key()
        {
            return Key(DateTime.Now);
        }

        public static string Label(DateTime now)
        {
            var d = Today(now);
            return d.ToString("dddd d MMMM yyyy", new CultureInfo("ar-EG"));
        }
    }
}
