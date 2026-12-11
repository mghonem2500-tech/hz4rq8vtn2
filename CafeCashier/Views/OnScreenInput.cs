using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CafeCashier.Services;

namespace CafeCashier.Views
{
    /// <summary>
    /// A floating, draggable on-screen pad: a numpad for numeric fields and a letter keyboard
    /// for text fields. The + and - on its left edge change the size; the lock in Settings
    /// freezes both size and position for cashiers.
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

        public OnScreenInput(PadKind kind, TextBox target)
        {
            _kind = kind;
            _target = target;
            _which = kind == PadKind.Number ? "numpad" : "keyboard";
            _scale = kind == PadKind.Number ? TouchSettings.NumpadScale : TouchSettings.KeyboardScale;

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
            Closed += (s, e) => { };
        }

        private Brush Res(string key, Brush fallback)
        {
            var brush = Application.Current.TryFindResource(key) as Brush;
            return brush ?? fallback;
        }

        private void Build()
        {
            _root = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = Res("SurfaceBrush", new SolidColorBrush(Color.FromRgb(0x1D, 0x1C, 0x21))),
                BorderBrush = Res("BorderBrush2", new SolidColorBrush(Color.FromRgb(0x33, 0x31, 0x38))),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 2, Opacity = 0.35, Color = Colors.Black }
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(38) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _resizeStrip = new StackPanel { VerticalAlignment = VerticalAlignment.Stretch, Margin = new Thickness(0, 0, 6, 0) };

            var drag = new Border
            {
                Height = 26,
                CornerRadius = new CornerRadius(6),
                Background = Res("SurfaceAltBrush", new SolidColorBrush(Color.FromRgb(0x26, 0x25, 0x2B))),
                Cursor = Cursors.SizeAll,
                ToolTip = TouchSettings.Locked ? "الوضع مقفول من الإعدادات" : "اسحب من هنا لتحريك اللوحة"
            };
            drag.Child = new TextBlock
            {
                Text = "⋮⋮",
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Res("MutedBrush", new SolidColorBrush(Color.FromRgb(0x9B, 0x96, 0x8C)))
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
                    Background = Res("SurfaceAltBrush", new SolidColorBrush(Color.FromRgb(0x26, 0x25, 0x2B))),
                    CornerRadius = new CornerRadius(6),
                    Margin = new Thickness(0, 6, 0, 0),
                    Padding = new Thickness(2, 6, 2, 6),
                    ToolTip = "الحجم والموضع مقفولان من الإعدادات"
                };
                badge.Child = new TextBlock
                {
                    Text = "🔒",
                    FontSize = 13,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = Res("BrassBrush", new SolidColorBrush(Color.FromRgb(0xC9, 0xA2, 0x27)))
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

        private Button SizeButton(string label, double delta)
        {
            var button = new Button
            {
                Content = label,
                Height = 34,
                Margin = new Thickness(0, 6, 0, 0),
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Res("TextBrush", new SolidColorBrush(Color.FromRgb(0x2A, 0x28, 0x24))),
                Background = Res("SurfaceAltBrush", new SolidColorBrush(Color.FromRgb(0x26, 0x25, 0x2B))),
                BorderBrush = Res("BorderBrush2", new SolidColorBrush(Color.FromRgb(0x33, 0x31, 0x38))),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            button.Click += (s, e) => Resize(delta);
            return button;
        }

        private void Resize(double delta)
        {
            if (TouchSettings.Locked) return;
            _scale = Math.Min(1.8, Math.Max(0.8, _scale + delta));
            if (_kind == PadKind.Number) TouchSettings.NumpadScale = _scale;
            else TouchSettings.KeyboardScale = _scale;

            // rebuild at the new size and keep the pad where it is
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
            var grid = new Grid { Width = 260 * _scale };
            for (var c = 0; c < 4; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (var r = 0; r < 4; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(64 * _scale) });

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
                    var key = KeyButton(label, label == "✓");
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
            var rows = new[]
            {
                new[] { "ض", "ص", "ث", "ق", "ف", "غ", "ع", "ه", "خ", "ح", "ج" },
                new[] { "ش", "س", "ي", "ب", "ل", "ا", "ت", "ن", "م", "ك", "ط" },
                new[] { "ئ", "ء", "ؤ", "ر", "لا", "ى", "ة", "و", "ز", "ظ", "د" },
                new[] { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0", "⌫" }
            };

            var outer = new StackPanel();
            foreach (var row in rows)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var label in row)
                {
                    var key = KeyButton(label, false);
                    key.Width = 46 * _scale;
                    key.Height = 52 * _scale;
                    line.Children.Add(key);
                }
                outer.Children.Add(line);
            }

            var bottom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var space = KeyButton("مسافة", false);
            space.Width = 300 * _scale;
            space.Height = 48 * _scale;
            bottom.Children.Add(space);
            var enter = KeyButton("✓", true);
            enter.Width = 96 * _scale;
            enter.Height = 48 * _scale;
            enter.Margin = new Thickness(6, 0, 0, 0);
            bottom.Children.Add(enter);
            outer.Children.Add(bottom);
            return outer;
        }

        private Button KeyButton(string label, bool primary)
        {
            var button = new Button
            {
                Content = label,
                FontSize = 20 * _scale,
                Margin = new Thickness(3),
                Cursor = Cursors.Hand,
                Foreground = primary
                    ? Res("InkBrush", new SolidColorBrush(Color.FromRgb(0x1B, 0x1A, 0x1F)))
                    : Res("TextBrush", new SolidColorBrush(Color.FromRgb(0x2A, 0x28, 0x24))),
                Style = Application.Current.TryFindResource(primary ? "PrimaryButton" : "GhostButton") as Style
            };
            button.Click += (s, e) => Press(label);
            return button;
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
                if (parts.Length == 2 &&
                    double.TryParse(parts[0], out left) && double.TryParse(parts[1], out top))
                {
                    Left = Math.Max(screen.Left, Math.Min(left, screen.Right - 120));
                    Top = Math.Max(screen.Top, Math.Min(top, screen.Bottom - 80));
                    return;
                }
            }

            var width = _kind == PadKind.Number ? 300 : 560;
            var height = _kind == PadKind.Number ? 300 : 260;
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
