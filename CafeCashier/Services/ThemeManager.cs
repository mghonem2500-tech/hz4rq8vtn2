using System;
using System.Windows;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// Swaps the palette dictionary (Light.xaml / Dark.xaml) at runtime.
    /// Styles in Theme.xaml reference brushes with DynamicResource, so a swap repaints
    /// every control that is still alive; screens that build rows in code are rebuilt.
    /// </summary>
    public static class ThemeManager
    {
        public const string Light = "light";
        public const string Dark = "dark";

        public static string Current { get; private set; }

        public static string Saved()
        {
            var value = SettingsRepo.Get("theme", Light);
            return string.Equals(value, Dark, StringComparison.OrdinalIgnoreCase) ? Dark : Light;
        }

        public static void ApplySaved()
        {
            Apply(Saved());
        }

        public static void Apply(string theme)
        {
            var app = Application.Current;
            if (app == null) return;

            var wanted = string.Equals(theme, Dark, StringComparison.OrdinalIgnoreCase) ? Dark : Light;
            var dictionaries = app.Resources.MergedDictionaries;

            for (int i = dictionaries.Count - 1; i >= 0; i--)
            {
                var source = dictionaries[i].Source;
                if (source == null) continue;
                var text = source.OriginalString ?? "";
                if (text.IndexOf("Dark.xaml", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("Light.xaml", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    dictionaries.RemoveAt(i);
                }
            }

            var uri = new Uri(wanted == Dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative);
            dictionaries.Insert(0, new ResourceDictionary { Source = uri });
            Current = wanted;
            Glass.Apply();
        }
    }
}
