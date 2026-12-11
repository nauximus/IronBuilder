using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.Views;

// A folder of the research screen: the game's technologies in grey, the project's in blue. Clicking
// one picks it, dragging moves one of the project's.
public sealed class TechTreeCanvas : Control
{
    public static readonly StyledProperty<TechLayout?> LayoutProperty = AvaloniaProperty.Register<TechTreeCanvas, TechLayout?>(nameof(Layout));
    public static readonly StyledProperty<string?> SelectedProperty = AvaloniaProperty.Register<TechTreeCanvas, string?>(nameof(Selected));
    public static readonly StyledProperty<ICommand?> CommandProperty = AvaloniaProperty.Register<TechTreeCanvas, ICommand?>(nameof(Command));

    private const double NodeWidth = 80, NodeHeight = 40, Edge = 20;

    private static readonly IBrush Back = B("#14181f"), Own = B("#24507f"), Changed = B("#3d4a2c"), Game = B("#262c35"), Dim = B("#aeb6c2");
    private static readonly IPen OwnBorder = new Pen(B("#6d9fdf"), 1.5), ChangedBorder = new Pen(B("#93b15c"), 1.5), GameBorder = new Pen(B("#48515f"));
    private static readonly IPen Line = new Pen(B("#56606f"), 1.5), OwnLine = new Pen(B("#6d9fdf"), 2), ExclusiveLine = new Pen(B("#d9534f"), 2, DashStyle.Dash);
    private static readonly IPen SelectedBorder = new Pen(B("#ffd36b"), 3);

    private static IBrush B(string color) => new SolidColorBrush(Color.Parse(color));

    private double _scale = 1.15;
    private double _left, _top;
    private Dictionary<string, TechNode> _nodes = new();
    private readonly Dictionary<string, FormattedText> _texts = new();
    private TechNode? _drag;
    private Point _dragFrom, _dragAt;
    private bool _moved;

    static TechTreeCanvas()
    {
        AffectsRender<TechTreeCanvas>(LayoutProperty, SelectedProperty);
        AffectsMeasure<TechTreeCanvas>(LayoutProperty);
    }

    public TechLayout? Layout { get => GetValue(LayoutProperty); set => SetValue(LayoutProperty, value); }
    public string? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public ICommand? Command { get => GetValue(CommandProperty); set => SetValue(CommandProperty, value); }

    // the name shown for a technology
    public Func<Technology, string>? NameOf { get; set; }

