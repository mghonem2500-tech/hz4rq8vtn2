using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CafeCashier.Data;

namespace CafeCashier.Services
{
    /// <summary>
    /// Builds the thermal receipt as a visual, then rasterises it at printer dot width.
    /// Printing graphics keeps Arabic shaping correct on any ESC/POS printer.
    /// </summary>
    public static class ReceiptRenderer
    {
        public const double DotWidth80mm = 576;

        private static FontFamily AppFont
        {
            get
            {
                var res = Application.Current != null ? Application.Current.TryFindResource("AppFont") : null;
                return res as FontFamily ?? new FontFamily("Segoe UI");
            }
        }

        public static BitmapSource Render(ReceiptModel model, double dotWidth = DotWidth80mm)
        {
            var visual = Build(model, dotWidth);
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

        public static FrameworkElement Build(ReceiptModel model, double dotWidth)
        {
            var root = new StackPanel
            {
                Width = dotWidth,
                Background = Brushes.White,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(26, 20, 26, 26)
            };

            root.Children.Add(Text(model.BusinessName, 40, FontWeights.Bold, TextAlignment.Center, 0));
            root.Children.Add(Text("فاتورة بيع", 24, FontWeights.Normal, TextAlignment.Center, 2));
            root.Children.Add(Separator(dotWidth - 52, false, 10));

            var info = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            AddInfo(info, 0, "رقم الفاتورة", model.InvoiceNo, 0);
            AddInfo(info, 1, "التاريخ", model.ClosedAt.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture), 0);
            AddInfo(info, 0, "الوقت", model.ClosedAt.ToString("hh:mm tt", CultureInfo.InvariantCulture), 1);
            AddInfo(info, 1, "الكاشير", string.IsNullOrWhiteSpace(model.Cashier) ? "-" : model.Cashier, 1);
            AddInfo(info, 0, "الترابيزة", model.TableName, 2);
            AddInfo(info, 1, "العميل", string.IsNullOrWhiteSpace(model.CustomerName) ? "-" : model.CustomerName, 2);
            root.Children.Add(info);

            root.Children.Add(Separator(dotWidth - 52, true, 10));

            var header = new Grid { Margin = new Thickness(0, 2, 0, 4) };
            AddColumns(header, 3.2, 1.0, 1.4, 1.6);
            header.Children.Add(Cell("الصنف", 0, 0, 22, FontWeights.Bold, TextAlignment.Right));
            header.Children.Add(Cell("الكمية", 1, 0, 22, FontWeights.Bold, TextAlignment.Center));
            header.Children.Add(Cell("السعر", 2, 0, 22, FontWeights.Bold, TextAlignment.Center));
            header.Children.Add(Cell("الإجمالي", 3, 0, 22, FontWeights.Bold, TextAlignment.Left));
            root.Children.Add(header);

            foreach (var line in model.Lines)
            {
                var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                AddColumns(row, 3.2, 1.0, 1.4, 1.6);
                row.Children.Add(Cell(line.Name, 0, 0, 24, FontWeights.Normal, TextAlignment.Right));
                row.Children.Add(Cell(Money.Qty(line.Quantity), 1, 0, 24, FontWeights.Normal, TextAlignment.Center));
                row.Children.Add(Cell(Money.Format(line.Price), 2, 0, 24, FontWeights.Normal, TextAlignment.Center));
                row.Children.Add(Cell(Money.Format(line.Total), 3, 0, 24, FontWeights.Normal, TextAlignment.Left));
                root.Children.Add(row);

                if (!string.IsNullOrWhiteSpace(line.Notes))
                {
                    var notes = Text("• " + line.Notes, 20, FontWeights.Normal, TextAlignment.Right, 0);
                    notes.Margin = new Thickness(0, 0, 6, 4);
                    notes.Foreground = Brushes.Black;
                    root.Children.Add(notes);
                }
            }

            root.Children.Add(Separator(dotWidth - 52, true, 10));

            root.Children.Add(TotalRow("المجموع", Money.Format(model.Subtotal), false));
            if (model.Discount > 0)
                root.Children.Add(TotalRow("الخصم", "-" + Money.Format(model.Discount), false));

            var totalBand = new Border
            {
                Background = Brushes.Black,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 6, 0, 6)
            };
            var totalGrid = new Grid();
            totalGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            totalGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            totalGrid.Children.Add(Cell("الإجمالي", 0, 0, 30, FontWeights.Bold, TextAlignment.Right, Brushes.White));
            totalGrid.Children.Add(Cell(Money.Format(model.Total) + " " + Money.Currency, 1, 0, 30, FontWeights.Bold, TextAlignment.Right, Brushes.White));
            totalBand.Child = totalGrid;
            root.Children.Add(totalBand);

