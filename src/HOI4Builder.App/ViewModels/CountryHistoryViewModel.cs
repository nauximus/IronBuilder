using CommunityToolkit.Mvvm.ComponentModel;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;

namespace HOI4Builder.App.ViewModels;

// History tab: hand-written history script for anything the forms don't cover,
// and a preview of the whole history file export writes.
public sealed partial class CountryHistoryViewModel : CountryTabViewModel
{
    private readonly ModProject _project;

    public CountryHistoryViewModel(Country country, ModProject project) : base(country, project.History)
    {
        _project = project;
        _draft = country.HistoryScript;
        UpdateStatus();
        UpdatePreview();
    }

    // What is in the editor. It is checked as you type and saved (as one undo step)
    // when the editor loses focus, see Commit.
    [ObservableProperty]
    private string _draft;

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _scriptIsValid = true;
    [ObservableProperty] private string _preview = "";

    public string PreviewTitle => $"history/countries/{CountryExporter.FileNameFor(Country)}";

    partial void OnDraftChanged(string value) => UpdateStatus();

    public void Commit() =>
        Apply($"Edit {Country.Tag}'s extra history script", () => Country.HistoryScript,
            x => Country.HistoryScript = x, (Draft ?? "").Replace("\r\n", "\n"));

    protected override void OnHistoryChanged()
    {
        // undo/redo may have changed the script; don't overwrite unsaved typing otherwise
        if (Country.HistoryScript != (Draft ?? "").Replace("\r\n", "\n"))
            Draft = Country.HistoryScript;

        UpdatePreview();
        base.OnHistoryChanged();
    }

    private void UpdateStatus()
    {
        if (string.IsNullOrWhiteSpace(Draft))
        {
            ScriptIsValid = true;
            Status = "For anything the other tabs don't cover; it is added at the end of the history file.";
            return;
        }

        ScriptIsValid = PdxParser.TryParse(Draft, out _, out var error);
        Status = ScriptIsValid ? "Script is valid; it is added at the end of the history file." : $"Not valid, so export leaves it out: {error!.Message}";
    }

    private void UpdatePreview() => Preview = CountryExporter.PreviewHistory(_project, Country);
}
