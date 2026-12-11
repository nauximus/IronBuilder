using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class StartingForcesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hoi4builder-forces-tests-" + Guid.NewGuid().ToString("N"));

    public StartingForcesTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Install => Path.Combine(_root, "hoi4");
    private string ModFolder => Path.Combine(_root, "mod", "test_mod");
    private string Unit(string suffix = "") => File.ReadAllText(Path.Combine(ModFolder, "history", "units", $"TST_test_mod{suffix}.txt"));
    private string History() => File.ReadAllText(Path.Combine(ModFolder, "history", "countries", "TST - Testland.txt"));

    private void Game(string relative, string text) => Write(Install, relative, text);

    private static void Write(string folder, string relative, string text)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // a cut-down install: states 1 (TST: provinces 10, 11, naval base at 10, air base) and 2 (GER: 20)
    private (ModProject Project, Country Country) Project()
    {
        TestGame.WriteNames(Install);
        Game("common/country_tags/00.txt", "GER = \"countries/Germany.txt\"\n");
        Game("history/states/1-Home.txt", "state = { id = 1 name = \"STATE_1\" manpower = 1 state_category = town provinces = { 10 11 }\n" +
            "history = { owner = TST victory_points = { 11 5 } buildings = { air_base = 2 10 = { naval_base = 3 } } } }");
        Game("history/states/2-Away.txt", "state = { id = 2 name = \"STATE_2\" manpower = 1 state_category = town provinces = { 20 } history = { owner = GER } }");
        Game("common/units/all.txt", """
            sub_units = {
                infantry = { group = infantry categories = { category_army } combat_width = 2 manpower = 1000 need = { infantry_equipment = 100 } active = no }
                cavalry = { group = mobile categories = { category_army } combat_width = 2 manpower = 1000 }
                engineer = { group = support categories = { category_army category_divisional_support_battalions } manpower = 300 }
                field_guns = { group = combat_support categories = { category_army category_regimental_support_battalions } }
                destroyer = { map_icon_category = ship need = { ship_hull_light = 1 } }
                carrier = { map_icon_category = ship need = { ship_hull_carrier = 1 } }
                fighter = { land_air_wing_size = 100 need = { fighter_equipment = 1 small_plane_airframe = 1 } }
                cv_cas = { land_air_wing_size = 100 need = { cv_small_plane_cas_airframe = 1 } }
            }
            """);
        Game("common/units/equipment/ships.txt", """
            equipments = {
                ship_hull_light = { is_archetype = yes module_slots = { gun = { required = yes allowed_module_categories = { guns } } rear = { allowed_module_categories = { charges } } front = rear } }
                ship_hull_light_1 = { archetype = ship_hull_light module_slots = inherit }
                ship_hull_light_2 = { archetype = ship_hull_light parent = ship_hull_light_1 module_slots = { gun = inherit front = inherit } }
                destroyer_1 = { archetype = ship_hull_light default_modules = { gun = light_gun front = charge rear = empty gone = light_gun } }
                ship_hull_carrier = { is_archetype = yes }
                ship_hull_carrier_1 = { archetype = ship_hull_carrier }
                carrier_1 = { archetype = ship_hull_carrier }
            }
            """);
        Game("common/units/equipment/planes.txt", """
            duplicate_archetypes = { cv_small_plane_cas_airframe = { archetype = cv_small_plane_airframe variant_name = { cv_small_plane_cas_airframe_1 = cv_CAS_equipment_1 } } }
            equipments = {
                small_plane_airframe = { is_archetype = yes module_slots = { gun = { required = yes allowed_module_categories = { guns } } } }
                small_plane_airframe_0 = { archetype = small_plane_airframe derived_variant_name = fighter_equipment_0 }
                small_plane_airframe_1 = { archetype = small_plane_airframe derived_variant_name = fighter_equipment_1 }
                fighter_equipment = { is_archetype = yes }
                fighter_equipment_0 = { archetype = fighter_equipment }
                cv_small_plane_airframe = { is_archetype = yes }
                cv_small_plane_airframe_0 = { archetype = cv_small_plane_airframe }
                cv_small_plane_airframe_1 = { archetype = cv_small_plane_airframe parent = cv_small_plane_airframe_0 }
            }
            """);
        Game("common/units/equipment/modules/m.txt", "equipment_modules = { light_gun = { category = guns } charge = { category = charges } }");
        Game("common/technologies/t.txt", "technologies = { infantry_weapons = { enable_subunits = { infantry } } hulls = { enable_equipments = {\n# old\nship_hull_light_1 } } }");
        Game("common/units/names_divisions/n.txt", "TST_INF = { name = \"Test\" for_countries = { TST } }");
        Game("history/countries/GER - Germany.txt", "create_equipment_variant = { name = \"Bf\" type = small_plane_airframe_1 modules = { gun = light_gun } }");

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Install;
        var country = new Country("TST", "Testland") { CapitalStateId = 1, RulingIdeology = "neutrality" };
        project.Countries.Add(country);
        return (project, country);
    }

    private static DivisionTemplate Infantry() => new()
    {
        Name = "Infantry", NameGroup = "TST_INF",
        Regiments = { new("infantry", 0, 1), new("infantry", 0, 0), new("infantry", 0, 2) },
        Support = { new("engineer", 0, 0) }, RegimentalSupport = { new("field_guns", 0, 0) },
    };

    // a force with something of everything
    private static void Fill(StartingForces f)
    {
        f.Templates.Add(Infantry());
        f.Divisions.Add(new StartingDivision { Template = "Infantry", Province = 10, Count = 2, Experience = 0.2, Equipment = 0.5 });
        f.Divisions.Add(new StartingDivision { Template = "Infantry", Province = 11, Name = "Guards" });
        f.Fleets.Add(new StartingFleet
        {
            Name = "Home Fleet", NavalBase = 10,
            TaskForces =
            {
                new StartingTaskForce
                {
                    Name = "First",
                    Ships =
                    {
                        new StartingShip { Type = "destroyer", Hull = "ship_hull_light_1", Count = 2 },
                        new StartingShip { Type = "carrier", Hull = "ship_hull_carrier_1", Name = "Sky", Design = "Mine", Pride = true },
                    },
                },
            },
        });
        f.AirWings.Add(new StartingAirWing { Location = "1", Plane = "small_plane_airframe_0", Amount = 50, Name = "First Wing" });
        f.AirWings.Add(new StartingAirWing { Location = "Sky", Plane = "cv_small_plane_cas_airframe_1", Amount = 12 });
        f.LandScript = "instant_effect = { add_stability = 0.1 }";
    }

    private static List<HealthIssue> Issues(ModProject p) => ProjectHealth.Evaluate(p).Issues.Where(i => i.Target?.Area == HealthArea.Forces).ToList();

    // ---------------- Export ----------------

    [Fact]
    public void CountryWithoutForcesExportsNoUnits()
    {
        var (project, _) = Project();
        ModExporter.Export(project);

        Assert.False(Directory.Exists(Path.Combine(ModFolder, "history", "units")));
        Assert.DoesNotContain("oob", History());
        Assert.DoesNotContain("has_dlc", History());
    }

    [Fact]
    public void DivisionsAreWrittenAsTheGameReadsThem()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);

        Assert.StartsWith(CountryExporter.GeneratedMarker, Unit());
        var root = PdxParser.Parse(Unit());
        var template = root.GetBlock("division_template")!;
        Assert.Equal("TST_INF", template.GetString("division_names_group"));
        Assert.Equal(3, template.GetBlock("regiments")!.Entries.Count);
        Assert.Equal(1, template.GetBlock("regimental_support")!.GetBlock("field_guns")!.GetInt("y") + 1);
        Assert.NotNull(template.GetBlock("support")!.GetBlock("engineer"));

        var divisions = root.GetBlock("units")!.FindAll("division").Select(e => (PdxBlock)e.Value).ToList();
        Assert.Equal(3, divisions.Count);
        Assert.Equal(new int?[] { 1, 2 }, divisions.Take(2).Select(d => d.GetBlock("division_name")!.GetInt("name_order")));
        Assert.Equal(10, divisions[0].GetInt("location"));
        Assert.Equal("0.2", divisions[0].GetString("start_experience_factor"));
        Assert.Equal("0.5", divisions[0].GetString("start_equipment_factor"));
        Assert.Equal("Guards", divisions[2].GetString("name"));
        Assert.Null(divisions[2].Find("start_equipment_factor"));
        Assert.NotNull(root.GetBlock("instant_effect"));
        Assert.Contains("set_oob = \"TST_test_mod\"", History());
    }

    [Fact]
    public void UnitFilesStartWithAByteOrderMark()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF },
            File.ReadAllBytes(Path.Combine(ModFolder, "history", "units", "TST_test_mod.txt")).Take(3));
    }

    [Fact]
    public void GivenNumbersAreSkippedByAutomaticOnes()
    {
        var (project, country) = Project();
        country.Forces.Templates.Add(Infantry());
        country.Forces.Divisions.Add(new StartingDivision { Template = "Infantry", Province = 10, Count = 2 });
        country.Forces.Divisions.Add(new StartingDivision { Template = "Infantry", Province = 10, NameOrder = 2 });
        ModExporter.Export(project);

        var orders = PdxParser.Parse(Unit()).GetBlock("units")!.FindAll("division")
            .Select(e => ((PdxBlock)e.Value).GetBlock("division_name")!.GetInt("name_order"));
        Assert.Equal(new int?[] { 1, 3, 2 }, orders);
    }

    [Fact]
    public void DivisionsThatCannotStartAreLeftOut()
    {
        var (project, country) = Project();
        country.Forces.Templates.Add(Infantry());
        country.Forces.Divisions.Add(new StartingDivision { Template = "Gone", Province = 10 });
        country.Forces.Divisions.Add(new StartingDivision { Template = "Infantry" });
        var result = ModExporter.Export(project);

        Assert.Contains(result.Warnings, w => w.StartsWith("2 of TST's divisions"));
        Assert.DoesNotContain("division = {", Unit());
    }

    [Fact]
    public void ShipsAreWrittenForBothNavies()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);

        List<PdxBlock> Ships(string suffix) => PdxParser.Parse(Unit(suffix)).GetBlock("units")!.GetBlock("fleet")!.GetBlock("task_force")!
            .FindAll("ship").Select(e => (PdxBlock)e.Value).ToList();

        var with = Ships("_naval_mtg");
        Assert.Equal(3, with.Count);
        Assert.Equal(new[] { "destroyer 1", "destroyer 2", "Sky" }, with.Select(s => s.GetString("name")));
        Assert.Equal("ship_hull_light_1", with[0].GetBlock("equipment")!.GetBlock("ship_hull_light_1")!.GetString("version_name"));
        Assert.Equal("Mine", with[2].GetBlock("equipment")!.GetBlock("ship_hull_carrier_1")!.GetString("version_name"));
        Assert.Equal("yes", with[2].GetString("pride_of_the_fleet"));

        var without = Ships("_naval_legacy");
        Assert.NotNull(without[0].GetBlock("equipment")!.GetBlock("destroyer_1"));
        Assert.Null(without[0].GetBlock("equipment")!.GetBlock("destroyer_1")!.Find("version_name"));
        Assert.NotNull(without[2].GetBlock("equipment")!.GetBlock("carrier_1"));
        Assert.Equal(10, PdxParser.Parse(Unit("_naval_mtg")).GetBlock("units")!.GetBlock("fleet")!.GetBlock("task_force")!.GetInt("location"));
    }

    [Fact]
    public void HistoryLoadsTheFilesByDlc()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);

        var blocks = PdxParser.Parse(History()).FindAll("if").Select(e => (PdxBlock)e.Value).ToList();
        var navy = blocks.Single(b => b.Find("set_naval_oob") != null);
        Assert.Equal("Man the Guns", navy.GetBlock("limit")!.GetString("has_dlc"));
        Assert.Equal("TST_test_mod_naval_mtg", navy.GetString("set_naval_oob"));
        Assert.Equal("TST_test_mod_naval_legacy", navy.GetBlock("else")!.GetString("set_naval_oob"));
        var air = blocks.Single(b => b.Find("set_air_oob") != null);
        Assert.Equal("By Blood Alone", air.GetBlock("limit")!.GetString("has_dlc"));
        Assert.Equal("TST_test_mod_air_legacy", air.GetBlock("else")!.GetString("set_air_oob"));
    }

    [Fact]
    public void ShipWithoutADesignGetsOneThatFitsItsHull()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);

        var design = PdxParser.Parse(History()).FindAll("if").Select(e => ((PdxBlock)e.Value).GetBlock("create_equipment_variant"))
            .First(v => v?.GetString("type") == "ship_hull_light_1")!;
        Assert.Equal("yes", design.GetString("allow_without_tech"));
        // "gone" isn't one of the hull's slots
        Assert.Equal(new[] { "gun", "front", "rear" }, design.GetBlock("modules")!.Entries.Select(e => e.Key));
        // the one the user named is not made
        Assert.DoesNotContain("ship_hull_carrier_1", History());
    }

    [Fact]
    public void HullDropsSlotsItDoesNotInherit()
    {
        var (project, _) = Project();
        var modules = GameForces.For(project).ShipDesign("destroyer", "ship_hull_light_2")!.Modules;
        Assert.Equal(new[] { "gun", "front" }, modules.Select(m => m.Key));
    }

    [Fact]
    public void PlanesAreWrittenForBothAirForces()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);

        var with = PdxParser.Parse(Unit("_air_bba")).GetBlock("air_wings")!;
        Assert.Equal(50, with.GetBlock("1")!.GetBlock("small_plane_airframe_0")!.GetInt("amount"));
        Assert.Equal("First Wing", with.GetBlock("1")!.GetString("name"));
        Assert.Equal("small_plane_airframe_0", with.GetBlock("1")!.GetBlock("small_plane_airframe_0")!.GetString("version_name"));
        Assert.True(with.Entries.Single(e => e.Key == "Sky").KeyQuoted);

        var without = PdxParser.Parse(Unit("_air_legacy")).GetBlock("air_wings")!;
        Assert.Equal("TST", without.GetBlock("1")!.GetBlock("fighter_equipment_0")!.GetString("owner"));
        Assert.NotNull(without.GetBlock("Sky")!.GetBlock("cv_CAS_equipment_1"));
    }

    [Fact]
    public void OldNamesBecomeTheDlcsOnes()
    {
        var (project, country) = Project();
        country.Forces.AirWings.Add(new StartingAirWing { Location = "1", Plane = "fighter_equipment_0", Amount = 5 });
        ModExporter.Export(project);
        Assert.Contains("small_plane_airframe_0 = {", Unit("_air_bba"));
        Assert.Contains("fighter_equipment_0 = {", Unit("_air_legacy"));
    }

    [Fact]
    public void GameCountryIsSkippedAndSaid()
    {
        var (project, _) = Project();
        var germany = new Country("GER", "Germany");
        germany.Forces.Templates.Add(Infantry());
        project.Countries.Add(germany);
        var result = ModExporter.Export(project);

        Assert.False(File.Exists(Path.Combine(ModFolder, "history", "units", "GER_test_mod.txt")));
        Assert.Contains(result.Warnings, w => w.Contains("GER"));
        Assert.Contains(Issues(project), i => i.Message.StartsWith("GER is one of the game's"));
    }

    [Fact]
    public void StaleUnitFilesLeaveTheMod()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);
        country.Forces = new StartingForces();
        ModExporter.Export(project);

        Assert.Empty(Directory.EnumerateFiles(Path.Combine(ModFolder, "history", "units"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void BadScriptIsLeftOutWithAWarning()
    {
        var (project, country) = Project();
        country.Forces.LandScript = "instant_effect = {";
        var result = ModExporter.Export(project);
        Assert.Contains(result.Warnings, w => w.Contains("extra army script"));
        Assert.DoesNotContain("instant_effect", Unit());
    }

    // ---------------- Saving ----------------

    [Fact]
    public void ForcesAreSavedWithTheProject()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        var file = Path.Combine(_root, "p.json");
        ProjectFile.Save(project, file);
        var loaded = ProjectFile.Load(file).Countries.Single().Forces;

        Assert.Equal(new UnitSlot("infantry", 0, 1), loaded.Templates.Single().Regiments[0]);
        Assert.Equal("Guards", loaded.Divisions[1].Name);
        Assert.True(loaded.Fleets[0].TaskForces[0].Ships[1].Pride);
        Assert.Equal(12, loaded.AirWings[1].Amount);
        Assert.Equal(country.Forces.LandScript, loaded.LandScript);
    }

    [Fact]
    public void ProjectWithoutForcesSavesNothingAndOpens()
    {
        var (project, _) = Project();
        var file = Path.Combine(_root, "p.json");
        ProjectFile.Save(project, file);
        Assert.DoesNotContain("\"Forces\": {", File.ReadAllText(file));
        Assert.True(ProjectFile.Load(file).Countries.Single().Forces.IsEmpty);
    }

    // ---------------- Import ----------------

    [Fact]
    public void ExportedForcesImportBack()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        ModExporter.Export(project);
        var first = Unit() + Unit("_naval_mtg") + Unit("_air_bba") + Unit("_naval_legacy") + Unit("_air_legacy");

        var result = ModImporter.ImportFolder(ModFolder);
        var imported = result.Project.Countries.Single(c => c.Tag == "TST");
        Assert.DoesNotContain(result.Warnings, w => w.Contains("history/units"));
        Assert.DoesNotContain("oob", imported.HistoryScript);
        Assert.Contains("create_equipment_variant", imported.HistoryScript);
        Assert.Equal("instant_effect = { add_stability = 0.1 }", imported.Forces.LandScript.ReplaceLineEndings(" ").Replace("\t", "").Trim());

        // and export the same
        result.Project.GameInstallFolder = Install;
        result.Project.ModId = "test_mod";
        var again = ForcesExporter.BuildFiles(result.Project, imported, new List<string>());
        Assert.Equal(5, again.Count);
        foreach (var file in again.Where(f => !f.RelativePath.EndsWith("TST_test_mod.txt")))
            Assert.Contains(file.Text, first);
    }

    private Country ImportMod(string history, params (string Name, string Text)[] units)
    {
        var mod = Path.Combine(_root, "other");
        Write(mod, "common/country_tags/o.txt", "OTH = \"countries/Other.txt\"");
        Write(mod, "common/countries/Other.txt", "color = { 1 2 3 }");
        Write(mod, "history/countries/OTH - Other.txt", history);
        foreach (var (name, text) in units)
            Write(mod, $"history/units/{name}.txt", text);
        return ModImporter.ImportFolder(mod).Project.Countries.Single(c => c.Tag == "OTH");
    }

    [Fact]
    public void ImportKeepsWhatThePageCannotShow()
    {
        var c = ImportMod("capital = 1\noob = \"OTH_1936\"\n1939.1.1 = { oob = \"OTH_1939\" }\n", ("OTH_1936", """
            division_template = { name = "Guard" template_counter = 5 regiments = { infantry = { x = 0 y = 0 } } }
            units = {
                division = { name = "1st" location = 10 division_template = "Guard" force_equipment_variants = { infantry_equipment_0 = { owner = "OTH" } } }
                something = { else = yes }
            }
            instant_effect = { add_equipment_production = { equipment = { type = infantry_equipment_0 creator = "OTH" } requested_factories = 1 } }
            """));

        Assert.Contains("template_counter = 5", c.Forces.Templates.Single().Script);
        Assert.Equal(10, c.Forces.Divisions.Single().Province);
        Assert.Contains("force_equipment_variants", c.Forces.Divisions.Single().Script);
        Assert.Contains("add_equipment_production", c.Forces.LandScript);
        Assert.Contains("something", c.Forces.LandScript);
        Assert.Contains("OTH_1939", c.HistoryScript);
        Assert.DoesNotContain("OTH_1936", c.HistoryScript);
    }

    [Fact]
    public void ImportReadsTheDlcSwitch()
    {
        var c = ImportMod("""
            capital = 1
            if = { limit = { has_dlc = "Man the Guns" } set_naval_oob = "OTH_mtg" add_stability = 0.1 else = { set_naval_oob = "OTH_old" } }
            if = { limit = { NOT = { has_dlc = "By Blood Alone" } } set_air_oob = "OTH_air" }
            """,
            ("OTH_mtg", """units = { fleet = { name = "F" naval_base = 10 task_force = { name = "T" location = 10 ship = { name = "S" definition = destroyer start_experience_factor = 0.3 equipment = { ship_hull_light_1 = { amount = 1 owner = OTH version_name = "V" } } } } } }"""),
            ("OTH_old", "units = { }"), ("OTH_air", "air_wings = { }"));

        var ship = c.Forces.Ships.Single();
        Assert.Equal(("S", "destroyer", "ship_hull_light_1", "V", 0.3), (ship.Name, ship.Type, ship.Hull, ship.Design, ship.Experience));
        Assert.Equal(0, c.Forces.Fleets[0].TaskForces[0].Location);
        Assert.Contains("add_stability", c.HistoryScript);
        Assert.DoesNotContain("set_naval_oob", c.HistoryScript);
        Assert.Contains("set_air_oob", c.HistoryScript);
    }

    [Fact]
    public void ImportKeepsALoadLineWhoseFileIsMissing()
    {
        var c = ImportMod("capital = 1\nset_oob = \"../secret\"\n");
        Assert.True(c.Forces.IsEmpty);
        Assert.Contains("set_oob", c.HistoryScript);
    }

    [Fact]
    public void ImportReadsSeveralWingsInOnePlace()
    {
        var c = ImportMod("set_air_oob = \"OTH_air\"", ("OTH_air", """
            air_wings = {
                7 = {
                    fighter_equipment_0 = { owner = "OTH" amount = 12 } name = "A"
                    fighter_equipment_0 = { owner = "OTH" amount = 8 creator = "GER" }
                }
                "Ship" = { cv_fighter_equipment_0 = { owner = "OTH" amount = 4 } }
            }
            """));
        Assert.Equal(new[] { ("7", 12, "A"), ("7", 8, ""), ("Ship", 4, "") }, c.Forces.AirWings.Select(w => (w.Location, w.Amount, w.Name)));
        Assert.Contains("creator", c.Forces.AirWings[1].Script);
    }

    // ---------------- Health ----------------

    [Fact]
    public void SoundForcesHaveOnlyTechnologyIssues()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        country.Forces.Fleets[0].TaskForces[0].Ships[1].Design = "";
        country.HistoryScript = "set_technology = { hulls = 1 }";
        country.StartingTechnologies.Add("infantry_weapons");
        Assert.DoesNotContain(Issues(project), i => !i.Message.Contains("no design for"));
    }

    public static TheoryData<string, ForcesPart, Action<StartingForces>> Problems => new()
    {
        { "the template Gone, which it doesn't have", ForcesPart.Divisions, f => f.Divisions.Add(new() { Template = "Gone", Province = 10 }) },
        { "divisions without a province", ForcesPart.Divisions, f => f.Divisions.Add(new() { Template = "Infantry" }) },
        { "province 999, which is sea", ForcesPart.Divisions, f => f.Divisions.Add(new() { Template = "Infantry", Province = 999 }) },
        { "TST doesn't control", ForcesPart.Divisions, f => f.Divisions.Add(new() { Template = "Infantry", Province = 20 }) },
        { "which has no naval base", ForcesPart.Navy, f => f.Fleets[0].NavalBase = 11 },
        { "has no ships", ForcesPart.Navy, f => f.Fleets.Add(new() { Name = "Empty", NavalBase = 10 }) },
        { "the hull ship_hull_odd", ForcesPart.Navy, f => f.Ships.First().Hull = "ship_hull_odd" },
        { "which is for another type", ForcesPart.Navy, f => f.Ships.First().Hull = "ship_hull_carrier_1" },
        { "of the type spaceship", ForcesPart.Navy, f => f.Ships.First().Type = "spaceship" },
        { "the design Mine, which", ForcesPart.Navy, _ => { } },
        { "doesn't start with its technology (hulls)", ForcesPart.Navy, _ => { } },
        { "2 ships called Sky", ForcesPart.Navy, f => { f.Ships.First().Name = "Sky"; f.Ships.First().Count = 1; } },
        { "which it doesn't control", ForcesPart.Air, f => f.AirWings[0].Location = "2" },
        { "state 99, which doesn't exist", ForcesPart.Air, f => f.AirWings[0].Location = "99" },
        { "the carrier Sea, which it doesn't have", ForcesPart.Air, f => f.AirWings[1].Location = "Sea" },
        { "more planes in", ForcesPart.Air, f => f.AirWings[0].Amount = 401 },
        { "of odd_plane, which the game doesn't have", ForcesPart.Air, f => f.AirWings[0].Plane = "odd_plane" },
        { "uses wizard, which is not a unit type", ForcesPart.Templates, f => f.Templates[0].Regiments.Add(new("wizard", 1, 0)) },
        { "uses engineer as a battalion", ForcesPart.Templates, f => f.Templates[0].Regiments.Add(new("engineer", 1, 0)) },
        { "larger than the division designer", ForcesPart.Templates, f => f.Templates[0].Regiments.Add(new("infantry", 5, 0)) },
        { "more than 5 support", ForcesPart.Templates, f => f.Templates[0].Support.Add(new("engineer", 0, 5)) },
        { "needs 3 battalions", ForcesPart.Templates, f => f.Templates[0].Regiments.RemoveAt(0) },
        { "has no battalions", ForcesPart.Templates, f => f.Templates[0].Regiments.Clear() },
        { "2 division templates called Infantry", ForcesPart.Templates, f => f.Templates.Add(Infantry()) },
        { "doesn't start with its technology (infantry_weapons)", ForcesPart.Templates, _ => { } },
        { "extra navy script does not parse", ForcesPart.Script, f => f.NavalScript = "a = {" },
    };

    [Theory]
    [MemberData(nameof(Problems))]
    public void HealthFindsTheProblem(string message, ForcesPart part, Action<StartingForces> spoil)
    {
        var (project, country) = Project();
        Fill(country.Forces);
        spoil(country.Forces);
        var issue = Issues(project).FirstOrDefault(i => i.Message.Contains(message));
        Assert.True(issue != null, string.Join("\n", Issues(project).Select(i => i.Message)));
        Assert.Equal(part, issue!.Target!.ForcesPart);
        Assert.Equal("TST", issue.Target.CountryTag);
    }

    [Fact]
    public void HealthSeesAnAirBaseRemovedByTheProject()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        var state = BaseGameIndex.For(project).States[2];
        country.Forces.AirWings[0].Location = "2";
        project.StateEdits[2] = new StateOwnership("TST", null, [], []);
        Assert.Contains(Issues(project), i => i.Message.Contains("which has no air base"));
        Assert.Equal("GER", state.Owner);
    }

    [Fact]
    public void HealthWarnsOfALoadLineInTheScript()
    {
        var (project, country) = Project();
        Fill(country.Forces);
        country.HistoryScript = "1939.1.1 = { set_oob = \"a\" }\nset_naval_oob = \"b\"";
        Assert.Contains(Issues(project), i => i.Message.Contains("has set_naval_oob"));
        Assert.DoesNotContain(Issues(project), i => i.Message.Contains("has set_oob"));
    }

    [Fact]
    public void NoInstallMeansNoComplaintsAboutTheGame()
    {
        var project = new ModProject();
        var country = new Country("TST", "Testland");
        Fill(country.Forces);
        project.Countries.Add(country);
        Assert.DoesNotContain(Issues(project), i => i.Message.Contains("the game doesn't have") || i.Message.Contains("province"));
    }
}