            root.Children.Add(TotalRow("طريقة الدفع", PaymentLabel(model.PaymentMethod), false));
            root.Children.Add(Separator(dotWidth - 52, false, 8));

            root.Children.Add(Text(string.IsNullOrWhiteSpace(model.FooterMessage) ? "شكراً لزيارتكم" : model.FooterMessage,
                22, FontWeights.Normal, TextAlignment.Center, 4));
            root.Children.Add(Text("CafeCashier", 18, FontWeights.Normal, TextAlignment.Center, 2));

            return root;
        }

        public static string PaymentLabel(string method)
        {
            return string.Equals(method, "transfer", StringComparison.OrdinalIgnoreCase) ? "تحويل" : "كاش";
        }

        private static void AddColumns(Grid grid, double a, double b, double c, double d)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(a, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(b, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(c, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(d, GridUnitType.Star) });
        }

        private static TextBlock Text(string value, double size, FontWeight weight, TextAlignment align, double topMargin)
        {
            return new TextBlock
            {
                Text = value ?? "",
                FontFamily = AppFont,
                FontSize = size,
                FontWeight = weight,
                Foreground = Brushes.Black,
                TextAlignment = align,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, topMargin, 0, 0),
                FlowDirection = FlowDirection.RightToLeft
            };
        }

        private static UIElement Cell(string value, int column, int row, double size, FontWeight weight, TextAlignment align, Brush brush = null)
        {
            var tb = Text(value, size, weight, align, 0);
            tb.Foreground = brush ?? Brushes.Black;
            Grid.SetColumn(tb, column);
            Grid.SetRow(tb, row);
            return tb;
        }

        private static void AddInfo(Grid grid, int column, string label, string value, int row)
        {
            if (grid.RowDefinitions.Count <= row)
            {
                while (grid.RowDefinitions.Count <= row)
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var panel = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var l = Text(label + ": ", 22, FontWeights.Normal, TextAlignment.Right, 0);
            l.Foreground = Brushes.DimGray;
            var v = Text(string.IsNullOrWhiteSpace(value) ? "-" : value, 22, FontWeights.SemiBold, TextAlignment.Right, 0);
            panel.Children.Add(l);
            panel.Children.Add(v);
            Grid.SetColumn(panel, column);
            Grid.SetRow(panel, row);
            grid.Children.Add(panel);
        }

        private static FrameworkElement Separator(double width, bool dashed, double margin)
        {
            if (dashed)
            {
                return new Line
                {
                    X1 = 0,
                    X2 = width,
                    Stroke = Brushes.Black,
                    StrokeThickness = 1.4,
                    StrokeDashArray = new DoubleCollection { 4, 3 },
                    Margin = new Thickness(0, margin, 0, margin),
                    HorizontalAlignment = HorizontalAlignment.Right
                };
            }
            return new Border
            {
                Height = 1.6,
                Background = Brushes.Black,
                Margin = new Thickness(0, margin, 0, margin)
            };
        }

        private static FrameworkElement TotalRow(string label, string value, bool bold)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var weight = bold ? FontWeights.Bold : FontWeights.Normal;
            grid.Children.Add(Cell(label, 0, 0, 24, weight, TextAlignment.Right));
            grid.Children.Add(Cell(value, 1, 0, 24, weight, TextAlignment.Right));
            return grid;
        }
    }
}
