using System;
using System.Windows;
using System.Collections.Generic;
using System.Windows.Controls;

namespace CafeCashier.Services
{
    /// <summary>
    /// Lays its children out in as many equal columns as fit, and never wider than the space it is
    /// given. This is how a screen survives every window size and every display scaling without a
    /// fixed width anywhere: the columns are computed from the space, so no window can produce a
    /// horizontal scrollbar. Every child in a row takes that row's height, so rows end flush.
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

            // WPF already mirrors a panel's arrange coordinates when its FlowDirection is right to
            // left, so x counts from the start edge: the first child lands at the right edge in this
            // program. Flipping it again here put the first card at the left.
            // every card in a row takes the row's height, so a row never ends on a ragged edge;
            // each card's own content still starts at its top
            var children = new List<UIElement>();
            foreach (UIElement child in InternalChildren) if (child != null) children.Add(child);

            var rowHeights = new List<double>();
            for (int start = 0; start < children.Count; start += columns)
            {
                double tallest = 0;
                for (int i = start; i < Math.Min(start + columns, children.Count); i++)
                    tallest = Math.Max(tallest, children[i].DesiredSize.Height);
                rowHeights.Add(tallest);
            }

            var row = 0;
            var column = 0;
            double y = 0;
            foreach (var child in children)
            {
                var rowHeight = rowHeights[row];
                var x = column * itemWidth + column * gap;
                child.Arrange(new Rect(x, y, itemWidth, rowHeight));
                column++;
                if (column == columns)
                {
                    y += rowHeight + gap;
                    column = 0;
                    row++;
                }
            }
            return finalSize;
        }
    }
}
