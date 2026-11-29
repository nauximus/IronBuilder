using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;


namespace HOI4Builder.App.ViewModels;

public partial class CountriesViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public CountriesViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Selection = selection;
        RebuildEditors();

        selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CountrySelection.Selected))
                return;
            
            RemoveError = null;
            RebuildEditors();
            OnPropertyChanged(nameof(HasSelection));
            RemoveCountryCommand.NotifyCanExecuteChanged();
        };
    }

    public CountrySelection Selection { get; }

    [ObservableProperty]
    private CountryBasicsViewModel? _basics;

    public bool HasSelection => Selection.Selected != null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasRemoveError))]
    private string? _removeError;
    public bool HasRemoveError => RemoveError != null;

    [ObservableProperty]
    private CountryGovernmentViewModel? _government;

    [ObservableProperty]
    private CountryPartiesViewModel? _parties;

    [ObservableProperty]
    private CountryStatsViewModel? _stats;

    [ObservableProperty]
    private CountrySubjectsViewModel? _subjects;

    [ObservableProperty]
    private CountrySetupViewModel? _setup;

    [ObservableProperty]
    private CountryNamesViewModel? _names;

    [ObservableProperty]
    private CountryHistoryViewModel? _history;

    [ObservableProperty]
    private CountryAppearanceViewModel? _appearance;

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void RemoveCountry()
    {
        var country = Selection.Selected;
        if (country is null)
            return;
        
        if (_project.TreesFor(country.Tag).Any())
        {
            RemoveError = $"{country.Tag} still has focus trees. Delete them or assign them to another country first.";
            return;
        }

        _project.History.Execute(new RemoveCountryCommand(_project, country));
        RemoveError = null;
    }

    private void RebuildEditors()
    {
        Basics?.Dispose();
        Government?.Dispose();
        Parties?.Dispose();
        Stats?.Dispose();
        Subjects?.Dispose();
        Setup?.Dispose();
        Names?.Dispose();
        History?.Dispose();
        Appearance?.Dispose();

        var country = Selection.Selected;
        Basics = country is null ? null : new CountryBasicsViewModel(country, _project.History);
        Government = country is null ? null : new CountryGovernmentViewModel(country, _project);
        Parties = country is null ? null : new CountryPartiesViewModel(country, _project);
        Stats = country is null ? null : new CountryStatsViewModel(country, _project.History);
        Subjects = country is null ? null : new CountrySubjectsViewModel(country, _project);
        Setup = country is null ? null : new CountrySetupViewModel(country, _project);
        Names = country is null ? null : new CountryNamesViewModel(country, _project);
        History = country is null ? null : new CountryHistoryViewModel(country, _project);
        Appearance = country is null ? null : new CountryAppearanceViewModel(country, _project);
    }
}