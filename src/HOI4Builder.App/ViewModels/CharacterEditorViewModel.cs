using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels;

// Edits one character. Every change is one undoable step on the project history.
public sealed partial class CharacterEditorViewModel : ViewModelBase, IDisposable
{
    private static readonly string[] DateFormats = { "yyyy.M.d", "yyyy-M-d" };

    private readonly ModProject _project;
    private readonly Character _c;

    public CharacterEditorViewModel(Character character, ModProject project)
    {
        _c = character;
        _project = project;
        LeaderTraits = MakeTraits("leader", TraitRole.CountryLeader, () => _c.Leader, r => r.Traits, (r, x) => r.Traits = x);
        AdvisorTraits = MakeTraits("advisor", TraitRole.CountryLeader, () => _c.Advisor, r => r.Traits, (r, x) => r.Traits = x);
        ArmyTraits = MakeTraits("general", TraitRole.Army, () => _c.ArmyLeader, r => r.Traits, (r, x) => r.Traits = x);
        NavyTraits = MakeTraits("admiral", TraitRole.Navy, () => _c.NavyLeader, r => r.Traits, (r, x) => r.Traits = x);
        SyncOptions();
        project.History.Changed += OnHistoryChanged;
    }

    public void Dispose() => _project.History.Changed -= OnHistoryChanged;

    public Character Character => _c;

    public TraitListViewModel LeaderTraits { get; }
    public TraitListViewModel AdvisorTraits { get; }
    public TraitListViewModel ArmyTraits { get; }
    public TraitListViewModel NavyTraits { get; }

    // raised after the owner changes, so the page can follow the character to its new country
    public event Action<string>? OwnerChanged;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error != null;

    // ---------------- Basics ----------------

    public string Id
    {
        get => _c.Id;
        set
        {
            var id = value?.Trim() ?? "";
            if (id == _c.Id)
                return;

            var error = !GameLists.IsScriptId(id) ? "The id may only use letters, digits, underscores, dots and dashes."
                : _project.FindCharacter(id) != null ? $"{id} is already used by another character."
                : null;
            if (error != null)
            {
                Error = error;
                OnPropertyChanged();
                return;
            }

            Apply($"Rename character {_c.Id} to {id}", () => _c.Id, x => _c.Id = x, id);
        }
    }

    public string Name
    {
        get => _c.Name;
        set => Apply($"Set name of {_c.Id}", () => _c.Name, x => _c.Name = x, value?.Trim() ?? "");
    }

    public ObservableCollection<string> OwnerOptions { get; } = new();

    public string? Owner
    {
        get => _c.CountryTag;
        set
        {
            // the ComboBox sets null while its list is rebuilt
            if (value is null || value == _c.CountryTag)
                return;

            Apply($"Move {_c.Id} to {value}", () => _c.CountryTag, x => _c.CountryTag = x, value);
            OwnerChanged?.Invoke(value);
        }
    }

    public bool RecruitedAtStart
    {
        get => _c.RecruitedAtStart;
        set => Apply($"Set whether {_c.Id} is recruited at start", () => _c.RecruitedAtStart, x => _c.RecruitedAtStart = x, value);
    }

    public string RecruitHint => _c.RecruitedByGame
        ? "The game's history file already recruits this character."
        : _c.IsFromGame || _project.FindCountry(_c.CountryTag) is null
            ? "Recruited by an on_startup on_action, since the game's history file is kept."
            : "Adds recruit_character to the country's history.";

    public bool IsFromGame => _c.IsFromGame;

    public string GameOriginText => _c.IsFromGame
        ? $"From the game's common/characters/{_c.GameFile}. Export writes the mod's own {_c.GameFile}, which replaces the game's, " +
          "so keep all of its characters. Script this page doesn't show is kept as it is; Preview shows all of it."
        : "";

    public string CivilianLarge { get => _c.Portraits.CivilianLarge; set => SetPortrait("civilian large", value, p => p.CivilianLarge, (p, x) => p.CivilianLarge = x); }
    public string CivilianSmall { get => _c.Portraits.CivilianSmall; set => SetPortrait("civilian small", value, p => p.CivilianSmall, (p, x) => p.CivilianSmall = x); }
    public string ArmyLarge { get => _c.Portraits.ArmyLarge; set => SetPortrait("army large", value, p => p.ArmyLarge, (p, x) => p.ArmyLarge = x); }
    public string ArmySmall { get => _c.Portraits.ArmySmall; set => SetPortrait("army small", value, p => p.ArmySmall, (p, x) => p.ArmySmall = x); }
    public string NavyLarge { get => _c.Portraits.NavyLarge; set => SetPortrait("navy large", value, p => p.NavyLarge, (p, x) => p.NavyLarge = x); }
    public string NavySmall { get => _c.Portraits.NavySmall; set => SetPortrait("navy small", value, p => p.NavySmall, (p, x) => p.NavySmall = x); }

