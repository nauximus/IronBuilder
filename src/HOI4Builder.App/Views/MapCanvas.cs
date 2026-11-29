using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using HOI4Builder.Core.Map;

namespace HOI4Builder.App.Views;

// Shows the rendered province map with pan and zoom. The pixels are rendered elsewhere
// (MapRenderer) and copied in whole; this control only places the bitmap on screen
// and turns pointer positions into province ids.
public class MapCanvas : Control
{
    private static readonly IBrush BackgroundBrush = new SolidColorBrush(Color.Parse("#0d1620"));

    private WriteableBitmap? _bitmap;
    private ProvinceMap? _provinces;
    private double _zoom = 1;
    private Point _pan;
    private bool _fitted;

    private bool _pointerDown;
    private bool _dragging;
    private Point _pressPoint;
    private Point _lastPoint;

    public MapCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    // raised with the province id under a left click (0 when outside the map)
    public event Action<int>? ProvinceClicked;
    public event Action<int>? ProvinceHovered;

    // paint mode: a left press and drag reports every map pixel passed over (x, y, province), then the end
    public event Action<int, int, int>? Painted;
    public event Action? PaintEnded;

    private bool _paintStroke;
    private Point _lastPaintPoint;

    public bool IsPainting
    {
        get => _isPainting;
        set
        {
            _isPainting = value;
            Cursor = value ? new Cursor(StandardCursorType.Cross) : Cursor.Default;
        }
    }
    private bool _isPainting;

    public ProvinceMap? Provinces
    {
        get => _provinces;
        set
        {
            _provinces = value;
            _fitted = false;
            InvalidateVisual();
        }
    }

    // Copies a rendered frame (width * height BGRA pixels) into the bitmap; with a region,
    // only those rows and columns are copied.
    public void SetPixels(int[] pixels, int width, int height, PixelBox? region = null)
    {
        if (_bitmap is null || _bitmap.PixelSize.Width != width || _bitmap.PixelSize.Height != height)
        {
            _bitmap?.Dispose();
            _bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            _fitted = false;
        }

        using (var buffer = _bitmap.Lock())
        {
            if (region is { IsEmpty: false } box)
            {
                int columns = box.MaxX - box.MinX + 1;
                for (int y = box.MinY; y <= box.MaxY; y++)
                    Marshal.Copy(pixels, y * width + box.MinX, buffer.Address + y * buffer.RowBytes + box.MinX * 4, columns);
            }
            else if (buffer.RowBytes == width * 4)
            {
                Marshal.Copy(pixels, 0, buffer.Address, width * height);
            }
            else
            {
                for (int y = 0; y < height; y++)
                    Marshal.Copy(pixels, y * width, buffer.Address + y * buffer.RowBytes, width);
            }
        }

        InvalidateVisual();
    }

    // ---- drawing ----

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = new Rect(Bounds.Size);
        context.DrawRectangle(BackgroundBrush, null, bounds);

        if (_bitmap is null)
            return;

        if (!_fitted && bounds.Width > 0)
            ApplyFit();     // no InvalidateVisual here: this already is the render pass

        var size = _bitmap.PixelSize;
        var view = Matrix.CreateScale(_zoom, _zoom) * Matrix.CreateTranslation(_pan.X, _pan.Y);

