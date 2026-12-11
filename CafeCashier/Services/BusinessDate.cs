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
