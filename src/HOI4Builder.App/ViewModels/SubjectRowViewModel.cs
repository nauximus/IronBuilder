using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;


public sealed partial class SubjectRowViewModel : ViewModelBase
{
    private readonly CountrySubjectsViewModel _owner;

    public SubjectRowViewModel(CountrySubjectsViewModel owner, SubjectRelation relation)
    {
        _owner = owner;
        Relation = relation;

    }

    public SubjectRelation Relation { get; }

    public void Refresh() => OnPropertyChanged(string.Empty);

    // a target that was removed from the project is still shown, so the entry can be cleaned up.
    public string TargetDisplay
        => _owner.FindCountry(Relation.TargetTag)?.ToString() ?? $"{Relation.TargetTag} (missing)";
    
    public string AutonomyType
    {
        get => Relation.AutonomyType;
        set
        {
            value = value?.Trim() ?? "";

            if (!CountrySubjectsViewModel.IsValidAutonomyId(value))
            {
                _owner.Fail("The autonomy type is required and may only contain letters, digit and underscores");
                OnPropertyChanged();
                return;
            }

            _owner.Edit($"Set autonomy type of {Relation.TargetTag}",
                () => Relation.AutonomyType, x => Relation.AutonomyType = x, value);
        }
    }

    public string FreedomPercent
    {
        get => CountrySubjectsViewModel.FormatPercent(Relation.FreedomPercent);
        set
        {
            if (!CountrySubjectsViewModel.TryParsePercent(value, out var percent))
            {
                _owner.Fail("Freedom must be a number from 0 to 100.");
                OnPropertyChanged();
                return;
            }

            _owner.Edit($"Set freedom of {Relation.TargetTag}",
                () => Relation.FreedomPercent, x => Relation.FreedomPercent = x, percent);
            OnPropertyChanged(); // normalizes the text, e.g "50.0" becomes "50"
        }
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveSubject(Relation);

}