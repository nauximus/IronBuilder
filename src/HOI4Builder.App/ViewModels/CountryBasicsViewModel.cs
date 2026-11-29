using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Controls.Platform;
using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;
using Microsoft.VisualBasic;

namespace HOI4Builder.App.ViewModels;

public partial class CountryBasicsViewModel : ViewModelBase, IDisposable
{
    private readonly Country _country;
    private readonly UndoStack _history;

    public CountryBasicsViewModel(Country country, UndoStack history)
    {
        _country = country;
        _history = history;
        _history.Changed += Refresh;
    }

    public void Dispose() => _history.Changed -= Refresh;

    // undo and redo change the underlying country, so every field is re-read
    private void Refresh() => OnPropertyChanged(string.Empty);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    // the tag is the country's identity
    public string Tag => _country.Tag;

    public string Name
    {
        get => _country.Name;
        set
        {
            var v = value?.Trim() ?? "";
            if (v.Length == 0)
                v = _country.Tag;
            
            Apply($"Rename {_country.Tag}", () => _country.Name, x => _country.Name = x, v);
            OnPropertyChanged();
        }

    }

    public string DefiniteName
    {
        get => _country.DefinitieName;
        set => Apply($"Set definite name of {_country.Tag}",
            () => _country.DefinitieName, x => _country.DefinitieName = x, value?.Trim() ?? "");
        
    }

    public string Adjective
    {
        get => _country.Adjective;
        set => Apply($"Set adjective of {_country.Tag}",
            () => _country.Adjective, x => _country.Adjective = x, value?.Trim() ?? "");
    }

    public string CapitalStateId
    {
        get => _country.CapitalStateId?.ToString(CultureInfo.InvariantCulture) ?? "";
        set
        {
            value = value?.Trim() ?? "";
            int? parsed = null;

            if (value.Length > 0)
            {
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
                {
                    Error = "The capital state id must be a whole number of 1 or more.";
                    OnPropertyChanged();   // puts the old value back in the box
                    return;
                }

                parsed = id;
            }

            Apply($"Set capital of {_country.Tag}",
                () => _country.CapitalStateId, x => _country.CapitalStateId = x, parsed);
        }
    }

    private void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        
        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;
        
        _history.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }
}