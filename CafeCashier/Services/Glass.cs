using System;
using System.Windows;
using System.Windows.Media;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// The light glass look: a translucent surface, a soft gradient edge and one highlight line.
    /// There is no blur of the backdrop on purpose. A blur re-renders everything behind the panel
    /// on every frame, which a till on a cheap machine cannot afford; a translucent brush costs
    /// the same as a solid one. One switch turns it all off and returns the flat surfaces.
    /// </summary>
    public static class Glass
    {
        public const string SettingKey = "glass_effects";

        public static bool Enabled
        {
            get { return SettingsRepo.Get(SettingKey, "1") == "1"; }
            set { SettingsRepo.Set(SettingKey, value ? "1" : "0"); Apply(); }
        }

        /// <summary>Puts the card brushes in place for the current theme and the current switch.</summary>
        public static void Apply()
        {
            var app = Application.Current;
            if (app == null) return;
            var on = Enabled;
            Set(app, "CardBrush", on ? "GlassCardBrush" : "SurfaceBrush");
            Set(app, "CardEdgeBrush", on ? "GlassEdgeBrush" : "BorderBrush2");
            Set(app, "CardSheenBrush", on ? "SheenBrush" : "TransparentBrush");
        }

        private static void Set(Application app, string target, string sourceKey)
        {
            var value = app.TryFindResource(sourceKey);
            if (value == null) return;
            app.Resources[target] = value;
        }
    }
}
