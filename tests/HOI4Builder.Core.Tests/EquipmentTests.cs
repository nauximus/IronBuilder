using HOI4Builder.Core.Editing;
using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Projects;
using HOI4Builder.Core.Script;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class EquipmentTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "hoi4builder-equipment-tests-" + Guid.NewGuid().ToString("N"));

    public EquipmentTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        GameForces.ClearCache();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Install => Path.Combine(_root, "hoi4");
    private string ModFolder => Path.Combine(_root, "mod", "test_mod");
    private string Mod(string relative) => File.ReadAllText(Path.Combine(ModFolder, relative));
    private bool ModHas(string relative) => File.Exists(Path.Combine(ModFolder, relative));
    private string History() => Mod("history/countries/TST - Testland.txt");

    private static void Write(string folder, string relative, string text)
    {
        var path = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private const string Infantry = """
        # All infantry equipment
        equipments = {
        	infantry_equipment = {
        		year = 1936
        		is_archetype = yes
        		picture = archetype_infantry_equipment
        		type = infantry
        		reliability = 0.9
        		defense = 20
        		soft_attack = 3
        		build_cost_ic = 0.43
        		resources = { steel = 2 }
        	}
        	# Regular infantry  1936
        	infantry_equipment_1 = {
        		year = 1936
        		archetype = infantry_equipment
        		defense = 22
        		soft_attack = 6
        	}
        }
        """;

    // a cut-down install: infantry equipment, a ship hull with slots, a tank chassis and an old destroyer
    private (ModProject Project, Country Country) Project()
    {
        TestGame.WriteNames(Install);
        Write(Install, "common/country_tags/00.txt", "GER = \"countries/Germany.txt\"\n");
        Write(Install, "common/resources/00_resources.txt", "resources = { steel = { icon_frame = 2 } oil = { icon_frame = 1 } }");
        Write(Install, "common/units/equipment/infantry.txt", Infantry);
        Write(Install, "common/units/equipment/ships.txt", """
            equipments = {
                ship_hull_light = { is_archetype = yes type = screen_ship upgrades = { ship_engine_upgrade }
                    module_slots = { fixed_gun = { required = yes allowed_module_categories = { guns } } rear = { allowed_module_categories = { charges } } front = rear } }
                ship_hull_light_1 = { archetype = ship_hull_light module_slots = inherit }
                ship_hull_light_2 = { archetype = ship_hull_light parent = ship_hull_light_1 module_slots = { fixed_gun = inherit front = inherit } }
                destroyer = { is_archetype = yes type = screen_ship upgrades = { ship_gun_upgrade } }
                destroyer_1 = { archetype = destroyer }
            }
            """);
        Write(Install, "common/units/equipment/tanks.txt", """
            equipments = {
                light_tank_chassis = { is_archetype = yes type = { armor } module_slots = { main = { required = yes allowed_module_categories = { tank_gun } } } }
                light_tank_chassis_1 = { archetype = light_tank_chassis }
            }
            """);
        Write(Install, "common/units/equipment/modules/m.txt",
            "equipment_modules = { limit = { has_dlc = \"Man the Guns\" } light_gun = { category = guns } charge = { category = charges } small_cannon = { category = tank_gun } }");
        Write(Install, "common/units/equipment/upgrades/u.txt", "upgrades = { ship_engine_upgrade = { max_level = 5 } ship_gun_upgrade = { max_level = 5 } }");
        Write(Install, "common/technologies/t.txt", """
            technologies = {
                infantry_weapons = { enable_equipments = { infantry_equipment_1 } }
                hulls = { enable_equipments = { ship_hull_light_1 } enable_equipment_modules = { light_gun } }
                old_destroyers = { enable_equipments = { destroyer_1 } }
                tanks = { enable_equipments = { light_tank_chassis_1 } }
            }
            """);

        var project = ModProject.CreateNew("Test Mod", "test_mod", "1.19.*", Path.Combine(_root, "mod"));
        project.GameInstallFolder = Install;
        var country = new Country("TST", "Testland") { CapitalStateId = 1, RulingIdeology = "neutrality" };
        project.Countries.Add(country);
        GameForces.ClearCache();
        return (project, country);
    }

    private static EquipmentType Rifle()
    {
        var item = new EquipmentType { Id = "tst_rifle_1", Name = "Test Rifle", ShortName = "Rifle" };
        item.Body = PdxParser.Parse("year = 1938\narchetype = infantry_equipment\nparent = infantry_equipment_1\nsoft_attack = 8\n");
        return item;
    }

    private static List<HealthIssue> Issues(ModProject p) => ProjectHealth.Evaluate(p).Issues.Where(i => i.Target.Area == HealthArea.Equipment).ToList();

    // ---------------- Export ----------------

    [Fact]
    public void ProjectWithoutEquipmentExportsNoEquipment()
    {
        var (project, _) = Project();
        ModExporter.Export(project);

        Assert.False(Directory.Exists(Path.Combine(ModFolder, "common", "units")));
        Assert.False(ModHas("localisation/english/test_mod_equipment_l_english.yml"));
        Assert.False(ModHas("interface/test_mod_equipment.gfx"));
        Assert.DoesNotContain("create_equipment_variant", History());
    }

    [Fact]
    public void OwnEquipmentIsWrittenWithItsTexts()
    {
        var (project, _) = Project();
        var rifle = Rifle();
        rifle.Description = "A better rifle.";
        project.Equipment.Add(rifle);
        ModExporter.Export(project);

        var text = Mod("common/units/equipment/test_mod_equipment.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker, text);
        var root = PdxParser.Parse(text);
        var block = root.GetBlock("equipments")!.GetBlock("tst_rifle_1")!;
        Assert.Equal("infantry_equipment", block.GetString("archetype"));
        Assert.Equal("8", block.GetString("soft_attack"));

        var texts = Mod("localisation/english/test_mod_equipment_l_english.yml");
        Assert.Contains("tst_rifle_1:0 \"Test Rifle\"", texts);
        Assert.Contains("tst_rifle_1_short:0 \"Rifle\"", texts);
        Assert.Contains("tst_rifle_1_desc:0 \"A better rifle.\"", texts);
        // the game's own files are left alone
        Assert.False(ModHas("common/units/equipment/infantry.txt"));
    }

    [Fact]
    public void ShortNameFallsBackToTheName()
    {
        var (project, _) = Project();
        var rifle = Rifle();
        rifle.ShortName = "";
        project.Equipment.Add(rifle);
        ModExporter.Export(project);

        Assert.Contains("tst_rifle_1_short:0 \"Test Rifle\"", Mod("localisation/english/test_mod_equipment_l_english.yml"));
    }

    [Fact]
    public void ChangedGameEquipmentReplacesItsWholeFile()
    {
        var (project, _) = Project();
        var game = EquipmentType.Read("infantry_equipment_1", GameForces.Base(project).Equipment("infantry_equipment_1")!.Body, isGame: true);
        ItemScript.SetField(game, "soft_attack", "7", "").Do();
        project.Equipment.Add(game);
        var result = ModExporter.Export(project);

        var text = Mod("common/units/equipment/infantry.txt");
        Assert.StartsWith(CountryExporter.GeneratedMarker, text);
        Assert.Contains("# All infantry equipment", text);
        Assert.Contains("# Regular infantry  1936", text);
        var blocks = PdxParser.Parse(text).GetBlock("equipments")!;
        Assert.Equal("7", blocks.GetBlock("infantry_equipment_1")!.GetString("soft_attack"));
        Assert.Equal("3", blocks.GetBlock("infantry_equipment")!.GetString("soft_attack"));
        Assert.Contains(result.Warnings, w => w.Contains("is written whole") && w.Contains("infantry_equipment_1"));
        // its name is the game's, so no text is written for it
        Assert.False(ModHas("localisation/english/test_mod_equipment_l_english.yml"));
        Assert.False(ModHas("common/units/equipment/test_mod_equipment.txt"));
    }

    [Fact]
    public void ReplacedFileIsRetiredWhenTheChangeGoes()
    {
        var (project, _) = Project();
        var game = EquipmentType.Read("infantry_equipment_1", GameForces.Base(project).Equipment("infantry_equipment_1")!.Body, isGame: true);
        ItemScript.SetField(game, "soft_attack", "7", "").Do();
        project.Equipment.Add(game);
        ModExporter.Export(project);
        Assert.True(ModHas("common/units/equipment/infantry.txt"));

        project.Equipment.Clear();
        ModExporter.Export(project);

        Assert.False(ModHas("common/units/equipment/infantry.txt"));
        Assert.Empty(Directory.EnumerateFiles(ModFolder, "*.bak", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(ExportBackup.FolderFor(ModFolder), "common", "units", "equipment", "infantry.txt")));
    }

    [Fact]
    public void PictureFromThisComputerGetsASprite()
    {
        var (project, _) = Project();
        var image = Path.Combine(_root, "rifle.png");
        File.WriteAllBytes(image, new byte[] { 1, 2, 3 });
        var rifle = Rifle();
        rifle.Image = image;
        project.Equipment.Add(rifle);
        ModExporter.Export(project);

        Assert.Contains("GFX_tst_rifle_1_medium", Mod("interface/test_mod_equipment.gfx"));
        Assert.True(ModHas("gfx/interface/equipment/test_mod/tst_rifle_1.png"));
        Assert.Equal("tst_rifle_1", PdxParser.Parse(Mod("common/units/equipment/test_mod_equipment.txt")).GetBlock("equipments")!.GetBlock("tst_rifle_1")!.GetString("picture"));
    }

    // ---------------- Variants ----------------

    [Fact]
    public void VariantsAreWrittenAfterTechnologiesUnderTheirDlc()
    {
        var (project, country) = Project();
        country.StartingTechnologies.AddRange(new[] { "hulls", "old_destroyers" });
        project.Equipment.Add(Rifle());
        country.Variants.Add(new EquipmentVariant
        {
            Type = "ship_hull_light_1", Name = "Type 34", Obsolete = true,
            Modules = { new("fixed_gun", "light_gun"), new("rear", "charge") },
        });
        country.Variants.Add(new EquipmentVariant { Type = "destroyer_1", Name = "Old Type", Upgrades = { new("ship_gun_upgrade", 2) } });
        country.Variants.Add(new EquipmentVariant { Type = "tst_rifle_1", Name = "Model 38", WithoutTech = true, Script = "design_team = mio:TST_works" });
        ModExporter.Export(project);

        var history = History();
        Assert.True(history.IndexOf("set_technology", StringComparison.Ordinal) < history.IndexOf("create_equipment_variant", StringComparison.Ordinal));
        var root = PdxParser.Parse(history);
        var free = root.FindAll("create_equipment_variant").Select(e => (PdxBlock)e.Value).Single();
        Assert.Equal("Model 38", free.GetString("name"));
        Assert.Equal("yes", free.GetString("allow_without_tech"));
        Assert.Equal("mio:TST_works", free.GetString("design_team"));

        var ifs = root.FindAll("if").Select(e => (PdxBlock)e.Value).ToList();
        var mtg = ifs.Single(b => b.GetBlock("limit")!.GetString("has_dlc") == "Man the Guns");
        var hull = mtg.GetBlock("create_equipment_variant")!;
        Assert.Equal("ship_hull_light_1", hull.GetString("type"));
        Assert.Equal("light_gun", hull.GetBlock("modules")!.GetString("fixed_gun"));
        Assert.Equal("yes", hull.GetString("obsolete"));
        var old = ifs.Single(b => b.GetBlock("limit")!.GetBlock("NOT")?.GetString("has_dlc") == "Man the Guns");
        Assert.Equal("2", old.GetBlock("create_equipment_variant")!.GetBlock("upgrades")!.GetString("ship_gun_upgrade"));
        Assert.Empty(Issues(project));
    }

    [Fact]
    public void BaseGameCountryVariantsAreNotExported()
    {
        var (project, _) = Project();
        var ger = new Country("GER", "Germany");
        ger.Variants.Add(new EquipmentVariant { Type = "light_tank_chassis_1", Name = "Panzer", Modules = { new("main", "small_cannon") } });
        project.Countries.Add(ger);
        ModExporter.Export(project);

        Assert.False(ModHas("history/countries/GER - Germany.txt"));
        Assert.Contains(Issues(project), i => i.Message.Contains("GER is one of the game's countries") && i.Target.CountryTag == "GER");
    }

    [Fact]
    public void VariantsWithProblemsAreLeftOut()
    {
        var (project, country) = Project();
        country.Variants.Add(new EquipmentVariant { Type = "ship_hull_light_1", Name = "" });
        country.Variants.Add(new EquipmentVariant { Type = "no_such_hull", Name = "Ghost" });
        country.Variants.Add(new EquipmentVariant { Type = "destroyer_1", Name = "Bad", Script = "a = {" });
        var result = ModExporter.Export(project);

        Assert.DoesNotContain("create_equipment_variant", History());
        Assert.Contains(result.Warnings, w => w.Contains("has no name"));
        Assert.Contains(result.Warnings, w => w.Contains("no_such_hull"));
        Assert.Contains(result.Warnings, w => w.Contains("does not parse"));
    }

    // ---------------- Health ----------------

    [Fact]
    public void ModulesAreCheckedAgainstTheSlots()
    {
        var (project, country) = Project();
        country.StartingTechnologies.Add("hulls");
        country.Variants.Add(new EquipmentVariant
        {
            Type = "ship_hull_light_2", Name = "Wrong",
            Modules = { new("rear", "charge"), new("front", "light_gun"), new("side", "charge") },
        });
        var issues = Issues(project).Select(i => i.Message).ToList();

        Assert.Contains(issues, m => m.Contains("light_gun does not fit the slot front"));
        Assert.Contains(issues, m => m.Contains("has no slot side"));
        Assert.Contains(issues, m => m.Contains("has no slot rear"));        // ship_hull_light_2 keeps only fixed_gun and front
        Assert.Contains(issues, m => m.Contains("the slot fixed_gun must be filled"));
        Assert.All(Issues(project), i => Assert.Equal(0, i.Target.VariantIndex));
    }

    [Fact]
    public void SlotsFollowInheritUpTheParent()
    {
        var (project, _) = Project();

        Assert.Equal(new[] { "fixed_gun", "rear", "front" }, ProjectEquipment.Slots(project, "ship_hull_light_1").Select(s => s.Name));
        Assert.Equal(new[] { "fixed_gun", "front" }, ProjectEquipment.Slots(project, "ship_hull_light_2").Select(s => s.Name));
        Assert.Equal(new[] { "charges" }, ProjectEquipment.Slots(project, "ship_hull_light_2")[1].Categories);
        Assert.True(ProjectEquipment.Slots(project, "ship_hull_light_1")[0].Required);
        Assert.Equal(new[] { "light_gun" }, ProjectEquipment.ModulesFor(project, ProjectEquipment.Slots(project, "ship_hull_light_1")[0]));
    }

    [Fact]
    public void MissingTechnologiesAreReported()
    {
        var (project, country) = Project();
        country.Variants.Add(new EquipmentVariant { Type = "ship_hull_light_1", Name = "Type 34", Modules = { new("fixed_gun", "light_gun") } });
        var issues = Issues(project).Select(i => i.Message).ToList();
        Assert.Contains(issues, m => m.Contains("doesn't start with a technology for ship_hull_light_1 (hulls)"));
        Assert.Contains(issues, m => m.Contains("technologies for light_gun"));

        country.Variants[0].WithoutTech = true;
        Assert.Empty(Issues(project));
    }

    [Fact]
    public void UpgradesAreChecked()
    {
        var (project, country) = Project();
        country.StartingTechnologies.Add("old_destroyers");
        country.Variants.Add(new EquipmentVariant { Type = "destroyer_1", Name = "Old", Upgrades = { new("ship_gun_upgrade", 9), new("ship_engine_upgrade", 1) } });
        var issues = Issues(project).Select(i => i.Message).ToList();

        Assert.Contains(issues, m => m.Contains("ship_gun_upgrade at level 9; it goes from 0 to 5"));
        Assert.Contains(issues, m => m.Contains("ship_engine_upgrade, which destroyer_1 can't have"));
    }

    [Fact]
    public void EquipmentTypesAreChecked()
    {
        var (project, _) = Project();
        var rifle = Rifle();
        project.Equipment.Add(rifle);
        Assert.DoesNotContain(Issues(project), i => i.Severity == HealthSeverity.Error);
        Assert.Contains(Issues(project), i => i.Message.Contains("No technology unlocks tst_rifle_1"));

        ItemScript.SetField(rifle, "archetype", "nothing_like_it", "").Do();
        ItemScript.SetField(rifle, "parent", "no_parent", "").Do();
        EquipmentType.SetResources(rifle, new[] { ("steel", "1"), ("unobtainium", "2") }, "").Do();
        project.Equipment.Add(new EquipmentType { Id = "tst_rifle_1", Name = "Twice" });
        project.Equipment.Add(new EquipmentType { Id = "infantry_equipment_1", Name = "Clash" });
        var messages = Issues(project).Select(i => i.Message).ToList();

        Assert.Contains(messages, m => m.Contains("archetype nothing_like_it"));
        Assert.Contains(messages, m => m.Contains("improves on no_parent"));
        Assert.Contains(messages, m => m.Contains("resource unobtainium"));
        Assert.Contains(messages, m => m.Contains("used more than once"));
        Assert.Contains(messages, m => m.Contains("The game already has equipment infantry_equipment_1"));
        Assert.Contains(Issues(project), i => i.Target.EquipmentId == "tst_rifle_1");
    }

    [Fact]
    public void ValuesComeFromTheArchetypeWhenNotItsOwn()
    {
        var (project, _) = Project();
        project.Equipment.Add(Rifle());

        Assert.Equal(("8", "tst_rifle_1"), ProjectEquipment.Value(project, "tst_rifle_1", "soft_attack"));
        Assert.Equal(("0.9", "infantry_equipment"), ProjectEquipment.Value(project, "tst_rifle_1", "reliability"));
        Assert.Null(ProjectEquipment.Value(project, "tst_rifle_1", "naval_speed"));
        Assert.Equal(EquipmentCategory.Land, ProjectEquipment.CategoryOf(project, "tst_rifle_1"));
        Assert.Equal(EquipmentCategory.Naval, ProjectEquipment.CategoryOf(project, "destroyer_1"));
        Assert.Equal(EquipmentCategory.Armour, ProjectEquipment.CategoryOf(project, "light_tank_chassis_1"));
        Assert.Equal(ProjectEquipment.ArmourDlc, ProjectEquipment.DesignerDlc(project, "light_tank_chassis_1"));
        Assert.Null(ProjectEquipment.DesignerDlc(project, "tst_rifle_1"));
    }

    // ---------------- Script rows ----------------

    [Fact]
    public void EquipmentRowsReadAndWriteTheirScript()
    {
        var has = ScriptRowCatalog.Triggers.First(t => t.Id == "has_equipment");
        var entry = PdxParser.Parse("has_equipment = { infantry_equipment > 1000 }").Entries[0];
        Assert.Equal(new[] { "infantry_equipment", ">", "1000" }, has.Read(entry));
        Assert.Equal(new[] { "infantry_equipment", "<", "5" }, has.Read(has.Build(new[] { "infantry_equipment", "<", "5" })));
        Assert.Contains("infantry_equipment < 5", Text(has.Build(new[] { "infantry_equipment", "<", "5" })));
        Assert.Equal(ScriptFieldKind.Equipment, ScriptRowCatalog.FieldFor("add_equipment_to_stockpile", "type")?.Kind);
        Assert.Equal(ScriptFieldKind.Equipment, ScriptRowCatalog.FieldFor(null, "has_design_based_on")?.Kind);
    }

    private static string Text(PdxEntry entry)
    {
        var root = new PdxBlock();
        root.Entries.Add(entry);
        return PdxWriter.Write(root).TrimEnd('\n');
    }

    [Fact]
    public void UnknownEquipmentInScriptIsReported()
    {
        var (project, _) = Project();
        var category = new DecisionCategory { Id = "tst_cat", Name = "Cat" };
        var decision = new Decision { Id = "tst_buy", Name = "Buy" };
        decision.Body = PdxParser.Parse("complete_effect = { add_equipment_to_stockpile = { type = laser_rifle amount = 10 } add_equipment_to_stockpile = { type = tst_rifle_1 amount = 10 } }");
        category.Decisions.Add(decision);
        project.DecisionCategories.Add(category);
        project.Equipment.Add(Rifle());

        var messages = ProjectHealth.Evaluate(project).Issues.Select(i => i.Message).ToList();
        Assert.Contains(messages, m => m.Contains("laser_rifle"));
        Assert.DoesNotContain(messages, m => m.Contains("the equipment tst_rifle_1"));
    }

    // ---------------- Renaming ----------------

    [Fact]
    public void RenamingFollowsIntoParentsTechnologiesAndVariants()
    {
        var (project, country) = Project();
        var rifle = Rifle();
        var better = new EquipmentType { Id = "tst_rifle_2", Body = PdxParser.Parse("archetype = infantry_equipment parent = tst_rifle_1") };
        project.Equipment.AddRange(new[] { rifle, better });
        project.Technologies.Add(new Technology { Id = "tst_tech", Equipment = { "tst_rifle_1" } });
        country.Variants.Add(new EquipmentVariant { Type = "tst_rifle_1", Name = "Model" });

        var commands = ScriptReferences.RenameCommands(project, ScriptFieldKind.Equipment, "tst_rifle_1", "tst_gun_1");
        project.History.Execute(new CompositeCommand("Rename", commands));

        Assert.Equal("tst_gun_1", better.Parent);
        Assert.Equal(new[] { "tst_gun_1" }, project.Technologies[0].Equipment);
        Assert.Equal("tst_gun_1", country.Variants[0].Type);
        project.History.Undo();
        Assert.Equal("tst_rifle_1", country.Variants[0].Type);
    }

    // ---------------- Saving and importing ----------------

    [Fact]
    public void ProjectFileKeepsEquipmentAndVariants()
    {
        var (project, country) = Project();
        var rifle = Rifle();
        var changed = new EquipmentType { Id = "infantry_equipment_1", IsGame = true, Body = PdxParser.Parse("archetype = infantry_equipment soft_attack = 7") };
        project.Equipment.AddRange(new[] { rifle, changed });
        country.Variants.Add(new EquipmentVariant
        {
            Type = "ship_hull_light_1", Name = "Type 34", Obsolete = true, WithoutTech = true, Icon = "GFX_x_medium", Script = "parent_version = 0",
            Modules = { new("fixed_gun", "light_gun") }, Upgrades = { new("ship_engine_upgrade", 2) },
        });

        var copy = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal(new[] { "tst_rifle_1", "infantry_equipment_1" }, copy.Equipment.Select(e => e.Id));
        Assert.Equal("Rifle", copy.Equipment[0].ShortName);
        Assert.True(copy.Equipment[1].IsGame);
        Assert.Equal("8", ItemScript.GetField(copy.Equipment[0], "soft_attack"));
        var v = copy.Countries.Single(c => c.Tag == "TST").Variants.Single();
        Assert.Equal(("Type 34", true, true, "GFX_x_medium", "parent_version = 0"), (v.Name, v.Obsolete, v.WithoutTech, v.Icon, v.Script));
        Assert.Equal(new[] { new VariantModule("fixed_gun", "light_gun") }, v.Modules);
        Assert.Equal(new[] { new VariantUpgrade("ship_engine_upgrade", 2) }, v.Upgrades);
    }

    [Fact]
    public void OlderProjectFilesOpenWithoutEquipment()
    {
        var (project, _) = Project();
        // as a project file from before the Equipment page has it
        var json = System.Text.RegularExpressions.Regex.Replace(ProjectFile.Serialize(project), "\\s*\"(Equipment|Variants)\": null,?", "");
        Assert.DoesNotContain("Variants", json);

        var copy = ProjectFile.Deserialize(json);
        Assert.Empty(copy.Equipment);
        Assert.All(copy.Countries, c => Assert.Empty(c.Variants));
    }

    [Fact]
    public void ImportReadsTheModsEquipmentAndVariants()
    {
        var (seed, _) = Project();
        var mod = Path.Combine(_root, "source");
        Write(mod, "descriptor.mod", "name = \"Source\"\n");
        Write(mod, "common/country_tags/t.txt", "TST = \"countries/Testland.txt\"\n");
        Write(mod, "common/countries/Testland.txt", "graphical_culture = western_european_gfx\ncolor = { 1 2 3 }\n");
        // the game's file, with one block changed and one as it was
        Write(mod, "common/units/equipment/infantry.txt", Infantry.Replace("soft_attack = 6", "soft_attack = 9"));
        Write(mod, "common/units/equipment/my_stuff.txt", "equipments = { src_tank = { archetype = light_tank_chassis year = 1940 } }");
        Write(mod, "localisation/english/src_l_english.yml", "﻿l_english:\n src_tank:0 \"Source Tank\"\n");
        Write(mod, "history/countries/TST - Testland.txt", """
            capital = 1
            create_equipment_variant = { name = "Plain" type = src_tank }
            if = {
                limit = { has_dlc = "Man the Guns" }
                create_equipment_variant = { name = "Type 34" type = ship_hull_light_1 modules = { fixed_gun = light_gun } obsolete = yes }
            }
            # Designs made by IronBuilder for ships and planes without one
            if = {
                limit = { has_dlc = "By Blood Alone" }
                create_equipment_variant = { name = "Made" type = small_plane_airframe_1 allow_without_tech = yes }
            }
            if = { limit = { has_dlc = "Man the Guns" } add_stability = 0.1 }
            """);

        var project = ModImporter.ImportFolder(mod, Install).Project;

        Assert.Equal(new[] { "infantry_equipment_1", "src_tank" }, project.Equipment.Select(e => e.Id).OrderBy(x => x));
        Assert.True(project.Equipment.Single(e => e.Id == "infantry_equipment_1").IsGame);
        Assert.Equal("Source Tank", project.Equipment.Single(e => e.Id == "src_tank").Name);
        var tst = project.Countries.Single(c => c.Tag == "TST");
        Assert.Equal(new[] { "Plain", "Type 34" }, tst.Variants.Select(v => v.Name));
        Assert.True(tst.Variants[1].Obsolete);
        Assert.Contains("Made", tst.HistoryScript);
        Assert.Contains("add_stability", tst.HistoryScript);
        Assert.DoesNotContain("Type 34", tst.HistoryScript);

        // the imported mod's equipment is the project's own, not the game's
        project.GameInstallFolder = Install;
        Assert.Null(EquipmentExporter.Problem(project, project.Equipment.Single(e => e.Id == "src_tank")));
        Assert.NotNull(seed);
    }
}
