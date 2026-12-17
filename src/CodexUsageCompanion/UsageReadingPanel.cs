using System.Windows;
using System.Windows.Controls;

namespace CodexUsageCompanion;

/// <summary>Fit whole readings in the fixed-height tray. Scale only if two rows still don't fit.</summary>
public sealed class UsageReadingPanel : Panel
{
    public static readonly DependencyProperty ViewportWidthProperty = DependencyProperty.Register(
        nameof(ViewportWidth), typeof(double), typeof(UsageReadingPanel),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public double ViewportWidth
    {
        get => (double)GetValue(ViewportWidthProperty);
        set => SetValue(ViewportWidthProperty, value);
    }

    private const double RowHeight = 22;
    private int _breakIndex;
    private double _gap;

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(double.PositiveInfinity, RowHeight);
        double contentWidth = 0;
        int count = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(size);
            if (child.Visibility == Visibility.Collapsed) continue;
            contentWidth += child.DesiredSize.Width;
            count++;
        }

        _breakIndex = InternalChildren.Count;
        if (count <= 1) return new Size(contentWidth, RowHeight);
        _gap = Math.Clamp(Math.Floor((ViewportWidth - contentWidth) / (count - 1)), 10, 24);
        double total = contentWidth + _gap * (count - 1);
        if (total <= ViewportWidth) return new Size(total, RowHeight);

        // Balance the two lines so a single trailing item never forces the entire strip to shrink.
        double first = 0;
        double best = total;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            UIElement child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed) continue;
            if (first > 0)
            {
                double width = Math.Max(first, total - first - _gap);
                if (width < best)
                {
                    _breakIndex = i;
                    best = width;
                }
                first += _gap;
            }
            first += child.DesiredSize.Width;
        }

        return new Size(best, _breakIndex < InternalChildren.Count ? RowHeight * 2 : RowHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            UIElement child = InternalChildren[i];
            if (child.Visibility == Visibility.Collapsed) continue;
            if (i == _breakIndex) x = 0;
            child.Arrange(new Rect(x, i < _breakIndex ? 0 : RowHeight, child.DesiredSize.Width, RowHeight));
            x += child.DesiredSize.Width + _gap;
        }
        return finalSize;
    }
}
