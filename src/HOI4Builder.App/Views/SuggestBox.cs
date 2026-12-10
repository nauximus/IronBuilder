using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using HOI4Builder.App.ViewModels;

namespace HOI4Builder.App.Views;

// A text box with a list: clicking it lists everything, typing narrows the list. Value changes only
// when an item is picked, Enter is pressed or the box is left, so half-typed text makes no edit.
public class SuggestBox : AutoCompleteBox
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<SuggestBox, string?>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    private bool _committing;

    public SuggestBox()
    {
        MinimumPrefixLength = 0;
        MaxDropDownHeight = 320;
        FilterMode = AutoCompleteFilterMode.Custom;
        ItemFilter = (search, item) => item is SuggestOption o
            && (string.IsNullOrEmpty(search) || search == Value
                || o.Key.Contains(search, StringComparison.OrdinalIgnoreCase)
                || o.Info.Contains(search, StringComparison.OrdinalIgnoreCase));
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Bubble, handledEventsToo: true);
        DropDownClosed += (_, _) =>
        {
            // the selected item can be a stale one while typing
            if (SelectedItem is SuggestOption o && o.Key == Text || !IsKeyboardFocusWithin)
                Commit();
        };
    }

    protected override Type StyleKeyOverride => typeof(AutoCompleteBox);

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && !_committing)
            ShowValue();
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        if (!IsDropDownOpen && e.Source is TextBox)
            IsDropDownOpen = true;
    }

    // a click lists everything even when the box already had the focus
    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsKeyboardFocusWithin && !IsDropDownOpen && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            IsDropDownOpen = true;
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (!IsDropDownOpen)
            Commit();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Enter && !IsDropDownOpen)
        {
            Commit();
            e.Handled = true;
        }
    }

    private void Commit()
    {
        var text = Text?.Trim() ?? "";
        if (_committing || text == (Value ?? ""))
            return;

        _committing = true;
        SetCurrentValue(ValueProperty, text);
        _committing = false;
        // the view model may have refused or cleared the text
        Dispatcher.UIThread.Post(() =>
        {
            BindingOperations.GetBindingExpressionBase(this, ValueProperty)?.UpdateTarget();
            ShowValue();
        });
    }

    private void ShowValue()
    {
        if ((Text ?? "") == (Value ?? "") && SelectedItem is null)
            return;
        SelectedItem = null;
        Text = Value ?? "";
    }
}