        // sharp pixels when zoomed in, smooth when zoomed out
        var mode = _zoom >= 1 ? BitmapInterpolationMode.None : BitmapInterpolationMode.MediumQuality;

        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
        using (context.PushTransform(view))
        {
            context.DrawImage(_bitmap, new Rect(0, 0, size.Width, size.Height));
        }
    }

    // Centres the view on a rectangle of the map, zoomed so it fills about half the view.
    public void ZoomTo(PixelBox box)
    {
        if (_bitmap is null || box.IsEmpty || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        double w = box.MaxX - box.MinX + 1, h = box.MaxY - box.MinY + 1;
        _zoom = Math.Clamp(Math.Min(Bounds.Width / w, Bounds.Height / h) * 0.5, 0.2, 32);
        double cx = box.MinX + w / 2, cy = box.MinY + h / 2;
        _pan = new Point(Bounds.Width / 2 - cx * _zoom, Bounds.Height / 2 - cy * _zoom);
        _fitted = true;
        InvalidateVisual();
    }

    public void FitToView()
    {
        ApplyFit();
        InvalidateVisual();
    }

    private void ApplyFit()
    {
        if (_bitmap is null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;

        var size = _bitmap.PixelSize;
        _zoom = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        _pan = new Point((Bounds.Width - size.Width * _zoom) / 2, (Bounds.Height - size.Height * _zoom) / 2);
        _fitted = true;
    }

    // ---- pointer ----

    private void PaintAt(Point screen)
    {
        if (_provinces is null)
            return;
        int x = (int)Math.Floor((screen.X - _pan.X) / _zoom);
        int y = (int)Math.Floor((screen.Y - _pan.Y) / _zoom);
        if (x < 0 || y < 0 || x >= _provinces.Width || y >= _provinces.Height)
            return;
        Painted?.Invoke(x, y, _provinces.IdAt(x, y));
    }

    private int ProvinceAt(Point screen)
    {
        if (_provinces is null)
            return 0;

        int x = (int)Math.Floor((screen.X - _pan.X) / _zoom);
        int y = (int)Math.Floor((screen.Y - _pan.Y) / _zoom);
        return _provinces.IdAt(x, y);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        _pointerDown = true;
        bool left = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
        _dragging = !left;   // right/middle drag pans at once
        _pressPoint = _lastPoint = _lastPaintPoint = e.GetPosition(this);
        e.Pointer.Capture(this);
        e.Handled = true;

        if (left && IsPainting)
        {
            _paintStroke = true;
            PaintAt(_pressPoint);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetPosition(this);

        if (_pointerDown && _paintStroke)
        {
            // sample every map pixel along the way, so brush strokes have no gaps when zoomed out
            var from = _lastPaintPoint;
            int steps = Math.Max(1, (int)Math.Ceiling(Distance(from, point) / Math.Min(3, _zoom)));
            for (int i = 1; i <= steps; i++)
                PaintAt(from + (point - from) * ((double)i / steps));
            _lastPaintPoint = point;
            ProvinceHovered?.Invoke(ProvinceAt(point));
            return;
        }

        if (_pointerDown)
        {
            // a left press turns into a pan once it moves a few pixels
            if (!_dragging && Distance(point, _pressPoint) > 4)
                _dragging = true;

            if (_dragging)
            {
                _pan += point - _lastPoint;
                _lastPoint = point;
                InvalidateVisual();
                return;
            }
        }

        ProvinceHovered?.Invoke(ProvinceAt(point));
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_pointerDown)
            return;

        if (_paintStroke)
        {
            _paintStroke = false;
            PaintEnded?.Invoke();
        }
        else if (!_dragging && e.InitialPressMouseButton == MouseButton.Left)
            ProvinceClicked?.Invoke(ProvinceAt(e.GetPosition(this)));

        _pointerDown = false;
        _dragging = false;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (_bitmap is null)
            return;

        var mouse = e.GetPosition(this);
        double fit = Math.Min(Bounds.Width / _bitmap.PixelSize.Width, Bounds.Height / _bitmap.PixelSize.Height);
        double newZoom = Math.Clamp(_zoom * (e.Delta.Y > 0 ? 1.25 : 1 / 1.25), fit * 0.5, 32);
        double ratio = newZoom / _zoom;

        // keep the map point under the cursor in place
        _pan = new Point(mouse.X - (mouse.X - _pan.X) * ratio, mouse.Y - (mouse.Y - _pan.Y) * ratio);
        _zoom = newZoom;

        InvalidateVisual();
        e.Handled = true;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