    // a technology was dragged to a point of the research screen
    public event Action<string, double, double>? Moved;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LayoutProperty)
        {
            _nodes = Layout?.Nodes.ToDictionary(n => n.Tech.Id) ?? new();
            _texts.Clear();
            _drag = null;
            var nodes = _nodes.Values;
            _left = nodes.Count == 0 ? 0 : nodes.Min(n => n.X);
            _top = nodes.Count == 0 ? 0 : nodes.Min(n => n.Y);
        }
        if (change.Property == SelectedProperty || change.Property == LayoutProperty)
            Avalonia.Threading.Dispatcher.UIThread.Post(ShowSelected, Avalonia.Threading.DispatcherPriority.Background);
    }

    private string? _shown;

    private void ShowSelected()
    {
        if (Selected == _shown || Selected is null || !_nodes.TryGetValue(Selected, out var node) || Bounds.Width < 1)
            return;
        _shown = Selected;
        this.BringIntoView(RectOf(node).Inflate(40));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_nodes.Count == 0)
            return new Size(0, 0);
        return new Size((_nodes.Values.Max(n => n.X) - _left) * _scale + NodeWidth + 2 * Edge + 100,
            (_nodes.Values.Max(n => n.Y) - _top) * _scale + NodeHeight + 2 * Edge + 100);
    }

    private Rect RectOf(TechNode n)
    {
        var at = _drag == n && _moved ? (Vector)(_dragAt - _dragFrom) : default;
        return new Rect(Edge + (n.X - _left) * _scale + at.X, Edge + (n.Y - _top) * _scale + at.Y, NodeWidth, NodeHeight);
    }

    // the project's are drawn last, so they are found first
    private TechNode? At(Point p) => _nodes.Values.OrderByDescending(n => n.IsProject).FirstOrDefault(n => RectOf(n).Contains(p));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var p = e.GetPosition(this);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var node = At(p);
        _shown = node?.Tech.Id;   // it is in view already
        Command?.Execute(node?.Tech.Id);
        if (node is null || !node.IsProject)
            return;
        _drag = _nodes.GetValueOrDefault(node.Tech.Id);
        (_dragFrom, _dragAt, _moved) = (p, p, false);
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag != null)
        {
            _dragAt = p;
            _moved |= Math.Abs(p.X - _dragFrom.X) + Math.Abs(p.Y - _dragFrom.Y) > 6;
            InvalidateVisual();
            return;
        }
        var node = At(p);
        ToolTip.SetTip(this, node is null ? null : $"{NameOf?.Invoke(node.Tech)}\n{node.Tech.Id}");
        Cursor = node is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var node = _drag;
        _drag = null;
        // letting go of the pointer ends the drag too
        e.Pointer.Capture(null);
        if (node is null)
            return;
        InvalidateVisual();
        if (_moved)
            Moved?.Invoke(node.Tech.Id, node.X + (_dragAt.X - _dragFrom.X) / _scale, node.Y + (_dragAt.Y - _dragFrom.Y) / _scale);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & KeyModifiers.Control) == 0)
        {
            base.OnPointerWheelChanged(e);
            return;
        }
        _scale = Math.Clamp(_scale * (e.Delta.Y > 0 ? 1.15 : 1 / 1.15), 0.5, 2.5);
        InvalidateMeasure();
        InvalidateVisual();
        e.Handled = true;
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Back, new Rect(Bounds.Size));
        var drawn = _nodes.Values.OrderBy(n => n.IsProject).ToList();

        foreach (var node in drawn)
        {
            foreach (var path in node.Tech.Paths)
                if (_nodes.TryGetValue(path.Id, out var to))
                    DrawPath(context, node, to);
            foreach (var id in node.Tech.Exclusives)
                if (_nodes.TryGetValue(id, out var other))
                    context.DrawLine(ExclusiveLine, RectOf(node).Center, RectOf(other).Center);
        }

        foreach (var node in drawn)
        {
            var rect = RectOf(node);
            var (fill, border) = !node.IsProject ? (Game, GameBorder) : node.Tech.IsGame ? (Changed, ChangedBorder) : (Own, OwnBorder);
            context.DrawRectangle(fill, node.Tech.Id == Selected ? SelectedBorder : border, rect, 3, 3);
            var text = TextOf(node);
            using (context.PushClip(rect.Deflate(2)))
                context.DrawText(text, new Point(rect.X + 3, rect.Y + Math.Max(2, (rect.Height - text.Height) / 2)));
        }
    }

    private FormattedText TextOf(TechNode node)
    {
        if (_texts.TryGetValue(node.Tech.Id, out var text))
            return text;
        return _texts[node.Tech.Id] = new FormattedText(NameOf?.Invoke(node.Tech) ?? node.Tech.Id, CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, Typeface.Default, 10, node.IsProject ? Brushes.White : Dim)
        {
            MaxTextWidth = NodeWidth - 6, MaxTextHeight = NodeHeight - 2, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
        };
    }

    // from the side that faces the other, with an elbow in between
    private void DrawPath(DrawingContext context, TechNode from, TechNode to)
    {
        var pen = from.IsProject && !from.Tech.IsGame || to.IsProject && !to.Tech.IsGame ? OwnLine : Line;
        Rect a = RectOf(from), b = RectOf(to);
        if (from.Tree?.Sideways == true)
        {
            var (start, end) = b.X >= a.X ? (a.Right, b.X) : (a.X, b.Right);
            var middle = (start + end) / 2;
            context.DrawLine(pen, new Point(start, a.Center.Y), new Point(middle, a.Center.Y));
            context.DrawLine(pen, new Point(middle, a.Center.Y), new Point(middle, b.Center.Y));
            context.DrawLine(pen, new Point(middle, b.Center.Y), new Point(end, b.Center.Y));
        }
        else
        {
            var (start, end) = b.Y >= a.Y ? (a.Bottom, b.Y) : (a.Y, b.Bottom);
            var middle = (start + end) / 2;
            context.DrawLine(pen, new Point(a.Center.X, start), new Point(a.Center.X, middle));
            context.DrawLine(pen, new Point(a.Center.X, middle), new Point(b.Center.X, middle));
            context.DrawLine(pen, new Point(b.Center.X, middle), new Point(b.Center.X, end));
        }
    }
}