    // a file chosen with Browse; export copies it into gfx/leaders
    public void SetPortraitFile(string slot, string path)
    {
        switch (slot)
        {
            case nameof(CivilianLarge): CivilianLarge = path; break;
            case nameof(CivilianSmall): CivilianSmall = path; break;
            case nameof(ArmyLarge): ArmyLarge = path; break;
            case nameof(ArmySmall): ArmySmall = path; break;
            case nameof(NavyLarge): NavyLarge = path; break;
            case nameof(NavySmall): NavySmall = path; break;
        }
    }

    private void SetPortrait(string what, string? value, Func<CharacterPortraits, string> get, Action<CharacterPortraits, string> set)
    {
        var portraits = _c.Portraits;
        Apply($"Set {what} portrait of {_c.Id}", () => get(portraits), x => set(portraits, x), value?.Trim() ?? "");
    }

    // ---------------- Country leader ----------------

    public bool IsLeader
    {
        get => _c.Leader != null;
        set
        {
            if (value == IsLeader)
                return;
            Apply(value ? $"Make {_c.Id} a country leader" : $"Remove {_c.Id}'s country leader role",
                () => _c.Leader, x => _c.Leader = x, value ? NewLeaderRole() : null);
        }
    }

    // a new leader starts with the sub-ideology set for the country on the Countries page
    private CountryLeaderRole NewLeaderRole()
    {
        var country = _project.FindCountry(_c.CountryTag);
        var sub = country?.InitialLeaderSubIdeology ?? "";
        if (sub.Length == 0 && country != null)
            sub = LeaderIdeologies.For(_project).FirstOrDefault(p => p.Value == country.RulingIdeology).Key ?? "";
        return new CountryLeaderRole { SubIdeology = sub };
    }

    // suggestions for the sub-ideology box: the project's and, for groups it only knows by id, the game's
    public ObservableCollection<string> SubIdeologyOptions { get; } = new();

    // typed freely, so a sub-ideology the mod adds elsewhere can be used too
    public string LeaderSubIdeology
    {
        get => _c.Leader?.SubIdeology ?? "";
        set
        {
            if (_c.Leader is not { } leader)
                return;
            var id = value?.Trim() ?? "";
            if (id.Length > 0 && !GameLists.IsScriptId(id))
            {
                Error = "The sub-ideology may only use letters, digits, underscores, dots and dashes.";
                OnPropertyChanged();
                return;
            }
            Apply($"Set leader ideology of {_c.Id}", () => leader.SubIdeology, x => leader.SubIdeology = x, id);
        }
    }

    public string SubIdeologyGroupHint
    {
        get
        {
            var sub = _c.Leader?.SubIdeology ?? "";
            if (sub.Length == 0)
                return "Pick or type a sub-ideology id.";
            return LeaderIdeologies.GroupOf(_project, sub) is { } group
                ? $"Part of {group}."
                : "Not a known sub-ideology; fine if the mod defines it elsewhere.";
        }
    }

