using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

// One box of a row.
public abstract class ScriptFieldVm : ObservableObject
{
    private readonly ScriptRowVm _row;
    private readonly int _index;

    protected ScriptFieldVm(ScriptRowVm row, int index)
    {
        _row = row;
        _index = index;
    }

    protected ScriptRowVm Row => _row;
    public ScriptField Field => _row.Type.Fields[_index];
    public string Label => Field.Label;
    public bool HasLabel => Label.Length > 0;

    public string Placeholder => Field.Optional ? "" : Field.Kind switch
    {
        ScriptFieldKind.Spirit => "spirit",
        ScriptFieldKind.Country => "country",
        ScriptFieldKind.State => "state",
        ScriptFieldKind.Focus => "focus",
        ScriptFieldKind.Ideology => "ideology",
        ScriptFieldKind.TechCategory => "category",
        ScriptFieldKind.Technology => "technology",
        ScriptFieldKind.Event => "event",
        ScriptFieldKind.Decision => "decision",
        ScriptFieldKind.DecisionCategory => "category",
        ScriptFieldKind.Modifier => "modifier",
        ScriptFieldKind.Balance => "balance of power",
        ScriptFieldKind.BalanceSide => "side",
        ScriptFieldKind.BalanceRange => "range",
        ScriptFieldKind.FactionTemplate => "faction template",
        ScriptFieldKind.FactionGoal => "faction goal",
        ScriptFieldKind.FactionRule => "faction rule",
        _ => "",
    };

    public double Width => Field.Kind switch
    {
        ScriptFieldKind.Compare => 64,
        ScriptFieldKind.YesNo => 72,
        ScriptFieldKind.Integer or ScriptFieldKind.Decimal => 68,
        ScriptFieldKind.Date => 84,
        ScriptFieldKind.Country or ScriptFieldKind.State => 86,
        ScriptFieldKind.Text => 150,
        ScriptFieldKind.Spirit or ScriptFieldKind.Focus or ScriptFieldKind.Decision
            or ScriptFieldKind.DecisionCategory or ScriptFieldKind.Modifier
            or ScriptFieldKind.Balance or ScriptFieldKind.BalanceSide or ScriptFieldKind.BalanceRange
            or ScriptFieldKind.FactionTemplate or ScriptFieldKind.FactionGoal or ScriptFieldKind.FactionRule => 200,
        _ => 150,
    };

    // null is what a ComboBox sets while its list changes
    public string? Value
    {
        get => _shown ?? _row.Values[_index];
        set
        {
            if (value != null)
                _row.SetValue(_index, value.Trim());
        }
    }

    private string? _shown;

    // shows the old value again after a refused one. A box ignores news of the value it already
    // had, so it is told of the refused one first.
    public void Reject(string refused)
    {
        _shown = refused;
        Refresh();
        _shown = null;
        Refresh();
    }

    public void Refresh() => OnPropertyChanged(string.Empty);
}

public sealed class TextFieldVm : ScriptFieldVm
{
    public TextFieldVm(ScriptRowVm row, int index) : base(row, index) { }
    public string? Hint => Field.Hint is "" or "text" ? null : Field.Hint;
}

public sealed class ChoiceFieldVm : ScriptFieldVm
{
    public ChoiceFieldVm(ScriptRowVm row, int index) : base(row, index) =>
        Choices = Field.Kind == ScriptFieldKind.Compare ? new[] { ">", "<" }
            : Field.Optional ? new[] { "", "yes", "no" } : new[] { "yes", "no" };

    public IReadOnlyList<string> Choices { get; }
}

public sealed class SuggestFieldVm : ScriptFieldVm
{
    public SuggestFieldVm(ScriptRowVm row, int index) : base(row, index) { }
    public IReadOnlyList<SuggestOption> Options => Row.Owner.Options.For(Field.Kind);
}

