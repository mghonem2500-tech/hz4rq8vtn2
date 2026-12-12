using System;
using System.Globalization;

namespace CafeCashier.Services
{
    /// <summary>
    /// Arabic counts its nouns: one, two, three to ten, then the singular again from eleven up.
    /// Every count the program shows comes from here, so one screen cannot say "3 صنف" while the
    /// screen beside it says "3 أصناف".
    /// </summary>
    public static class ArabicWords
    {
        private static string Count(int count, string one, string two, string few, string many)
        {
            var n = Math.Abs(count);
            if (n == 1) return one;
            if (n == 2) return two;
            if (n >= 3 && n <= 10) return n.ToString(CultureInfo.InvariantCulture) + " " + few;
            return n.ToString(CultureInfo.InvariantCulture) + " " + many;
        }

        public static string Items(int count) { return Count(count, "صنف واحد", "صنفين", "أصناف", "صنف"); }

        public static string Expenses(int count) { return Count(count, "مصروف واحد", "مصروفين", "مصروفات", "مصروف"); }

        public static string Suppliers(int count) { return Count(count, "مورد واحد", "موردين", "موردين", "مورد"); }

        public static string Tables(int count) { return Count(count, "ترابيزة واحدة", "ترابيزتين", "ترابيزات", "ترابيزة"); }

        public static string Customers(int count) { return Count(count, "عميل واحد", "عميلين", "عملاء", "عميل"); }

        public static string Orders(int count) { return Count(count, "طلب واحد", "طلبين", "طلبات", "طلب"); }

        public static string OpenOrders(int count) { return Count(count, "طلب مفتوح", "طلبين مفتوحين", "طلبات مفتوحة", "طلب مفتوح"); }

        public static string Invoices(int count) { return Count(count, "فاتورة واحدة", "فاتورتين", "فواتير", "فاتورة"); }

        public static string Shifts(int count) { return Count(count, "وردية واحدة", "ورديتين", "ورديات", "وردية"); }

        public static string Days(int count) { return Count(count, "يوم واحد", "يومين", "أيام", "يوم"); }

        public static string Minutes(int minutes) { return Count(minutes, "دقيقة واحدة", "دقيقتين", "دقايق", "دقيقة"); }

        public static string Materials(int count) { return Count(count, "مادة واحدة", "مادتين", "مواد", "مادة"); }

        public static string Rentals(int count) { return Count(count, "إيجار واحد", "إيجارين", "إيجارات", "إيجار"); }

        /// <summary>Rentals that are running right now, with the word for running agreeing with them.</summary>
        public static string RunningRentals(int count)
        {
            if (count == 1) return "إيجار واحد شغال";
            if (count == 2) return "إيجارين شغالين";
            if (count >= 3 && count <= 10) return count.ToString(CultureInfo.InvariantCulture) + " إيجارات شغالة";
            return count.ToString(CultureInfo.InvariantCulture) + " إيجار شغال";
        }

        public static string Moves(int count) { return Count(count, "حركة واحدة", "حركتين", "حركات", "حركة"); }

        public static string Chairs(int count) { return Count(count, "كرسي واحد", "كرسيين", "كراسي", "كرسي"); }

        public static string Devices(int count) { return Count(count, "جهاز واحد", "جهازين", "أجهزة", "جهاز"); }

        public static string Lines(int count) { return Count(count, "سطر واحد", "سطرين", "سطور", "سطر"); }

        /// <summary>The same count where the lines are new to the kitchen, so the adjective agrees too.</summary>
        public static string NewLines(int count) { return Count(count, "سطر جديد", "سطرين جداد", "سطور جديدة", "سطر جديد"); }

        /// <summary>Points carry a decimal balance, so they get their own wording.</summary>
        public static string Points(decimal points)
        {
            var whole = Math.Abs(points);
            if (whole == 1m) return "نقطة واحدة";
            if (whole == 2m) return "نقطتين";
            if (whole >= 3m && whole <= 10m) return whole.ToString("0.##", CultureInfo.InvariantCulture) + " نقاط";
            return whole.ToString("0.##", CultureInfo.InvariantCulture) + " نقطة";
        }
    }
}