    public string LeaderExpire
    {
        get => _c.Leader?.Expire?.ToString("yyyy.M.d", CultureInfo.InvariantCulture) ?? "";
        set
        {
            if (_c.Leader is not { } leader)
                return;

            value = value?.Trim() ?? "";
            DateOnly? parsed = null;
            if (value.Length > 0)
            {
                if (!DateOnly.TryParseExact(value, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                {
                    Error = "Enter the date as year.month.day, for example 1965.1.1.";
                    OnPropertyChanged();
                    return;
                }
                parsed = date;
            }

            Apply($"Set leader expiry of {_c.Id}", () => leader.Expire, x => leader.Expire = x, parsed);
        }
    }

    public string StartingLeaderHint
    {
        get
        {
            var country = _project.FindCountry(_c.CountryTag);
            if (_c.Leader is not { } leader || country is null || country.RulingIdeology.Length == 0 || leader.SubIdeology.Length == 0)
                return "";

            var ruling = country.RulingIdeology;
            if (LeaderIdeologies.GroupOf(_project, leader.SubIdeology) != ruling)
                return $"{_c.CountryTag} starts with {ruling} in power, so this leader only takes over if the government changes.";

            return _c.RecruitedAtStart || _c.RecruitedByGame
                ? $"{_c.CountryTag} starts with {ruling} in power, so this can be its starting leader."
                : $"Tick Recruited on Basics to make this {_c.CountryTag}'s starting leader.";
        }
    }

    // ---------------- Advisor ----------------

    public bool IsAdvisor
    {
        get => _c.Advisor != null;
        set
        {
            if (value == IsAdvisor)
                return;
            Apply(value ? $"Make {_c.Id} an advisor" : $"Remove {_c.Id}'s advisor role",
                () => _c.Advisor, x => _c.Advisor = x, value ? new AdvisorRole() : null);
        }
    }

    public IReadOnlyList<string> SlotOptions => AdvisorRole.Slots;

    public string? Slot
    {
        get => _c.Advisor?.Slot;
        set
        {
            if (value is null || _c.Advisor is not { } a || value == a.Slot)
                return;

            var commands = new List<IEditCommand>
            {
                new PropertyChangeCommand<string>($"Set advisor slot of {_c.Id}", () => a.Slot, x => a.Slot = x, value),
            };

            // military advisors show in a ledger; the game's own files pick it from the slot
            var ledger = value switch
            {
                "army_chief" => "army",
                "navy_chief" => "navy",
                "air_chief" => "air",
                _ when a.Ledger.Length == 0 && value is "high_command" or "theorist" => "army",
                "political_advisor" => "",
                _ => a.Ledger,
            };
            if (ledger != a.Ledger)
                commands.Add(new PropertyChangeCommand<string>($"Set advisor ledger of {_c.Id}", () => a.Ledger, x => a.Ledger = x, ledger));

            Error = null;
            _project.History.Execute(new CompositeCommand($"Set advisor slot of {_c.Id}", commands));
        }
    }

    public IReadOnlyList<string> LedgerOptions { get; } = new[] { "", "army", "navy", "air" };

    public string? Ledger
    {
        get => _c.Advisor?.Ledger;
        set
        {
            if (value is null || _c.Advisor is not { } a)
                return;
            Apply($"Set advisor ledger of {_c.Id}", () => a.Ledger, x => a.Ledger = x, value);
        }
    }

    public string IdeaToken
    {
        get => _c.Advisor?.IdeaToken ?? "";
        set
        {
            if (_c.Advisor is not { } a)
                return;
            var token = value?.Trim() ?? "";
            if (token.Length > 0 && !GameLists.IsScriptId(token))
            {
                Error = "The idea token may only use letters, digits, underscores, dots and dashes.";
                OnPropertyChanged();
                return;
            }
            Apply($"Set idea token of {_c.Id}", () => a.IdeaToken, x => a.IdeaToken = x, token);
        }
    }

    public string Cost
    {
        get => _c.Advisor?.Cost?.ToString(CultureInfo.InvariantCulture) ?? "";
        set
        {
            if (_c.Advisor is not { } a)
                return;
            var text = value?.Trim() ?? "";
            int? cost = null;
            if (text.Length > 0)
            {
                if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var v))
                {
                    Error = "The cost must be a whole number, 0 or more, or empty for the game's default.";
                    OnPropertyChanged();
                    return;
                }
                cost = v;
            }
            Apply($"Set advisor cost of {_c.Id}", () => a.Cost, x => a.Cost = x, cost);
        }
    }

    public string AllowedScript
    {
        get => _c.Advisor?.AllowedScript ?? "";
        set
        {
            if (_c.Advisor is { } a)
                Apply($"Set advisor 'allowed' of {_c.Id}", () => a.AllowedScript, x => a.AllowedScript = x, Normalize(value));
        }
    }

    public string AvailableScript
    {
        get => _c.Advisor?.AvailableScript ?? "";
        set
        {
            if (_c.Advisor is { } a)
                Apply($"Set advisor 'available' of {_c.Id}", () => a.AvailableScript, x => a.AvailableScript = x, Normalize(value));
        }
    }

    public string AllowedPlaceholder => $"original_tag = {_c.CountryTag}";

    // ---------------- Army ----------------

    public bool IsArmyLeader
    {
        get => _c.ArmyLeader != null;
        set
        {
            if (value == IsArmyLeader)
                return;
            Apply(value ? $"Make {_c.Id} a general" : $"Remove {_c.Id}'s general role",
                () => _c.ArmyLeader, x => _c.ArmyLeader = x, value ? new ArmyLeaderRole() : null);
        }
    }

    public bool IsFieldMarshal
    {
        get => _c.ArmyLeader?.FieldMarshal ?? false;
        set
        {
            if (_c.ArmyLeader is { } a)
                Apply($"Set rank of {_c.Id}", () => a.FieldMarshal, x => a.FieldMarshal = x, value);
        }
    }

    public string ArmySkill { get => Num(_c.ArmyLeader?.Skill); set => SetArmy("skill", value, a => a.Skill, (a, x) => a.Skill = x); }
    public string ArmyAttack { get => Num(_c.ArmyLeader?.Attack); set => SetArmy("attack", value, a => a.Attack, (a, x) => a.Attack = x); }
    public string ArmyDefense { get => Num(_c.ArmyLeader?.Defense); set => SetArmy("defense", value, a => a.Defense, (a, x) => a.Defense = x); }
    public string ArmyPlanning { get => Num(_c.ArmyLeader?.Planning); set => SetArmy("planning", value, a => a.Planning, (a, x) => a.Planning = x); }
    public string ArmyLogistics { get => Num(_c.ArmyLeader?.Logistics); set => SetArmy("logistics", value, a => a.Logistics, (a, x) => a.Logistics = x); }

