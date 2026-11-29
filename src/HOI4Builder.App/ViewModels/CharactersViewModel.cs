using System;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// One row of the character list. The model has no change events, so the page refreshes
// the row texts after every edit.
public sealed class CharacterRow : ObservableObject
{
    public CharacterRow(Character character) => Character = character;

    public Character Character { get; }
    public string Title => string.IsNullOrWhiteSpace(Character.Name) ? Character.Id : Character.Name;
    public string Subtitle => $"{Character.RoleSummary}{(Character.RecruitedAtStart ? "" : " - not recruited")}";

    public void Refresh() => OnPropertyChanged(string.Empty);
}

// Country > Characters: the selected country's leaders, advisors, generals and admirals.
public partial class CharactersViewModel : ViewModelBase
{
    private readonly ModProject _project;

    public CharactersViewModel(ModProject project, CountrySelection selection)
    {
        _project = project;
        Selection = selection;
        Sync();

        project.History.Changed += Sync;
        selection.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(CountrySelection.Selected))
                return;
            Error = null;
            Sync();
            OnPropertyChanged(nameof(HasCountry));
            AddCharacterCommand.NotifyCanExecuteChanged();
        };
    }

    public CountrySelection Selection { get; }

    public bool HasCountry => Selection.Selected != null;

    // the selected country's characters, in project order
    public ObservableCollection<CharacterRow> Characters { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCharacter), nameof(SelectedCharacter))]
    [NotifyCanExecuteChangedFor(nameof(DuplicateCommand), nameof(DeleteCommand))]
    private CharacterRow? _selectedRow;

    public Character? SelectedCharacter
    {
        get => SelectedRow?.Character;
        set => SelectedRow = value is null ? null : Characters.FirstOrDefault(r => r.Character == value);
    }

    public bool HasCharacter => SelectedRow != null;

    [ObservableProperty]
    private CharacterEditorViewModel? _editor;

    [ObservableProperty]
    private string _newName = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string CountText => Characters.Count == 1 ? "1 character" : $"{Characters.Count} characters";

    [RelayCommand(CanExecute = nameof(HasCountry))]
    private void AddCharacter()
    {
        if (Selection.Selected is not { } country)
            return;

        var name = NewName.Trim();
        if (name.Length == 0)
        {
            Error = "Type the character's name first.";
            return;
        }

        var character = new Character
        {
            Id = _project.MakeUniqueCharacterId(Character.SuggestId(country.Tag, name)),
            Name = name,
            CountryTag = country.Tag,
        };

        _project.History.Execute(new AddCharacterCommand(_project, character));
        Error = null;
        NewName = "";
        SelectedCharacter = character;
    }

    [RelayCommand(CanExecute = nameof(HasCharacter))]
    private void Duplicate()
    {
        if (SelectedCharacter is not { } source)
            return;

        var copy = source.Copy(_project.MakeUniqueCharacterId(source.Id));
        _project.History.Execute(new AddCharacterCommand(_project, copy));
        Error = null;
        SelectedCharacter = copy;
    }

    [RelayCommand(CanExecute = nameof(HasCharacter))]
    private void Delete()
    {
        if (SelectedCharacter is not { } character)
            return;

        var index = Characters.IndexOf(SelectedRow!);
        _project.History.Execute(new RemoveCharacterCommand(_project, character));
        Error = null;
        if (Characters.Count > 0)
            SelectedRow = Characters[Math.Clamp(index, 0, Characters.Count - 1)];
    }

    // used by Review validation: shows the character, switching country if needed
    public void Select(string? characterId)
    {
        if (characterId is null || _project.FindCharacter(characterId) is not { } character)
            return;

        if (_project.FindCountry(character.CountryTag) is { } owner && Selection.Selected != owner)
            Selection.Selected = owner;

        SelectedCharacter = character;
    }

    partial void OnSelectedRowChanged(CharacterRow? value)
    {
        var character = value?.Character;
        if (Editor?.Character == character)
            return;

        if (Editor != null)
        {
            Editor.OwnerChanged -= OnOwnerChanged;
            Editor.Dispose();
        }

        Editor = character is null ? null : new CharacterEditorViewModel(character, _project);
        if (Editor != null)
            Editor.OwnerChanged += OnOwnerChanged;
    }

    // a character moved to another country is followed there
    private void OnOwnerChanged(string tag)
    {
        var character = SelectedCharacter;
        if (_project.FindCountry(tag) is { } country)
            Selection.Selected = country;
        if (character != null)
            SelectedCharacter = character;
    }

    // undo, redo and selection changes can add, remove or move characters; rows are kept
    // by reference so the list keeps its selection
    private void Sync()
    {
        var tag = Selection.Selected?.Tag;
        var wanted = tag is null ? new() : _project.CharactersOf(tag).ToList();
        var keep = SelectedCharacter;

        for (int i = Characters.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(Characters[i].Character))
                Characters.RemoveAt(i);
        }

        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < Characters.Count && Characters[i].Character == wanted[i])
                continue;
            var existing = Characters.FirstOrDefault(r => r.Character == wanted[i]);
            if (existing != null)
                Characters.Move(Characters.IndexOf(existing), i);
            else
                Characters.Insert(i, new CharacterRow(wanted[i]));
        }

        foreach (var row in Characters)
            row.Refresh();

        if (keep != null && wanted.Contains(keep))
            SelectedCharacter = keep;
        else
            SelectedRow = Characters.FirstOrDefault();

        OnPropertyChanged(nameof(CountText));
    }
}