// One effect or trigger. A new row that still needs a value is pending: it becomes script, as one
// edit, once every box it needs is filled.
public sealed class ScriptRowVm : ObservableObject
{
    public ScriptRowVm(ScriptSectionViewModel owner, ScriptRowType type, int entryIndex, IReadOnlyList<string> values, bool negated)
    {
        Owner = owner;
        Type = type;
        EntryIndex = entryIndex;
        Values = values;
        _negated = negated;
        Fields = type.Fields.Select((f, i) => ScriptOptions.HasList(f.Kind) ? new SuggestFieldVm(this, i)
            : f.Kind is ScriptFieldKind.YesNo or ScriptFieldKind.Compare ? new ChoiceFieldVm(this, i)
            : (ScriptFieldVm)new TextFieldVm(this, i)).ToList();
    }

    public ScriptSectionViewModel Owner { get; }
    public ScriptRowType Type { get; }
    public int EntryIndex { get; set; }
    public IReadOnlyList<string> Values { get; private set; }
    public IReadOnlyList<ScriptFieldVm> Fields { get; }

    public string Label => Type.Label;
    public bool IsPending => EntryIndex < 0;
    public bool CanNegate => Owner.CanNegate;
    public bool IsComplete => Type.Fields.Select((f, i) => ScriptFieldRules.Problem(f, Values[i])).All(p => p is null);

    private bool _negated;
    public bool Negated
    {
        get => _negated;
        set
        {
            if (value == _negated)
                return;
            if (IsPending)
            {
                _negated = value;
                OnPropertyChanged();
            }
            else
                Owner.Replace(this, Values, value);
        }
    }

    public void SetValue(int index, string value)
    {
        if (value == Values[index])
            return;

        if (!(IsPending && value.Length == 0) && ScriptFieldRules.Problem(Type.Fields[index], value) is { } problem)
        {
            Owner.Error = $"{Label}: {problem}.";
            // once the box is done writing
            Dispatcher.UIThread.Post(() => Fields[index].Reject(value));
            return;
        }

        var values = Values.ToArray();
        values[index] = value;
        Owner.Error = null;
        if (!IsPending)
            Owner.Replace(this, values, Negated);
        else
        {
            Values = values;
            if (IsComplete)
                Owner.Commit(this);
            else
                Refresh();
        }
    }

    public void Update(ScriptRow row)
    {
        EntryIndex = row.Index;
        Values = row.Values;
        _negated = row.Negated;
        Refresh();
    }

    public void Refresh()
    {
        OnPropertyChanged(string.Empty);
        foreach (var field in Fields)
            field.Refresh();
    }
}

// One script block, e.g. a focus's reward: rows for the effects or triggers the editor knows,
// and a text box with the rest.
public sealed partial class ScriptSectionViewModel : ViewModelBase
{
    private readonly ModProject _project;
    private readonly ScriptSection _section;
    private readonly IReadOnlyList<ScriptRowType> _types;

    public ScriptSectionViewModel(ModProject project, ScriptSection section, ScriptOptions options, string title, string hint)
    {
        _project = project;
        _section = section;
        _types = section.Types;
        Options = options;
        Title = title;
        Hint = hint;
        AddOptions = _types.Select(t => new SuggestOption(t.Label, t.Group)).ToList();
        Refresh();
    }

    public ScriptOptions Options { get; }
    public string Title { get; }
    public string Hint { get; }
    public bool CanNegate => ReferenceEquals(_types, ScriptRowCatalog.Triggers);
    public bool HasHint => Hint.Length > 0;
    public bool HasRowTypes => _types.Count > 0;

    // a section with one kind of row has a button instead of a list of kinds
    public bool HasRowList => _types.Count > 1;
    public bool HasRowButton => _types.Count == 1;
    public string AddPlaceholder => CanNegate ? "Add a requirement" : _section.Types.Contains(ScriptRowCatalog.AiWeight[0]) ? "Add a weight"
        : _section.Types.Contains(ScriptRowCatalog.WaitTimes[0]) ? "Add a time" : "Add an effect";
    public string AddButtonText => HasRowButton ? $"Add {_types[0].Label.ToLowerInvariant()}" : "";

    [RelayCommand]
    private void AddOnly() => AddRow(_types[0]);
    public string AdvancedLabel => HasRowTypes ? "Other script" : "Script";

