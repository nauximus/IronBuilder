using System.Collections.Generic;
using System.Threading;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;

namespace HOI4Builder.App.ViewModels.Navigation;

public static class NavigationCatalog
{
    public static IReadOnlyList<NavMode> Build(ModProject? project, CountrySelection? selection)
    {
        var modes =  new[]
        {
            new NavMode("Mod editors", new[]
            {
                new NavSection("Project", new[]
                {
                    project is null
                        ? Placeholder("overview", "Overview", "Project setup - status")
                        : new NavPage("overview", "Overview", "Project setup - status", new OverviewViewModel(project)),
                    Placeholder("planning", "Planning", "Project boards, notes"),
                    Placeholder("gameplay-connections", "Gameplay connections", "Activations, requirements & missing links"),
                    Placeholder("debug-tool", "Debug", "Live testing, logs & help"),
                }),
                new NavSection("World Setup", new[]
                {
                    project is null || selection is null ? Placeholder("countries", "Countries", "Custom & base game")
                        : new NavPage("countries", "Countries", "Custom & base game",
                            new CountriesViewModel(project, selection)),
                    project is null
                        ? Placeholder("map-states", "Map & states", "State owners, cores & claims")
                        : new NavPage("map-states", "Map & states", "State owners, cores & claims",
                            new MapStatesViewModel(project)),
                    project is null
                        ? Placeholder("map-editor", "Map Editor", "Maps, state owners, cores")
                        : new NavPage("map-editor", "Map Editor", "Maps, state owners, cores",
                            new MapEditorViewModel(project)),
                    project is null
                        ? Placeholder("game-setup", "Game setup", "Scenarios & featured countries")
                        : new NavPage("game-setup", "Game setup", "Scenarios & featured countries",
                            new GameSetupViewModel(project)),
                    Placeholder("generic-content", "Generic content", "Fallback names & countries")
                }),
                new NavSection("Politics", new[]
                {
                    project is null
                        ? Placeholder("ideologies", "Ideologies", "Groups & subtypes")
                        : new NavPage("ideologies", "Ideologies", "Groups & subtypes", new IdeologiesViewModel(project)),
                    project is null || selection is null
                        ? Placeholder("factions", "Factions", "Political factions & goals")
                        : new NavPage("factions", "Factions", "Political factions & goals", new FactionsViewModel(project, selection)),
                    project is null || selection is null
                        ? Placeholder("balance-of-power", "Balance of power", "Sides, decisions")
                        : new NavPage("balance-of-power", "Balance of power", "Sides, decisions",
                            new BalancesViewModel(project, selection)),
                    project is null
                        ? Placeholder("custom-laws", "Custom laws", "Law groups, benefits & costs")
                        : new NavPage("custom-laws", "Custom laws", "Law groups, benefits & costs", new LawsViewModel(project)),
                }),
                new NavSection("Country", new[]
                {
                    project is null || selection is null ?
                        Placeholder("focus-tree", "Focus tree", "Visual node editor")
                        : new NavPage("focus-tree", "Focus tree", "Visual node editor",
                            new FocusEditorViewModel(project, selection)),
                    project is null || selection is null
                        ? Placeholder("characters", "Characters", "Leaders & advisors")
                        : new NavPage("characters", "Characters", "Leaders & advisors",
                            new CharactersViewModel(project, selection)),
                    Placeholder("traits", "Traits", "Political & commander traits"),
                    project is null || selection is null
                        ? Placeholder("national-spirits", "National spirits", "Ideas & modifiers")
                        : new NavPage("national-spirits", "National spirits", "Ideas & modifiers",
                            new SpiritsViewModel(project, selection)),
                    project is null
                        ? Placeholder("events", "Events", "Country & news events")
                        : new NavPage("events", "Events", "Country & news events",
                            new EventsViewModel(project)),
                    project is null || selection is null
                        ? Placeholder("decisions", "Decisions", "Categories & decisions")
                        : new NavPage("decisions", "Decisions", "Categories & decisions",
                            new DecisionsViewModel(project, selection)),
                }),
                new NavSection("Military & Industry", new[]
                {
                    project is null || selection is null
                        ? Placeholder("starting-forces", "Starting forces", "Divisions, air wings & fleets")
                        : new NavPage("starting-forces", "Starting forces", "Divisions, air wings & fleets",
                            new ForcesViewModel(project, selection)),
                    project is null
                        ? Placeholder("technologies", "Technologies", "Research tree")
                        : new NavPage("technologies", "Technologies", "Research tree",
                            new TechnologiesViewModel(project)),
                    project is null || selection is null
                        ? Placeholder("equipment", "Equipment", "Archetypes & variants")
                        : new NavPage("equipment", "Equipment", "Archetypes & variants",
                            new EquipmentViewModel(project, selection)),
                    Placeholder("resources", "Resources", "Strategic resources & state deposits"),
                    Placeholder("intelligence", "Intelligence", "Agencies, operatives & operations"),
                }),
                new NavSection("AI & Systems", new[]
                {
                    Placeholder("ai-strategy", "AI strategy", "Diplomacy, production & focus plans"),
                    Placeholder("peace-deal-ai", "Peace deal AI", ""),
                    Placeholder("advanced-systems", "Advanced systems", "Reusable scripts & on-actions"),
                }),
                new NavSection("Project files", new[]
                {
                    project is null
                        ? Placeholder("localisation", "Localisation", "Translation table & languages")
                        : new NavPage("localisation", "Localisation", "Translation table & languages",
                            new LocalisationViewModel(project)),
                    Placeholder("mod-files", "Mod files", "Create, edit & preserve every file"),
                    Placeholder("coverage-matrix", "Coverage matrix", "Supported & missing"),
                }),
            }),

            new NavMode("Builders", new[]
            {
                new NavSection("Interfaces & Layouts", new[]
                {
                    Placeholder("gui-builder", "GUI builder", "Buttons, windows & dashboards inside the game"),
                    Placeholder("diplomacy-ui", "Diplomacy UI", "Country panel & diplomatic actions"),
                    Placeholder("focus-inlays", "Focus inlays", "Council artwork & panels"),
                    Placeholder("super-events", "Super events", "Scripted-GUI cinematics"),
                }),
                new NavSection("Gameplay Systems", new[]
                {
                    Placeholder("civil-wars", "Civil wars & uprisings", "Sides, forces & victory effects"),
                    Placeholder("formable-nations", "Formable nations", "Territory, identity & forces"),
                    Placeholder("political-coalitions", "Political coalitions", "Partners, concessions & confidence"),
                }),
                new NavSection("Artwork & Audio", new[]
                {
                    Placeholder("portrait-studio", "Portrait studio", "HOI4 character portraits"),
                    Placeholder("gfx-builder", "GFX builder", "Focus & spirit artwork"),
                    Placeholder("music-stations", "Music stations", "Custom radio stations & songs"),
                    Placeholder("map-graphics", "Map graphics", "Terrain, water, borders & shaders"),
                }),
            }),
        };

        if (project is null)
        {
            foreach (var mode in modes)
                foreach (var section in mode.Sections)
                    foreach (var page in section.Pages)
                        page.IsEnabled = section.Title == "Project";
        }

        return modes;
    }

    private static NavPage Placeholder(string id, string title, string subtitle) =>
        new(id, title, subtitle, new PlaceholderEditorViewModel(title));
}