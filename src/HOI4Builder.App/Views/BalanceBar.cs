using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HOI4Builder.App.ViewModels;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.Views;

// A balance of power from -1 to 1: its ranges, where it starts, and in red what no range covers.
// Clicking a range selects it.
public sealed class BalanceBar : Control
{
    public static readonly StyledProperty<IReadOnlyList<BarSegment>?> SegmentsProperty =
        AvaloniaProperty.Register<BalanceBar, IReadOnlyList<BarSegment>?>(nameof(Segments));
    public static readonly StyledProperty<double?> StartProperty =
        AvaloniaProperty.Register<BalanceBar, double?>(nameof(Start));
    public static readonly StyledProperty<ICommand?> CommandProperty =
        AvaloniaProperty.Register<BalanceBar, ICommand?>(nameof(Command));

    private const double Top = 12, BarHeight = 30;

    private static readonly IBrush Left = Brush(0x3F, 0x78, 0xB8), LeftOdd = Brush(0x56, 0x8F, 0xCE);
    private static readonly IBrush Right = Brush(0xB8, 0x6A, 0x2C), RightOdd = Brush(0xD0, 0x82, 0x42);
    private static readonly IBrush Middle = Brush(0x78, 0x7C, 0x82);
    private static readonly IBrush Uncovered = new SolidColorBrush(Color.FromArgb(0x70, 0xE5, 0x53, 0x4B));
    private static readonly IPen Overlap = new Pen(Brush(0xE5, 0x53, 0x4B), 3);

    private static IBrush Brush(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));

    static BalanceBar()
    {
        AffectsRender<BalanceBar>(SegmentsProperty, StartProperty);
        HeightProperty.OverrideDefaultValue<BalanceBar>(Top + BarHeight + 18);
    }

    public IReadOnlyList<BarSegment>? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public double? Start { get => GetValue(StartProperty); set => SetValue(StartProperty, value); }
    public ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    // room at the ends for the numbers under them
    private const double Margins = 12;
    private double X(double value) => Margins + (Math.Clamp(value, -1, 1) + 1) / 2 * Math.Max(0, Bounds.Width - 2 * Margins);

    private BarSegment? At(Point p) => p.Y < Top || p.Y > Top + BarHeight ? null
        : Segments?.FirstOrDefault(s => p.X >= X(s.Min) && p.X < X(s.Max));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (At(e.GetPosition(this)) is { } segment)
            Command?.Execute(segment.Range);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var segment = At(e.GetPosition(this));
        ToolTip.SetTip(this, segment is null ? null : $"{segment.Name}: {ProjectBalances.Text(segment.Min)} to {ProjectBalances.Text(segment.Max)}");
        Cursor = segment is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
    }

    public override void Render(DrawingContext context)
    {
        var text = GetValue(TextBlock.ForegroundProperty) ?? Brushes.Gray;
        var line = new Pen(text);
        var segments = Segments ?? Array.Empty<BarSegment>();

        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.FillRectangle(Uncovered, new Rect(X(-1), Top, X(1) - X(-1), BarHeight));

        for (int i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            var rect = new Rect(X(s.Min), Top, Math.Max(1, X(s.Max) - X(s.Min)), BarHeight);
            var brush = s.Side == 0 ? Middle : s.Side < 0 ? (i % 2 == 0 ? Left : LeftOdd) : (i % 2 == 0 ? Right : RightOdd);
            context.FillRectangle(brush, rect);
            using (context.PushClip(rect.Deflate(new Thickness(3, 0))))
            {
                var name = Format(s.Name, 11, Brushes.White, Math.Max(1, rect.Width - 8));
                if (rect.Width > 34)
                    context.DrawText(name, new Point(rect.X + Math.Max(4, (rect.Width - name.Width) / 2), Top + (BarHeight - name.Height) / 2));
            }
        }

        foreach (var (a, b) in segments.Zip(segments.Skip(1)).Where(p => p.Second.Min < p.First.Max - ProjectBalances.Near))
            context.DrawLine(Overlap, new Point(X(b.Min), Top - 2), new Point(X(Math.Min(a.Max, b.Max)), Top - 2));

        foreach (var s in segments.Where(s => s.IsSelected))
            context.DrawRectangle(new Pen(text, 2), new Rect(X(s.Min), Top, X(s.Max) - X(s.Min), BarHeight));

        // the numbers under the limits, left to right, where there is room
        double free = double.MinValue;
        foreach (var value in segments.SelectMany(s => new[] { s.Min, s.Max }).Concat(new[] { -1.0, 1.0 }).Distinct().OrderBy(v => v))
        {
            var label = Format(ProjectBalances.Text(value), 10, text, 60);
            var x = X(value) - label.Width / 2;
            context.DrawLine(line, new Point(X(value), Top + BarHeight), new Point(X(value), Top + BarHeight + 3));
            if (x < free)
                continue;
            context.DrawText(label, new Point(x, Top + BarHeight + 3));
            free = x + label.Width + 3;
        }

        if (Start is { } start)
        {
            var x = X(start);
            var marker = new StreamGeometry();
            using (var g = marker.Open())
            {
                g.BeginFigure(new Point(x - 6, 1), true);
                g.LineTo(new Point(x + 6, 1));
                g.LineTo(new Point(x, Top - 1));
                g.EndFigure(true);
            }
            context.DrawGeometry(text, null, marker);
            context.DrawLine(new Pen(Brushes.White, 1.5), new Point(x, Top), new Point(x, Top + BarHeight));
        }
    }

    private static FormattedText Format(string text, double size, IBrush brush, double width) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush)
        {
            MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis,
        };
}
