using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// The phone's order leaving paper at the shop. The desktop machine draws the kitchen ticket and
    /// sends it down the same printer path the receipts already use, on its own, with nothing clicked
    /// on the desktop. If no printer is configured nothing happens and the order still reaches the board.
    /// </summary>
    public static class KitchenPrint
    {
        public static bool Enabled { get { return SettingsRepo.GetInt("kitchen_print", 1) == 1; } }

        public static string PrinterName
        {
            get
            {
                var name = SettingsRepo.Get("printer_name", "");
                if (string.IsNullOrWhiteSpace(name)) name = EscPosPrinter.DefaultPrinter();
                return name == null ? "" : name.Trim();
            }
        }

        /// <summary>Prints the lines the kitchen has not picked up yet for one table; returns how many went.</summary>
        public static int SendTable(string tableId)
        {
            if (string.IsNullOrEmpty(tableId)) return 0;
            var lines = new List<KitchenLine>();
            var tableName = "";
            foreach (var line in KitchenRepo.Open())
            {
                if (line.TableId != tableId) continue;
                if (!string.IsNullOrEmpty(line.State) && line.State != "new") continue;
                if (string.IsNullOrEmpty(tableName)) tableName = line.TableName;
                lines.Add(line);
            }
            if (lines.Count == 0) return 0;
            Print(tableName, lines);
            return lines.Count;
        }

        /// <summary>Draws and prints on the UI thread, off the network thread that asked for it.</summary>
        public static void Print(string tableName, IList<KitchenLine> lines)
        {
            if (!Enabled || lines == null || lines.Count == 0) return;
            var printer = PrinterName;
            if (printer.Length == 0) return;
            var app = Application.Current;
            if (app == null) return;
            app.Dispatcher.BeginInvoke(new Action(delegate
            {
                try { EscPosPrinter.PrintBitmap(printer, Build(tableName, lines)); }
                catch { }
            }));
        }

        /// <summary>The ticket as a picture, so the paper can be looked at without a printer.</summary>
        public static BitmapSource Preview(string tableName, IList<KitchenLine> lines)
        {
            return Build(tableName, lines);
        }

        private static BitmapSource Build(string tableName, IList<KitchenLine> lines)
        {
            var dotWidth = ReceiptRenderer.ConfiguredDotWidth;
            var font = new FontFamily("Segoe UI");
            var root = new StackPanel
            {
                Width = dotWidth,
                Background = Brushes.White,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(18, 20, 18, 26)
            };
            root.Children.Add(new TextBlock
            {
                Text = "طلبية مطبخ",
                FontFamily = font,
                FontSize = 24,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            root.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(tableName) ? "بدون ترابيزة" : tableName,
                FontFamily = font,
                FontSize = 32,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 2)
            });
            root.Children.Add(new TextBlock
            {
                Text = DateTime.Now.ToString("HH:mm"),
                FontFamily = font,
                FontSize = 18,
                Foreground = Brushes.DimGray,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            root.Children.Add(new Border { Height = 2, Background = Brushes.Black, Margin = new Thickness(0, 12, 0, 12) });
            foreach (var line in lines)
            {
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(62) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var qty = new TextBlock
                {
                    Text = "×" + Qty(line.Quantity),
                    FontFamily = font,
                    FontSize = 26,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Top
                };
                var name = new TextBlock
                {
                    Text = line.ItemName,
                    FontFamily = font,
                    FontSize = 24,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                };
                Grid.SetColumn(qty, 0);
                Grid.SetColumn(name, 1);
                row.Children.Add(qty);
                row.Children.Add(name);
                root.Children.Add(row);
                if (!string.IsNullOrWhiteSpace(line.Notes))
                {
                    root.Children.Add(new TextBlock
                    {
                        Text = line.Notes,
                        FontFamily = font,
                        FontSize = 20,
                        Foreground = Brushes.DimGray,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, -4, 62, 10)
                    });
                }
            }
            root.Children.Add(new Border { Height = 2, Background = Brushes.Black, Margin = new Thickness(0, 4, 0, 10) });
            root.Children.Add(new TextBlock
            {
                Text = "من الموبايل",
                FontFamily = font,
                FontSize = 16,
                Foreground = Brushes.Gray,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            return Rasterise(root, dotWidth);
        }

        private static string Qty(decimal q)
        {
            return q == Math.Floor(q) ? ((int)q).ToString() : q.ToString("0.##");
        }

        private static BitmapSource Rasterise(FrameworkElement visual, double dotWidth)
        {
            visual.Measure(new Size(dotWidth, double.PositiveInfinity));
            var height = Math.Ceiling(visual.DesiredSize.Height);
            if (height < 1) height = 1;
            visual.Arrange(new Rect(0, 0, dotWidth, height));
            visual.UpdateLayout();

            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(dotWidth), (int)height, 96, 96, PixelFormats.Pbgra32);
            var background = new DrawingVisual();
            using (var dc = background.RenderOpen())
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, dotWidth, height));
            bitmap.Render(background);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
