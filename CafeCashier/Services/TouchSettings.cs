using System;
using System.Runtime.InteropServices;
using System.Windows;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// On-screen input for touch screens: off, on, or automatic (touch-capable machines only).
    /// Size and position live in the settings table, which is per machine and survives upgrades.
    /// </summary>
    public static class TouchSettings
    {
        public const string ModeAuto = "auto";
        public const string ModeOn = "on";
        public const string ModeOff = "off";

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int index);

        private const int SM_DIGITIZER = 94;
        private const int SM_MAXIMUMTOUCHES = 95;
        private const int NID_INTEGRATED_TOUCH = 0x01;
        private const int NID_EXTERNAL_TOUCH = 0x02;

        public static bool TouchCapable
        {
            get
            {
                try
                {
                    var digitizer = GetSystemMetrics(SM_DIGITIZER);
                    var touches = GetSystemMetrics(SM_MAXIMUMTOUCHES);
                    var touch = (digitizer & NID_INTEGRATED_TOUCH) == NID_INTEGRATED_TOUCH
                                || (digitizer & NID_EXTERNAL_TOUCH) == NID_EXTERNAL_TOUCH;
                    return touch && touches > 0;
                }
                catch { return false; }
            }
        }

        public static string Mode
        {
            get { return SettingsRepo.Get("touch_mode", ModeAuto); }
            set { SettingsRepo.Set("touch_mode", value); }
        }

        public static bool Locked
        {
            get { return SettingsRepo.GetInt("touch_locked", 0) == 1; }
            set { SettingsRepo.Set("touch_locked", value ? "1" : "0"); }
        }

        public static bool Enabled
        {
            get
            {
                var mode = Mode;
                if (mode == ModeOff) return false;
                if (mode == ModeOn) return true;
                return TouchCapable;
            }
        }

        public static double NumpadScale
        {
            get { return Clamp(ReadDouble("touch_numpad_scale", 1.0), 0.8, MaxNumpadScale); }
            set { SettingsRepo.Set("touch_numpad_scale", value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); }
        }

        public static double KeyboardScale
        {
            get { return Clamp(ReadDouble("touch_keyboard_scale", 1.0), 0.8, MaxKeyboardScale); }
            set { SettingsRepo.Set("touch_keyboard_scale", value.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)); }
        }

        // Unscaled sizes of the two pads, including their border and the resize strip.
        private const double NumpadBaseWidth = 324;
        private const double NumpadBaseHeight = 300;
        private const double KeyboardBaseWidth = 745;
        private const double KeyboardBaseHeight = 420;

        /// <summary>
        /// The largest scale whose pad still fits the screen at the current DPI. The screen's
        /// working area is already in device-independent units, so 150% scaling shrinks the
        /// budget the same way it shrinks the desktop. A pad that grows off the edge is worse
        /// than one that cannot grow, so this is a hard ceiling.
        /// </summary>
        public static double MaxNumpadScale { get { return MaxScaleFor(NumpadBaseWidth, NumpadBaseHeight); } }
        public static double MaxKeyboardScale { get { return MaxScaleFor(KeyboardBaseWidth, KeyboardBaseHeight); } }

        public static double MaxScaleFor(double baseWidth, double baseHeight)
        {
            try
            {
                var area = SystemParameters.WorkArea;
                if (area.Width <= 0 || area.Height <= 0) return 1.8;
                var byWidth = (area.Width - 24) / baseWidth;
                var byHeight = (area.Height - 24) / baseHeight;
                var max = Math.Min(1.8, Math.Min(byWidth, byHeight));
                max = Math.Round(max, 2);
                return max < 0.8 ? 0.8 : max;
            }
            catch { return 1.8; }
        }

        public static double MaxScale(bool numberPad)
        {
            return numberPad ? MaxNumpadScale : MaxKeyboardScale;
        }

        public static string Position(string which)
        {
            return SettingsRepo.Get("touch_" + which + "_pos", "");
        }

        public static void SavePosition(string which, double left, double top)
        {
            SettingsRepo.Set("touch_" + which + "_pos",
                left.ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "," +
                top.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
        }

        private static double ReadDouble(string key, double fallback)
        {
            double parsed;
            var raw = SettingsRepo.Get(key, "");
            if (double.TryParse(raw, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out parsed)) return parsed;
            return fallback;
        }

        private static double Clamp(double value, double min, double max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
