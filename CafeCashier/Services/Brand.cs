using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CafeCashier.Services
{
    /// <summary>
    /// The shop's own identity: its name and the logo it chose. The logo lives wherever the shop keeps
    /// it, so changing it is a path in settings, not a rebuild.
    /// </summary>
    public static class Brand
    {
        public const string DefaultName = "كافيه العميد";
        public const string LogoKey = "business_logo";

        public static string Name
        {
            get
            {
                var name = Data.SettingsRepo.Get("cafe_name", "");
                return string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim();
            }
        }

        public static string LogoPath
        {
            get { return Data.SettingsRepo.Get(LogoKey, ""); }
        }

        public static bool HasLogo
        {
            get
            {
                var path = LogoPath;
                return !string.IsNullOrWhiteSpace(path) && System.IO.File.Exists(path);
            }
        }

        /// <summary>The shop's logo when it has one, otherwise the mark the program ships with.</summary>
        public static ImageSource Logo()
        {
            try
            {
                if (HasLogo)
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(LogoPath, UriKind.Absolute);
                    image.EndInit();
                    image.Freeze();
                    return image;
                }
            }
            catch { }
            try { return new BitmapImage(new Uri("pack://application:,,,/Assets/mark.png")); }
            catch { return null; }
        }

        /// <summary>The shop's own logo file, or null. Customer-facing print uses this so a shop
        /// that never uploaded a logo prints nothing instead of the program's own mark.</summary>
        public static ImageSource ShopLogo()
        {
            try
            {
                if (!HasLogo) return null;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(LogoPath, UriKind.Absolute);
                image.EndInit();
                image.Freeze();
                return image;
            }
            catch { return null; }
        }

        public static void SetLogo(string path)
        {
            Data.SettingsRepo.Set(LogoKey, path ?? "");
        }
    }
}
