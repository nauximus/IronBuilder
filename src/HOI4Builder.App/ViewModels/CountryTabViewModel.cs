using System;
using System.Collections.Generic;
using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// Shared plumbing for the editor tabs of the Countries page.
public abstract partial class CountryTabViewModel : ViewModelBase, IDisposable
{
    protected CountryTabViewModel(Country country, UndoStack history)
    {
        Country = country;
        History = history;
        history.Changed += OnHistoryChanged;
    }

    protected Country Country { get; }

    protected UndoStack History { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public void Dispose() => History.Changed -= OnHistoryChanged;

    // Undo and redo change the underlying country, so every field is re-read.
    protected virtual void OnHistoryChanged() => OnPropertyChanged(string.Empty);

    // One undoable edit. Does nothing when the value did not change.
    protected void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;

        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;

        History.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }
}