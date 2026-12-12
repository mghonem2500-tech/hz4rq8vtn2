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
        public const double DotWidth58mm = 384;

        /// <summary>The paper the shop prints on, in printer dots. 80mm is the default.</summary>
        public static double ConfiguredDotWidth
        {
            get { return SettingsRepo.Get("receipt_paper_width", "80") == "58" ? DotWidth58mm : DotWidth80mm; }
        }
        private const double SideMargin = 26;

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
            return RenderElement(Build(model, dotWidth), dotWidth);
        }

        public static BitmapSource RenderProbe(double dotWidth = DotWidth80mm)
        {
            return RenderElement(BuildProbe(dotWidth), dotWidth);
        }

        private static BitmapSource RenderElement(FrameworkElement visual, double dotWidth)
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

        // ---------------------------------------------------------------- receipt

        /// <summary>The receipt font size the shop chose, as a factor. 1.0 is the designed size.</summary>
        public static double FontScale
        {
            get
            {
                var percent = SettingsRepo.GetInt("receipt_font_scale", 100);
                if (percent < 60) percent = 60;
                if (percent > 160) percent = 160;
                return percent / 100.0;
            }
        }

        private static bool VendorLineOn
        {
            get { return SettingsRepo.Get("receipt_vendor_line_show", "0") == "1"; }
        }

        private static string VendorLineText
        {
            get
            {
                var text = SettingsRepo.Get("receipt_vendor_line_text", "CafeCashier");
                return text == null ? "" : text.Trim();
            }
        }

        private static bool ShowLogo
        {
            get { return SettingsRepo.Get("receipt_show_logo", "1") == "1"; }
        }

        public static FrameworkElement Build(ReceiptModel model, double dotWidth)
        {
            var contentWidth = dotWidth - (SideMargin * 2);
            var root = new StackPanel
            {
                Width = dotWidth,
                Background = Brushes.White,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(SideMargin, 20, SideMargin, 26)
            };

            if (ShowLogo)
            {
                var logo = Brand.ShopLogo();
                if (logo != null)
                {
                    var image = new Image
                    {
                        Source = logo,
                        Width = Math.Min(contentWidth * 0.42, 220),
                        Stretch = Stretch.Uniform,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    root.Children.Add(image);
                }
            }

            root.Children.Add(Text(model.BusinessName, 40, FontWeights.Bold, TextAlignment.Center, 0));
            root.Children.Add(Text(string.IsNullOrWhiteSpace(model.Title) ? "فاتورة بيع" : model.Title, 24, FontWeights.Normal, TextAlignment.Center, 2));
            root.Children.Add(Rule(contentWidth, false, 10));

            // header: one label per line, so nothing can collide
            root.Children.Add(InfoLine("رقم الفاتورة: " + Safe(model.InvoiceNo)));
            root.Children.Add(InfoLine("التاريخ: " + model.ClosedAt.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)));
            root.Children.Add(InfoLine("الوقت: " + model.ClosedAt.ToString("HH:mm", CultureInfo.InvariantCulture)));
            root.Children.Add(InfoLine("الكاشير: " + Safe(model.Cashier)));
            root.Children.Add(InfoLine(TableLine(model.TableName)));
            if (!string.IsNullOrWhiteSpace(model.CustomerName))
                root.Children.Add(InfoLine("العميل: " + model.CustomerName));

            root.Children.Add(Rule(contentWidth, true, 10));

            // A shift-close slip is a list of totals, not items: no quantity or price columns.
            if (model.SummaryOnly)
            {
                foreach (var line in model.Lines)
                {
                    var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Width = contentWidth };
                    AddColumns(row, 2.0, 1.0, 0.0001, 0.0001);
                    row.Children.Add(Cell(line.Name ?? "", 0, 23, FontWeights.Normal, TextAlignment.Right));
                    row.Children.Add(Cell(Money.Format(line.Total), 1, 23, FontWeights.SemiBold, TextAlignment.Left));
                    root.Children.Add(row);
                }

                root.Children.Add(Rule(contentWidth, false, 8));
                root.Children.Add(Text(string.IsNullOrWhiteSpace(model.FooterMessage) ? "وردية مغلقة" : model.FooterMessage,
                    22, FontWeights.Normal, TextAlignment.Center, 4));
                if (VendorLineOn && VendorLineText.Length > 0)
                    root.Children.Add(Text(VendorLineText, 18, FontWeights.Normal, TextAlignment.Center, 2));
                return root;
            }

            // items
            var header = new Grid { Margin = new Thickness(0, 2, 0, 4), Width = contentWidth };
            AddColumns(header, 3.0, 1.0, 1.4, 1.6);
            header.Children.Add(Cell("الصنف", 0, 22, FontWeights.Bold, TextAlignment.Right));
            header.Children.Add(Cell("الكمية", 1, 22, FontWeights.Bold, TextAlignment.Center));
            header.Children.Add(Cell("السعر", 2, 22, FontWeights.Bold, TextAlignment.Center));
            header.Children.Add(Cell("الإجمالي", 3, 22, FontWeights.Bold, TextAlignment.Left));
            root.Children.Add(header);

            foreach (var line in model.Lines)
            {
                var name = line.Name ?? "";
                var nameSize = name.Length > 22 ? 19 : (name.Length > 16 ? 21 : 24);

                var row = new Grid { Margin = new Thickness(0, 3, 0, 3), Width = contentWidth };
                AddColumns(row, 3.0, 1.0, 1.4, 1.6);
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var nameCell = Cell(name, 0, nameSize, FontWeights.Normal, TextAlignment.Right);
                ((TextBlock)nameCell).TextWrapping = TextWrapping.Wrap;
                row.Children.Add(nameCell);
                row.Children.Add(Cell(Money.Qty(line.Quantity), 1, 24, FontWeights.Normal, TextAlignment.Center));
                row.Children.Add(Cell(Money.Format(line.Price), 2, 24, FontWeights.Normal, TextAlignment.Center));
                row.Children.Add(Cell(Money.Format(line.Total), 3, 24, FontWeights.Normal, TextAlignment.Left));
                root.Children.Add(row);

                if (!string.IsNullOrWhiteSpace(line.Notes))
                {
                    // the note rides in the item-name column of the same row grid, so it can only
                    // land under the item it belongs to and cannot shift the price columns
                    var noteCell = (TextBlock)Cell("• " + line.Notes, 0, 20, FontWeights.Normal, TextAlignment.Right);
                    Grid.SetRow(noteCell, 1);
                    noteCell.TextWrapping = TextWrapping.Wrap;
                    noteCell.Margin = new Thickness(0, 1, 6, 0);
                    row.Children.Add(noteCell);
                }
            }

            root.Children.Add(Rule(contentWidth, true, 10));

            root.Children.Add(MoneyRow("المجموع", Money.Format(model.Subtotal), contentWidth, 24, FontWeights.Normal));
            if (model.Discount > 0)
                root.Children.Add(MoneyRow("خصم", Money.Format(model.Discount), contentWidth, 24, FontWeights.Normal));
            if (model.Tax > 0)
            {
                var taxLabel = model.TaxRate > 0m
                    ? "ضريبة " + model.TaxRate.ToString("0.##", CultureInfo.InvariantCulture) + "%"
                    : "ضريبة";
                root.Children.Add(MoneyRow(taxLabel, Money.Format(model.Tax), contentWidth, 24, FontWeights.Normal));
            }

            // total band: label above, amount below, so they can never overlap
            var band = new Border
            {
                Background = Brushes.Black,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 8, 0, 8),
                Width = contentWidth
            };
            var bandStack = new StackPanel();
            bandStack.Children.Add(new TextBlock
            {
                Text = "الإجمالي",
                FontFamily = AppFont,
                FontSize = 24 * FontScale,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                FlowDirection = FlowDirection.RightToLeft
            });
            bandStack.Children.Add(new TextBlock
            {
                Text = Money.Format(model.Total) + " " + Money.Currency,
                FontFamily = AppFont,
                FontSize = 34 * FontScale,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(0, 2, 0, 0)
            });
            band.Child = bandStack;
            root.Children.Add(band);

            if (model.PaidEarlier > 0m)
            {
                root.Children.Add(MoneyRow("مدفوع مقدمًا", Money.Format(model.PaidEarlier), contentWidth, 22, FontWeights.Normal));
                root.Children.Add(MoneyRow("المطلوب الآن", Money.Format(model.Total - model.PaidEarlier), contentWidth, 24, FontWeights.Bold));
            }
            root.Children.Add(MoneyRow("طريقة الدفع", PaymentLabel(model.PaymentMethod), contentWidth, 24, FontWeights.Normal));
            if (model.Parts != null && model.Parts.Count > 1)
            {
                foreach (var part in model.Parts)
                    root.Children.Add(MoneyRow(PaymentLabel(part.Method), Money.Format(part.Amount), contentWidth, 22, FontWeights.Normal));
            }
            root.Children.Add(Rule(contentWidth, false, 8));

            root.Children.Add(Text(string.IsNullOrWhiteSpace(model.FooterMessage) ? "شكراً لزيارتكم" : model.FooterMessage,
                22, FontWeights.Normal, TextAlignment.Center, 4));
            if (VendorLineOn && VendorLineText.Length > 0)
                root.Children.Add(Text(VendorLineText, 18, FontWeights.Normal, TextAlignment.Center, 2));

            return root;
        }

        public static string PaymentLabel(string method)
        {
            if (string.Equals(method, "transfer", StringComparison.OrdinalIgnoreCase)) return "تحويل";
            if (string.Equals(method, "mixed", StringComparison.OrdinalIgnoreCase)) return "تقسيم";
            return "كاش";
        }

        // ---------------------------------------------------------------- probe

        /// <summary>Renders the three candidate money-row layouts side by side for a visual check.</summary>
        public static FrameworkElement BuildProbe(double dotWidth)
        {
            var contentWidth = dotWidth - (SideMargin * 2);
            var root = new StackPanel
            {
                Width = dotWidth,
                Background = Brushes.White,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Thickness(SideMargin, 20, SideMargin, 20)
            };

            root.Children.Add(Text("probe A: star+auto, both TextAlignment.Right", 18, FontWeights.Normal, TextAlignment.Center, 6));
            root.Children.Add(ProbeRow("المجموع", "1234.00", contentWidth, 0));
            root.Children.Add(Text("probe B: star+auto, label Right, value Left", 18, FontWeights.Normal, TextAlignment.Center, 10));
            root.Children.Add(ProbeRow("المجموع", "1234.00", contentWidth, 1));
            root.Children.Add(Text("probe C: LTR row, value left / label right", 18, FontWeights.Normal, TextAlignment.Center, 10));
            root.Children.Add(ProbeRow("المجموع", "1234.00", contentWidth, 2));
            root.Children.Add(Text("probe D: DockPanel, label docked right", 18, FontWeights.Normal, TextAlignment.Center, 10));
            root.Children.Add(ProbeRow("المجموع", "1234.00", contentWidth, 3));
            return root;
        }

        private static FrameworkElement ProbeRow(string label, string value, double width, int variant)
        {
            var host = new Border
            {
                Width = width,
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 3, 0, 3)
            };
            host.Child = MoneyRowCore(label, value, 26, FontWeights.Normal, variant);
            return host;
        }

        // ---------------------------------------------------------------- rows

        private static FrameworkElement MoneyRow(string label, string value, double width, double size, FontWeight weight)
        {
            var host = new Border { Width = width, Margin = new Thickness(0, 3, 0, 3) };
            host.Child = MoneyRowCore(label, value, size, weight, 2);
            return host;
        }

        private static FrameworkElement MoneyRowCore(string label, string value, double size, FontWeight weight, int variant)
        {
            if (variant == 3)
            {
                var dock = new DockPanel { LastChildFill = false };
                var valueText = MakeText(value, size, weight, TextAlignment.Left);
                DockPanel.SetDock(valueText, Dock.Right);
                dock.Children.Add(valueText);
                var labelText = MakeText(label, size, weight, TextAlignment.Right);
                DockPanel.SetDock(labelText, Dock.Left);
                dock.Children.Add(labelText);
                return dock;
            }

            var grid = new Grid();
            if (variant == 2) grid.FlowDirection = FlowDirection.LeftToRight;

            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var labelAlignment = TextAlignment.Right;
            var valueAlignment = variant == 1 ? TextAlignment.Left : TextAlignment.Right;

            var left = MakeText(label, size, weight, labelAlignment);
            var right = MakeText(value, size, weight, valueAlignment);

            if (variant == 2)
            {
                // left-to-right container: the amount goes in the first column, the label in the second
                Grid.SetColumn(right, 0);
                Grid.SetColumn(left, 1);
                grid.Children.Add(right);
                grid.Children.Add(left);
            }
            else
            {
                Grid.SetColumn(left, 0);
                Grid.SetColumn(right, 1);
                grid.Children.Add(left);
                grid.Children.Add(right);
            }
            return grid;
        }

        private static FrameworkElement InfoLine(string text)
        {
            var block = MakeText(text, 22 * FontScale, FontWeights.Normal, TextAlignment.Right);
            block.Margin = new Thickness(0, 2, 0, 2);
            return block;
        }

        private static TextBlock MakeText(string value, double size, FontWeight weight, TextAlignment align)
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
                FlowDirection = FlowDirection.RightToLeft
            };
        }

        private static string TableLine(string tableName)
        {
            var name = Safe(tableName);
            if (name.StartsWith("ترابيزة") || name.StartsWith("تربيزة") || name.StartsWith("تربيزه")) return name;
            return "الترابيزة: " + name;
        }

        private static string Safe(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? "-" : value;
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
            var block = MakeText(value, size * FontScale, weight, align);
            block.Margin = new Thickness(0, topMargin, 0, 0);
            return block;
        }

        private static UIElement Cell(string value, int column, double size, FontWeight weight, TextAlignment align)
        {
            var tb = MakeText(value, size * FontScale, weight, align);
            Grid.SetColumn(tb, column);
            return tb;
        }

        private static FrameworkElement Rule(double width, bool dashed, double margin)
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
    }
}