    public IReadOnlyList<SuggestOption> AddOptions { get; }
    public ObservableCollection<ScriptRowVm> Rows { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    private PdxBlock? Block => _section.Get();

    // the add box: picking a kind adds a row and empties the box again
    public string? AddText
    {
        get => "";
        set
        {
            var text = (value ?? "").Trim();
            if (text.Length > 0)
            {
                var type = _types.FirstOrDefault(t => t.Label.Equals(text, StringComparison.OrdinalIgnoreCase) || t.Id == text);
                if (type is null)
                    Error = $"There is no row called '{text}'. Pick one from the list, or write it under {AdvancedLabel}.";
                else
                    AddRow(type);
            }
            OnPropertyChanged();
        }
    }

    public void AddRow(ScriptRowType type)
    {
        Error = null;
        var row = new ScriptRowVm(this, type, -1, type.Fields.Select(f => f.Default).ToArray(), false);
        Rows.Add(row);
        if (row.IsComplete)
            Commit(row);
    }

    // a pending row becomes the block's last entry; it keeps its place on screen among the pending ones
    internal void Commit(ScriptRowVm row)
    {
        Rows.Move(Rows.IndexOf(row), Rows.Count(r => !r.IsPending));
        row.EntryIndex = Block?.Entries.Count ?? 0;
        Set(ScriptRows.Add(Block, ScriptRows.Build(row.Type, row.Values, row.Negated)), $"Add {row.Label.ToLowerInvariant()} to {_section.Owner()}");
    }

    internal void Replace(ScriptRowVm row, IReadOnlyList<string> values, bool negated)
    {
        if (Block is not { } block || row.EntryIndex >= block.Entries.Count)
            return;
        Set(ScriptRows.Replace(block, row.EntryIndex, ScriptRows.Build(row.Type, values, negated)), $"Set {row.Label.ToLowerInvariant()} of {_section.Owner()}");
    }

    [RelayCommand]
    private void Remove(ScriptRowVm? row)
    {
        if (row is null)
            return;
        Error = null;
        if (row.IsPending)
            Rows.Remove(row);
        else if (Block is { } block && row.EntryIndex < block.Entries.Count)
            Set(ScriptRows.Remove(block, row.EntryIndex), $"Remove {row.Label.ToLowerInvariant()} from {_section.Owner()}");
    }

    public string Advanced
    {
        get => _section.Draft() ?? ScriptRows.AdvancedText(Block, _types);
        set
        {
            var text = (value ?? "").Replace("\r\n", "\n").TrimEnd();
            if (text == Advanced.TrimEnd())
                return;

            Error = null;
            var description = $"Set {_section.Key} script of {_section.Owner()}";
            if (!PdxParser.TryParse(text, out var parsed, out _))
            {
                _project.History.Execute(_section.SetDraft(text, description));
                return;
            }

            var commands = new List<IEditCommand>
            {
                _section.Set(ScriptRows.WithAdvanced(Block, parsed, _types), description),
            };
            if (_section.Draft() != null)
                commands.Add(_section.SetDraft(null, description));
            _project.History.Execute(new CompositeCommand(description, commands));
        }
    }

    public string AdvancedError => _section.Draft() is { } draft && !PdxParser.TryParse(draft, out _, out var error)
        ? $"Does not parse, so the last version that did is exported: {error.Message}" : "";

    private void Set(PdxBlock? block, string description) =>
        _project.History.Execute(_section.Set(block, description));

    // rows are matched by position and kind, so the box being edited keeps its focus
    public void Refresh()
    {
        var rows = ScriptRows.Read(Block, _types);
        for (int i = 0; i < rows.Count; i++)
        {
            if (i < Rows.Count && !Rows[i].IsPending && Rows[i].Type == rows[i].Type)
                Rows[i].Update(rows[i]);
            else
            {
                var fresh = new ScriptRowVm(this, rows[i].Type, rows[i].Index, rows[i].Values, rows[i].Negated);
                if (i < Rows.Count && !Rows[i].IsPending)
                    Rows[i] = fresh;
                else
                    Rows.Insert(i, fresh);
            }
        }
        while (rows.Count < Rows.Count && !Rows[rows.Count].IsPending)
            Rows.RemoveAt(rows.Count);

        OnPropertyChanged(nameof(Advanced));
        OnPropertyChanged(nameof(AdvancedError));
    }
}
