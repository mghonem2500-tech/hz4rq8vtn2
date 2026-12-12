using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CafeCashier.Data;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// A floating, draggable on-screen pad: a numpad for numeric fields and a letter keyboard
    /// (Arabic and Latin) for text fields. The + and - on its left edge change the size, and the
    /// text grows with the keys. The lock in Settings freezes size and position for cashiers.
    /// </summary>
    public class OnScreenInput : Window
    {
        public enum PadKind { Number, Text }

        private readonly PadKind _kind;
        private readonly TextBox _target;
        private readonly string _which;
        private StackPanel _resizeStrip;
        private Border _root;
        private double _scale;
        private bool _latin;

        // The full standard Arabic rows, right to left as they are typed: every letter of the
        // alphabet is on the pad, and the hamza forms and the two common marks sit on their own
        // row so a cashier never has to leave the pad to write a name.
        private static readonly string[][] ArabicRows =
        {
            new[] { "ط", "ض", "ص", "ث", "ق", "ف", "غ", "ع", "ه", "خ", "ح", "ج", "د" },
            new[] { "ش", "س", "ي", "ب", "ل", "ا", "ت", "ن", "م", "ك" },
            new[] { "ئ", "ء", "ؤ", "ر", "لا", "ى", "ة", "و", "ز", "ظ" },
            new[] { "أ", "إ", "آ", "ذ", "،", "؟", "." },
            new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-" }
        };

        private static readonly string[][] LatinRows =
        {
            new[] { "q", "w", "e", "r", "t", "y", "u", "i", "o", "p" },
            new[] { "a", "s", "d", "f", "g", "h", "j", "k", "l", ".", "'" },
            new[] { "z", "x", "c", "v", "b", "n", "m", ",", "/", "?" },
            new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "-" }
        };

        internal static string[][] RowsForTest(bool latin)
        {
            return latin ? LatinRows : ArabicRows;
        }

        internal void TypeForTest(string label)
        {
            Press(label);
        }

        public OnScreenInput(PadKind kind, TextBox target)
        {
            _kind = kind;
            _target = target;
            _which = kind == PadKind.Number ? "numpad" : "keyboard";
            _scale = kind == PadKind.Number ? TouchSettings.NumpadScale : TouchSettings.KeyboardScale;
            _scale = Math.Min(_scale, TouchSettings.MaxScale(kind == PadKind.Number));
            _latin = SettingsRepo.Get("touch_keyboard_latin", "0") == "1";

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = (FontFamily)Application.Current.TryFindResource("AppFont") ?? new FontFamily("Segoe UI");

            Build();
            PlaceAwayFromTarget();

            // A different monitor or a DPI change moves the ceiling under us: re-fit and keep
            // the pad where it was, rather than leaving half of it off the screen.
            SystemParameters.StaticPropertyChanged += (s2, e2) =>
            {
                try
                {
                    var max = TouchSettings.MaxScale(_kind == PadKind.Number);
                    if (_scale <= max) return;
                    _scale = max;
                    var left = Left;
                    var top = Top;
                    Content = null;
                    Build();
                    UpdateLayout();
                    Left = left;
                    Top = top;
                }
                catch { }
            };
        }

        private Brush Res(string key, Color fallback)
        {
            var brush = Application.Current.TryFindResource(key) as Brush;
            return brush ?? new SolidColorBrush(fallback);
        }

        private Brush Surface { get { return Res("SurfaceBrush", Color.FromRgb(0xFA, 0xF6, 0xEE)); } }
        private Brush SurfaceAlt { get { return Res("SurfaceAltBrush", Color.FromRgb(0xF1, 0xEB, 0xDF)); } }
        private Brush Line { get { return Res("BorderBrush2", Color.FromRgb(0xDC, 0xD4, 0xC4)); } }
        private Brush Text { get { return Res("TextBrush", Color.FromRgb(0x2A, 0x28, 0x24)); } }
        private Brush Muted { get { return Res("MutedBrush", Color.FromRgb(0x8A, 0x85, 0x7B)); } }
        private Brush Brass { get { return Res("BrassBrush", Color.FromRgb(0xC9, 0xA2, 0x27)); } }
        private Brush Ink { get { return Res("InkBrush", Color.FromRgb(0x1B, 0x1A, 0x1F)); } }

        private void Build()
        {
            _root = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = Surface,
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black }
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _resizeStrip = new StackPanel { VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 0, 8, 0) };

            var drag = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(8),
                Background = SurfaceAlt,
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.SizeAll,
                ToolTip = TouchSettings.Locked ? "الوضع مقفول من الإعدادات" : "اسحب من هنا لتحريك اللوحة"
            };
            drag.Child = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Muted
            };
            drag.MouseLeftButtonDown += (s, e) =>
            {
                if (TouchSettings.Locked) return;
                try { DragMove(); } catch { }
                SavePosition();
            };
            _resizeStrip.Children.Add(drag);

            if (!TouchSettings.Locked)
            {
                _resizeStrip.Children.Add(SizeButton("+", 0.1));
                _resizeStrip.Children.Add(SizeButton("−", -0.1));
            }
            else
            {
                var badge = new Border
                {
                    Background = SurfaceAlt,
                    BorderBrush = Line,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(0, 6, 0, 0),
                    Padding = new Thickness(2, 7, 2, 7),
                    ToolTip = "الحجم والموضع مقفولان من الإعدادات"
                };
                badge.Child = new TextBlock
                {
                    Text = "🔒",
                    FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = Brass
                };
                _resizeStrip.Children.Add(badge);
            }

            Grid.SetColumn(_resizeStrip, 0);
            grid.Children.Add(_resizeStrip);

            var keys = _kind == PadKind.Number ? BuildNumpad() : BuildKeyboard();
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            _root.Child = grid;
            Content = _root;
        }

        private FrameworkElement SizeButton(string label, double delta)
        {
            var host = new Border
            {
                Height = 36,
                Margin = new Thickness(0, 6, 0, 0),
                CornerRadius = new CornerRadius(8),
                Background = SurfaceAlt,
                BorderBrush = Line,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            host.Child = new TextBlock
            {
                Text = label,
                FontSize = 19,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Text
            };
            host.MouseLeftButtonUp += (s, e) => Resize(delta);
            return host;
        }

        private void Resize(double delta)
        {
            if (TouchSettings.Locked) return;
            var ceiling = TouchSettings.MaxScale(_kind == PadKind.Number);
            _scale = Math.Min(ceiling, Math.Max(0.8, _scale + delta));
            if (_kind == PadKind.Number) TouchSettings.NumpadScale = _scale;
            else TouchSettings.KeyboardScale = _scale;

            var left = Left;
            var top = Top;
            Content = null;
            Build();
            UpdateLayout();
            Left = left;
            Top = top;
            SavePosition();
        }

        private FrameworkElement BuildNumpad()
        {
            var grid = new Grid { Width = 268 * _scale };
            for (var c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var r = 0; r < 4; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(66 * _scale) });

            var layout = new[,]
            {
                { "7", "8", "9", "⌫" },
                { "4", "5", "6", "C" },
                { "1", "2", "3", "." },
                { "0", "00", "✓", "" }
            };

            for (var r = 0; r < 4; r++)
            {
                for (var c = 0; c < 4; c++)
                {
                    var label = layout[r, c];
                    if (string.IsNullOrEmpty(label)) continue;
                    var key = KeyTile(label, label == "✓");
                    if (r == 3 && c == 2) Grid.SetColumnSpan(key, 2);
                    Grid.SetRow(key, r);
                    Grid.SetColumn(key, c);
                    grid.Children.Add(key);
                }
            }
            return grid;
        }

        private FrameworkElement BuildKeyboard()
        {
            var outer = new StackPanel();

            // language toggle
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            bar.Children.Add(LanguageChip("عربي", !_latin));
            bar.Children.Add(LanguageChip("EN", _latin));
            outer.Children.Add(bar);

            var rows = _latin ? LatinRows : ArabicRows;
            foreach (var row in rows)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var label in row)
                {
                    var key = KeyTile(label, false);
                    key.MinWidth = 0;
                    key.Width = 48 * _scale;
                    key.Height = 50 * _scale;
                    key.Margin = new Thickness(2);
                    line.Children.Add(key);
                }
                outer.Children.Add(line);
            }

            var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var space = KeyTile("مسافة", false);
            space.Width = 250 * _scale;
            space.Height = 50 * _scale;
            bottom.Children.Add(space);

            var back = KeyTile("⌫", false);
            back.Width = 76 * _scale;
            back.Height = 50 * _scale;
            back.Margin = new Thickness(4, 3, 3, 3);
            bottom.Children.Add(back);

            var enter = KeyTile("✓", true);
            enter.Width = 76 * _scale;
            enter.Height = 50 * _scale;
            bottom.Children.Add(enter);
            outer.Children.Add(bottom);
            return outer;
        }

        private FrameworkElement LanguageChip(string label, bool active)
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(999),
                Background = active ? Brass : SurfaceAlt,
                BorderBrush = active ? Brass : Line,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 6, 16, 6),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand
            };
            chip.Child = new TextBlock
            {
                Text = label,
                FontSize = 13 * Math.Max(1.0, _scale * 0.9),
                FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                Foreground = active ? Ink : Text
            };
            chip.MouseLeftButtonUp += (s, e) =>
            {
                var wantLatin = label == "EN";
                if (wantLatin == _latin) return;
                _latin = wantLatin;
                SettingsRepo.Set("touch_keyboard_latin", _latin ? "1" : "0");
                var left = Left;
                var top = Top;
                Content = null;
                Build();
                UpdateLayout();
                Left = left;
                Top = top;
            };
            return chip;
        }

        /// <summary>
        /// A key with a real surface and a strong foreground, so it reads at arm's length
        /// in a lit room instead of looking disabled.
        /// </summary>
        private Border KeyTile(string label, bool primary)
        {
            var tile = new Border
            {
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(12),
                Background = primary ? Brass : SurfaceAlt,
                BorderBrush = primary ? Brass : Line,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                MinWidth = 56 * _scale,
                MinHeight = 54 * _scale
            };
            tile.Child = new TextBlock
            {
                Text = label,
                FontSize = 21 * _scale,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = primary ? Ink : Text
            };
            tile.MouseLeftButtonDown += (s, e) =>
            {
                tile.Background = primary ? Brass : Surface;
                tile.Opacity = 0.85;
            };
            tile.MouseLeftButtonUp += (s, e) =>
            {
                tile.Background = primary ? Brass : SurfaceAlt;
                tile.Opacity = 1;
                Press(label);
            };
            return tile;
        }

        private void Press(string label)
        {
            if (_target == null) { Close(); return; }
            switch (label)
            {
                case "✓":
                    Close();
                    return;
                case "⌫":
                    if (_target.Text.Length > 0)
                        _target.Text = _target.Text.Substring(0, _target.Text.Length - 1);
                    _target.CaretIndex = _target.Text.Length;
                    return;
                case "C":
                    _target.Text = "";
                    return;
                case "مسافة":
                    Insert(" ");
                    return;
            }
            Insert(label);
        }

        private void Insert(string text)
        {
            var box = _target;
            var index = box.CaretIndex < 0 || box.CaretIndex > box.Text.Length ? box.Text.Length : box.CaretIndex;
            box.Text = box.Text.Insert(index, text);
            box.CaretIndex = index + text.Length;
            box.Focus();
        }

        private void PlaceAwayFromTarget()
        {
            var screen = SystemParameters.WorkArea;
            var saved = TouchSettings.Position(_which);
            if (!string.IsNullOrEmpty(saved))
            {
                var parts = saved.Split(',');
                double left, top;
                if (parts.Length == 2 && double.TryParse(parts[0], out left) && double.TryParse(parts[1], out top))
                {
                    Left = Math.Max(screen.Left, Math.Min(left, screen.Right - 120));
                    Top = Math.Max(screen.Top, Math.Min(top, screen.Bottom - 80));
                    return;
                }
            }

            var width = _kind == PadKind.Number ? 320 : 600;
            var height = _kind == PadKind.Number ? 320 : 290;
            Left = screen.Right - width - 24;
            Top = screen.Bottom - height - 24;

            if (_target != null)
            {
                try
                {
                    var origin = _target.PointToScreen(new Point(0, 0));
                    var fieldBottom = origin.Y + _target.ActualHeight;
                    if (Math.Abs(origin.Y - Top) < height) Top = Math.Max(screen.Top + 8, origin.Y - height - 16);
                    if (fieldBottom > Top && origin.Y < Top + height) Top = Math.Min(screen.Bottom - height - 8, fieldBottom + 12);
                }
                catch { }
            }
        }

        private void SavePosition()
        {
            if (TouchSettings.Locked) return;
            TouchSettings.SavePosition(_which, Left, Top);
        }
    }
}
