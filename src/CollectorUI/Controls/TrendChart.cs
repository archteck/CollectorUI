using System.Globalization;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace CollectorUI.Controls;

/// <summary>
/// Small line chart of line coverage over the last runs (0–100% scale, oldest on the left).
/// One series, so no legend: the last value is labelled and hovering a run shows its value.
/// </summary>
public class TrendChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<TrendChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(GridBrush));

    public static readonly StyledProperty<IBrush?> TextBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(TextBrush));

    public static readonly StyledProperty<IBrush?> SurfaceBrushProperty =
        AvaloniaProperty.Register<TrendChart, IBrush?>(nameof(SurfaceBrush));

    private const double LeftAxis = 34;
    private const double RightPad = 44;
    private const double VerticalPad = 8;
    private int? _hoverIndex;

    static TrendChart()
    {
        AffectsRender<TrendChart>(ValuesProperty, LineBrushProperty, GridBrushProperty, TextBrushProperty,
            SurfaceBrushProperty);
    }

    /// <summary>Line coverage per run as a rate (0..1), oldest first.</summary>
    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public IBrush? TextBrush
    {
        get => GetValue(TextBrushProperty);
        set => SetValue(TextBrushProperty, value);
    }

    public IBrush? SurfaceBrush
    {
        get => GetValue(SurfaceBrushProperty);
        set => SetValue(SurfaceBrushProperty, value);
    }

    private Rect PlotArea => new(LeftAxis, VerticalPad,
        Math.Max(0, Bounds.Width - LeftAxis - RightPad), Math.Max(0, Bounds.Height - 2 * VerticalPad));

    private Point PointFor(int index, int count, double rate)
    {
        var plot = PlotArea;
        var x = count == 1 ? plot.Left + plot.Width / 2 : plot.Left + plot.Width * index / (count - 1);
        var y = plot.Bottom - plot.Height * Math.Clamp(rate, 0, 1);
        return new Point(x, y);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var values = Values;
        if (values is null || values.Count == 0)
        {
            return;
        }

        var x = e.GetPosition(this).X;
        var nearest = Enumerable.Range(0, values.Count)
            .OrderBy(i => Math.Abs(PointFor(i, values.Count, values[i]).X - x))
            .First();
        if (nearest != _hoverIndex)
        {
            _hoverIndex = nearest;
            InvalidateVisual();
        }
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hoverIndex = null;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var values = Values;
        if (values is null || values.Count == 0 || Bounds.Width < LeftAxis + RightPad + 10)
        {
            return;
        }

        var plot = PlotArea;
        var text = TextBrush ?? Brushes.Gray;
        var gridPen = new Pen(GridBrush ?? Brushes.LightGray, 1);

        // Recessive grid at 0, 50 and 100%.
        foreach (var level in new[] { 0.0, 0.5, 1.0 })
        {
            var y = plot.Bottom - plot.Height * level;
            context.DrawLine(gridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawText(context, $"{level * 100:0}%", text, new Point(plot.Left - 6, y), alignRight: true);
        }

        var linePen = new Pen(LineBrush ?? Brushes.SteelBlue, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var points = values.Select((v, i) => PointFor(i, values.Count, v)).ToList();
        if (points.Count > 1)
        {
            var geometry = new StreamGeometry();
            using (var ctx = geometry.Open())
            {
                ctx.BeginFigure(points[0], false);
                foreach (var p in points.Skip(1))
                {
                    ctx.LineTo(p);
                }

                ctx.EndFigure(false);
            }

            context.DrawGeometry(null, linePen, geometry);
        }

        // Marker on the latest run, with a surface ring so it stands off the line.
        var ring = new Pen(SurfaceBrush ?? Brushes.White, 2);
        context.DrawEllipse(LineBrush ?? Brushes.SteelBlue, ring, points[^1], 5, 5);
        DrawText(context, $"{values[^1] * 100:0.0}%", text, new Point(points[^1].X + 8, points[^1].Y), alignRight: false);

        if (_hoverIndex is { } i && i < points.Count)
        {
            var p = points[i];
            context.DrawLine(gridPen, new Point(p.X, plot.Top), new Point(p.X, plot.Bottom));
            context.DrawEllipse(LineBrush ?? Brushes.SteelBlue, ring, p, 5, 5);
            if (i != points.Count - 1)
            {
                var label = $"Run {i + 1}: {values[i] * 100:0.0}%";
                DrawText(context, label, text, new Point(p.X + 8, Math.Max(plot.Top + 6, p.Y - 12)), alignRight: false);
            }
        }
    }

    private static void DrawText(DrawingContext context, string value, IBrush brush, Point anchor, bool alignRight)
    {
        var formatted = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Typeface.Default, 11, brush);
        var x = alignRight ? anchor.X - formatted.Width : anchor.X;
        context.DrawText(formatted, new Point(x, anchor.Y - formatted.Height / 2));
    }
}
