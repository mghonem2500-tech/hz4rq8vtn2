using System;
using System.Windows;
using System.Windows.Controls;

namespace CafeCashier.Services
{
    /// <summary>
    /// Lays its children out in as many equal columns as fit, and never wider than the space it is
    /// given. This is how a screen survives every window size and every display scaling without a
    /// fixed width anywhere: the columns are computed from the space, so no window can produce a
    /// horizontal scrollbar. Children keep their own height and sit at the top of their row.
    /// </summary>
    public class ResponsivePanel : Panel
    {
        public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
            "MinItemWidth", typeof(double), typeof(ResponsivePanel),
            new FrameworkPropertyMetadata(320.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public static readonly DependencyProperty GapProperty = DependencyProperty.Register(
            "Gap", typeof(double), typeof(ResponsivePanel),
            new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        public double MinItemWidth
        {
            get { return (double)GetValue(MinItemWidthProperty); }
            set { SetValue(MinItemWidthProperty, value); }
        }

        public double Gap
        {
            get { return (double)GetValue(GapProperty); }
            set { SetValue(GapProperty, value); }
        }

        private int ColumnsFor(double width)
        {
            var min = Math.Max(80.0, MinItemWidth);
            var gap = Math.Max(0.0, Gap);
            if (double.IsInfinity(width) || double.IsNaN(width) || width <= 0) return 1;
            var columns = (int)Math.Floor((width + gap) / (min + gap));
            return Math.Max(1, columns);
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            var gap = Math.Max(0.0, Gap);
            var width = double.IsInfinity(availableSize.Width) ? MinItemWidth : availableSize.Width;
            var columns = ColumnsFor(width);
            var itemWidth = Math.Max(0, (width - gap * (columns - 1)) / columns);

            double total = 0;
            double rowHeight = 0;
            var index = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child == null) continue;
                child.Measure(new Size(itemWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                index++;
                if (index % columns == 0)
                {
                    total += rowHeight + gap;
                    rowHeight = 0;
                }
            }
            if (index % columns != 0) total += rowHeight + gap;
            if (total > 0) total -= gap;
            return new Size(width, Math.Max(0, total));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var gap = Math.Max(0.0, Gap);
            var width = finalSize.Width;
            var columns = ColumnsFor(width);
            var itemWidth = Math.Max(0, (width - gap * (columns - 1)) / columns);

            // Right to left is the program's direction: the first child sits at the right edge.
            var rightToLeft = FlowDirection == FlowDirection.RightToLeft;
            var column = 0;
            double y = 0;
            double rowHeight = 0;
            foreach (UIElement child in InternalChildren)
            {
                if (child == null) continue;
                rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
                var x = rightToLeft
                    ? width - (column + 1) * itemWidth - column * gap
                    : column * itemWidth + column * gap;
                child.Arrange(new Rect(x, y, itemWidth, child.DesiredSize.Height));
                column++;
                if (column == columns)
                {
                    y += rowHeight + gap;
                    column = 0;
                    rowHeight = 0;
                }
            }
            return finalSize;
        }
    }
}
