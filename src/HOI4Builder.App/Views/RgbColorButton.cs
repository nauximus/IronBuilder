using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

namespace HOI4Builder.App.Views;

/// <summary>
/// A colour swatch that opens a colour picker. The bound Color is only set once, when the picker
/// closes (OK or a click outside), so a drag through the spectrum makes one undo step, not hundreds.
/// Cancel closes it without changing anything. Alpha is hidden: HOI4 colours are plain RGB.
/// </summary>
public sealed class RgbColorButton : Button
{
    public static readonly StyledProperty<Color> ColorProperty =
        AvaloniaProperty.Register<RgbColorButton, Color>(nameof(Color), Colors.Gray, defaultBindingMode: BindingMode.TwoWay);

    public Color Color
    {
        get => GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(Button);

    private readonly Border _swatch;
    private readonly ColorView _picker;
    private readonly Flyout _flyout;
    private bool _cancelled;

    public RgbColorButton()
    {
        Padding = new Thickness(3);
        MinWidth = 0;
        MinHeight = 0;
        VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(this, "Pick a colour");

        _swatch = new Border
        {
            Width = 34,
            Height = 18,
            CornerRadius = new CornerRadius(2),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 0x80, 0x80, 0x80)),
            Background = new SolidColorBrush(Color),
        };
        Content = _swatch;

        _picker = new ColorView
        {
            IsAlphaEnabled = false,
            IsAlphaVisible = false,
        };

        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 70 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 70 };
        ok.Click += (_, _) => _flyout!.Hide();
        cancel.Click += (_, _) => { _cancelled = true; _flyout!.Hide(); };

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(_picker);
        panel.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 6,
            Children = { cancel, ok },
        });

        _flyout = new Flyout { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
        _flyout.Opening += (_, _) =>
        {
            _cancelled = false;
            _picker.Color = Color;
        };
        _flyout.Closed += (_, _) =>
        {
            var picked = _picker.Color;
            var rgb = Color.FromRgb(picked.R, picked.G, picked.B);
            if (!_cancelled && rgb != Color)
                Color = rgb;
        };
        Flyout = _flyout;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ColorProperty)
            _swatch.Background = new SolidColorBrush(Color);
    }
}