    private void SetArmy(string what, string? text, Func<ArmyLeaderRole, int> get, Action<ArmyLeaderRole, int> set)
    {
        if (_c.ArmyLeader is not { } a)
            return;
        if (ParseSkill(what, text) is { } v)
            Apply($"Set {what} of {_c.Id}", () => get(a), x => set(a, x), v);
    }

    // ---------------- Navy ----------------

    public bool IsNavyLeader
    {
        get => _c.NavyLeader != null;
        set
        {
            if (value == IsNavyLeader)
                return;
            Apply(value ? $"Make {_c.Id} an admiral" : $"Remove {_c.Id}'s admiral role",
                () => _c.NavyLeader, x => _c.NavyLeader = x, value ? new NavyLeaderRole() : null);
        }
    }

    public string NavySkill { get => Num(_c.NavyLeader?.Skill); set => SetNavy("skill", value, n => n.Skill, (n, x) => n.Skill = x); }
    public string NavyAttack { get => Num(_c.NavyLeader?.Attack); set => SetNavy("attack", value, n => n.Attack, (n, x) => n.Attack = x); }
    public string NavyDefense { get => Num(_c.NavyLeader?.Defense); set => SetNavy("defense", value, n => n.Defense, (n, x) => n.Defense = x); }
    public string NavyManeuvering { get => Num(_c.NavyLeader?.Maneuvering); set => SetNavy("maneuvering", value, n => n.Maneuvering, (n, x) => n.Maneuvering = x); }
    public string NavyCoordination { get => Num(_c.NavyLeader?.Coordination); set => SetNavy("coordination", value, n => n.Coordination, (n, x) => n.Coordination = x); }

    private void SetNavy(string what, string? text, Func<NavyLeaderRole, int> get, Action<NavyLeaderRole, int> set)
    {
        if (_c.NavyLeader is not { } n)
            return;
        if (ParseSkill(what, text) is { } v)
            Apply($"Set {what} of {_c.Id}", () => get(n), x => set(n, x), v);
    }

    // ---------------- Preview ----------------

    public string Preview => CharacterExporter.IsExportable(_c)
        ? CharacterExporter.Preview(_c)
        : "# Not exported yet: give the character a valid id, an owner country and at least one role.";

    // ---------------- Internals ----------------

    private void OnHistoryChanged()
    {
        SyncOptions();
        OnPropertyChanged(string.Empty);
    }

    private void SyncOptions()
    {
        var owners = _project.Countries.Select(c => c.Tag).OrderBy(t => t, StringComparer.Ordinal).ToList();
        if (_c.CountryTag.Length > 0 && !owners.Contains(_c.CountryTag))
            owners.Insert(0, _c.CountryTag);
        Replace(OwnerOptions, owners);

        Replace(SubIdeologyOptions, LeaderIdeologies.For(_project).Keys.ToList());

        // the constructor calls this before the trait lists exist
        LeaderTraits?.Refresh();
        AdvisorTraits?.Refresh();
        ArmyTraits?.Refresh();
        NavyTraits?.Refresh();
    }

    // edited in place so ComboBoxes keep their ItemsSource and selection
    private static void Replace<T>(ObservableCollection<T> target, List<T> wanted)
    {
        if (target.SequenceEqual(wanted))
            return;
        target.Clear();
        foreach (var item in wanted)
            target.Add(item);
    }

    private void Apply<T>(string description, Func<T> get, Action<T> set, T value)
    {
        Error = null;
        if (EqualityComparer<T>.Default.Equals(get(), value))
            return;
        _project.History.Execute(new PropertyChangeCommand<T>(description, get, set, value));
    }

    // the setter binds to the role object of the moment, so undo still works after the role is removed and re-added
    private TraitListViewModel MakeTraits<TRole>(string role, TraitRole kind, Func<TRole?> current,
        Func<TRole, List<string>> get, Action<TRole, List<string>> set) where TRole : class =>
        new(kind, () => _project.GameInstallFolder, () => current() is { } r ? get(r) : null, traits =>
        {
            if (current() is { } r && !get(r).SequenceEqual(traits))
                Apply($"Set {role} traits of {_c.Id}", () => get(r), x => set(r, x), traits);
        });

    private int? ParseSkill(string what, string? text)
    {
        if (int.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) && v is >= 1 and <= 10)
            return v;
        Error = $"The {what} must be a whole number from 1 to 10.";
        OnPropertyChanged(string.Empty);
        return null;
    }

    private static string Num(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";

    private static string Normalize(string? script) => (script ?? "").Replace("\r\n", "\n").Trim();
}
