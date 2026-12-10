using System;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using System.Collections.Generic;

namespace HOI4Builder.App.ViewModels;

public partial class FocusPropertiesViewModel : ViewModelBase, IDisposable
{
    private readonly FocusTree _tree;
    private readonly Focus _focus;
    private readonly UndoStack _history;
    private readonly ModProject _project;
    private readonly ScriptOptions _options;

    public FocusPropertiesViewModel(FocusTree tree, Focus focus, ModProject project)
    {
        _tree = tree;
        _focus = focus;
        _project = project;
        _history = project.History;
        _options = new ScriptOptions(project, tree);

        ScriptSectionViewModel Section(FocusSection section, string title, string hint) =>
            new(project, FocusScript.Section(focus, section), _options, title, hint);
        Reward = Section(FocusSection.Reward, "Reward", "What completing the focus does.");
        SelectEffect = Section(FocusSection.SelectEffect, "When started", "What happens when the focus is picked.");
        Available = Section(FocusSection.Available, "Available when", "All of these must hold to start the focus.");
        Bypass = Section(FocusSection.Bypass, "Bypassed when", "The focus is skipped, without its reward, when all of these hold.");
        AllowBranch = Section(FocusSection.AllowBranch, "Shown when", "The focus and what follows it stay hidden unless all of these hold.");
        AiWillDo = Section(FocusSection.AiWillDo, "AI weight", "How likely the AI is to pick it, e.g. factor = 5.");

        _history.Changed += Refresh;
    }

    public Focus Focus => _focus;

    public ScriptSectionViewModel Reward { get; }
    public ScriptSectionViewModel SelectEffect { get; }
    public ScriptSectionViewModel Available { get; }
    public ScriptSectionViewModel Bypass { get; }
    public ScriptSectionViewModel AllowBranch { get; }
    public ScriptSectionViewModel AiWillDo { get; }

    private IEnumerable<ScriptSectionViewModel> Sections => new[] { Reward, SelectEffect, Available, Bypass, AllowBranch, AiWillDo };

    // the focus as export writes it
    public string Preview
    {
        get
        {
            var root = new PdxBlock();
            root.Entries.Add(new PdxEntry("focus", FocusTreeMapper.FocusToBlock(_focus)));
            return PdxWriter.Write(root);
        }
    }

    // the second value is what the game does when the focus doesn't say; that is never written
    public bool CancelIfInvalid { get => GetFlag("cancel_if_invalid", true); set => SetFlag("cancel_if_invalid", true, value); }
    public bool ContinueIfInvalid { get => GetFlag("continue_if_invalid", false); set => SetFlag("continue_if_invalid", false, value); }
    public bool AvailableIfCapitulated { get => GetFlag("available_if_capitulated", false); set => SetFlag("available_if_capitulated", false, value); }

    private bool GetFlag(string key, bool standard) => FocusScript.GetFlag(_focus, key) ?? standard;

    private void SetFlag(string key, bool standard, bool value)
    {
        if (GetFlag(key, standard) != value)
            _history.Execute(FocusScript.SetFlagCommand(_focus, key, value == standard ? null : value));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    public string Position => $"x= {_focus.X}, y = {_focus.Y}";

    public string Id
    {
        get => _focus.Id;
        set
        {
            value = value?.Trim() ?? "";
            if (value.Length == 0)
                return;
            if (value.Length == 0)
            {
                Error = "A focus id cannot be empty.";
                OnPropertyChanged(nameof(Id));
            }
            else if (_tree.FindFocus(value) != null)
            {
                Error = $"A focus named '{value}' already exists.";
                OnPropertyChanged(nameof(Id));
            }
            else
            {
                Error = null;
                // rewards and requirements that name the focus follow the rename
                var old = _focus.Id;
                var commands = ScriptReferences.RenameCommands(_project, ScriptFieldKind.Focus, old, value);
                commands.Insert(0, new RenameFocusCommand(_tree, _focus, value));
                _history.Execute(new CompositeCommand($"Rename {old} to {value}", commands));
            }

        }
    }

    public string Cost
    {
        get => _focus.Cost?.ToString(CultureInfo.InvariantCulture) ?? "";
        set
        {
            value = value?.Trim() ?? "";
            double? parsed = null;

            if (value.Length > 0)
            {
                bool ok = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    && double.IsFinite(d)
                    && d >= 0;
                
                if (!ok)
                {
                    Error = "The cost must be a number that is zero or more. Use a dot for decimals.";
                    OnPropertyChanged(nameof(Cost));
                    return;
                }

                parsed = d;
            }

            if (parsed == _focus.Cost)
                return;
            
            Error = null;
            _history.Execute(new PropertyChangeCommand<double?>(
                $"Set cost of {_focus.Id}", () => _focus.Cost, v => _focus.Cost = v, parsed));
        }
    }

    public string Icon
    {
        get => _focus.Icon ?? "";
        set
        {
            value = value?.Trim() ?? "";
            string? icon = value.Length == 0 ? null : value;

            if (icon == _focus.Icon)
                return;
            
            Error = null;
            _history.Execute(new PropertyChangeCommand<string?>(
                $"Set icon of {_focus.Id}", () => _focus.Icon, v => _focus.Icon = v, icon));
        }
    }

    public string Name
    {
        get => _focus.Name ?? "";
        set
        {
            value = value?.Trim() ?? "";
            string? text = value.Length == 0 ? null : value;

            if (text == _focus.Name)
                return;
            
            Error = null;
            _history.Execute(new PropertyChangeCommand<string?>(
                $"Set name of {_focus.Id}", () => _focus.Name, v => _focus.Name = v, text));
        }
    }

    public string Description
    {
        get => _focus.Description ?? "";
        set
        {
            value = value?.Trim() ?? "";
            string? text = value.Length == 0 ? null : value;

            if (text == _focus.Description)
                return;

            Error = null;
            _history.Execute(new PropertyChangeCommand<string?>(
                $"Set description of {_focus.Id}", () => _focus.Description, v => _focus.Description = v, text));
        }
    }

    public string Prerequisites => _focus.Prerequisites.Count == 0
        ? "none"
        : string.Join("  AND  ", _focus.Prerequisites.Select(group =>
            group.Count == 1 ? group[0] : "(" + string.Join(" OR ", group) + ")"));
            
    public string Exclusive => _focus.MutuallyExclusive.Count == 0
        ? "none"
        : string.Join(", ", _focus.MutuallyExclusive);

    // undo, redo and drags change the model from outside, so the fields re-read it.
    private void Refresh()
    {
        _options.Refresh();
        foreach (var section in Sections)
            section.Refresh();
        OnPropertyChanged(nameof(Preview));
        OnPropertyChanged(nameof(CancelIfInvalid));
        OnPropertyChanged(nameof(ContinueIfInvalid));
        OnPropertyChanged(nameof(AvailableIfCapitulated));
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(Cost));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(Icon));
        OnPropertyChanged(nameof(Position));
        OnPropertyChanged(nameof(Prerequisites));
        OnPropertyChanged(nameof(Exclusive));
    }

    public void Dispose() => _history.Changed -= Refresh;

}