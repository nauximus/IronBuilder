using HOI4Builder.Core.Focuses;
using HOI4Builder.Core.Map;
using HOI4Builder.Core.Script;

namespace HOI4Builder.Core.Projects;

// The checks of the Equipment page: the project's equipment types, and the designs countries start with.
public static class EquipmentHealth
{
    public static void Check(ModProject project, List<HealthIssue> issues)
    {
        if (project.Equipment.Count == 0 && project.Countries.All(c => c.Variants.Count == 0))
            return;
        var install = project.GameInstallFolder;
        var game = GameForces.Base(project);
        var all = GameForces.For(project);
        var haveGame = game.HasEquipment;

        foreach (var item in project.Equipment)
        {
            void Add(HealthSeverity severity, string message) => issues.Add(new HealthIssue(severity, message, item.Target));

            if (EquipmentExporter.Problem(project, item) is { } problem)
            {
                Add(item.IsGame ? HealthSeverity.Warning : HealthSeverity.Error, problem);
                continue;
            }
            if (ItemExport.ImageProblem(item) is { } image)
                Add(HealthSeverity.Error, image);
            if (item.IsGame || !haveGame)
                continue;

            var what = $"The equipment {item.Id}";
            if (!item.IsArchetype)
            {
                var archetype = item.Archetype;
                if (archetype.Length == 0)
                    Add(HealthSeverity.Error, $"{what} has no archetype; every equipment type needs one, or must be an archetype itself.");
                else if (ProjectEquipment.Find(project, archetype) is not { } a)
                    Add(HealthSeverity.Error, $"{what} is of the archetype {archetype}, which neither the game nor the project has.");
                else if (!a.IsArchetype)
                    Add(HealthSeverity.Error, $"{what} is of {archetype}, which is not an archetype.");
            }
            if (item.Parent is { Length: > 0 } parent)
            {
                if (!ProjectEquipment.Exists(project, parent))
                    Add(HealthSeverity.Error, $"{what} improves on {parent}, which neither the game nor the project has.");
                else if (parent == item.Id)
                    Add(HealthSeverity.Error, $"{what} improves on itself.");
                else if (ProjectEquipment.ArchetypeOf(project, parent) is { } other && other != item.Archetype && item.Archetype.Length > 0)
                    Add(HealthSeverity.Warning, $"{what} improves on {parent}, which is of another archetype ({other}).");
            }

            // the picture: its own, a sprite it names, or else its archetype's
            var picture = ItemScript.GetField(item, item.PictureKey);
            var sprites = GameSprites.All(install);
            if (!ItemExport.HasImage(item) && sprites.Count > 0)
            {
                if (picture.Length > 0 && !sprites.ContainsKey($"GFX_{picture}_medium"))
                    Add(HealthSeverity.Warning, $"{what} shows the picture {picture}, but the game has no sprite GFX_{picture}_medium.");
                else if (picture.Length == 0 && ProjectEquipment.Value(project, item.Id, item.PictureKey) is null)
                    Add(HealthSeverity.Warning, $"{what} has no picture, and neither has its archetype.");
            }

            var resources = BaseGameIndex.For(project).Resources;
            foreach (var (id, amount) in item.Resources)
            {
                if (resources.Count > 0 && !resources.Contains(id))
                    Add(HealthSeverity.Error, $"{what} needs the resource {id}, which the game doesn't have.");
                else if (!ScriptFieldRules.IsNumber(amount))
                    Add(HealthSeverity.Error, $"{what} needs '{amount}' {id}, which is not a number.");
            }
            if (all.Upgrades.Count > 0)
                foreach (var upgrade in item.Upgrades.Where(u => !all.Upgrades.ContainsKey(u)))
                    Add(HealthSeverity.Warning, $"{what} lists the upgrade {upgrade}, which the game doesn't have.");

            if (!item.IsArchetype && ItemScript.GetField(item, "is_buildable") != "no"
                && ProjectEquipment.Unlocking(project, item.Id).Count == 0 && project.Countries.All(c => c.Variants.All(v => v.Type != item.Id || !v.WithoutTech)))
                Add(HealthSeverity.Warning, $"No technology unlocks {item.Id}, so no country can build it. Add it to a technology's equipment on the Technologies page.");
        }

        foreach (var country in project.Countries.Where(c => c.Variants.Count > 0))
            CheckVariants(project, country, all, haveGame, issues);
    }

    private static void CheckVariants(ModProject project, Country country, GameForces all, bool haveGame, List<HealthIssue> issues)
    {
        var tag = country.Tag;
        void Add(HealthSeverity severity, string message, int index) =>
            issues.Add(new HealthIssue(severity, message, new HealthTarget(HealthArea.Equipment, tag, VariantIndex: index)));

        var isGame = CountryExporter.IsExistingTag(project, tag);
        if (isGame)
            Add(HealthSeverity.Warning, $"{tag} is one of the game's countries, so the designs it starts with are not exported.", 0);

        for (int i = 0; i < country.Variants.Count; i++)
        {
            var v = country.Variants[i];
            if (EquipmentExporter.VariantProblem(project, country, v) is { } problem)
            {
                Add(HealthSeverity.Error, problem, i);
                continue;
            }
            if (!haveGame)
                continue;
            var what = $"{tag}'s design {v.Name}";
            foreach (var p in ProjectEquipment.ModuleProblems(project, v))
                Add(HealthSeverity.Error, $"In {what}, {p}.", i);

            var upgrades = ProjectEquipment.UpgradesOf(project, v.Type);
            foreach (var u in v.Upgrades)
            {
                if (!upgrades.Contains(u.Id))
                    Add(HealthSeverity.Error, $"{what} has the upgrade {u.Id}, which {v.Type} can't have.", i);
                else if (all.Upgrades.TryGetValue(u.Id, out var max) && max > 0 && (u.Level > max || u.Level < 0))
                    Add(HealthSeverity.Error, $"{what} has {u.Id} at level {u.Level}; it goes from 0 to {max}.", i);
            }

            // a country of the game's gets its technologies from the game's history, which isn't read here
            if (v.WithoutTech || isGame)
                continue;
            if (ProjectEquipment.CountryHas(project, country, v.Type) == false)
                Add(HealthSeverity.Warning, $"{tag} doesn't start with a technology for {v.Type} ({string.Join(" or ", ProjectEquipment.Unlocking(project, v.Type).Take(3))}), " +
                                            $"so the game won't make {v.Name}. Add one to its starting technologies, or tick Without the technology.", i);
            var lacking = v.Modules.Select(m => m.Module).Distinct()
                .Where(m => all.TechnologiesFor(m) is { Count: > 0 } techs && !techs.Any(country.StartingTechnologies.Contains)).ToList();
            if (lacking.Count > 0)
                Add(HealthSeverity.Warning, $"{tag} doesn't start with the technologies for {string.Join(", ", lacking.Take(4))}{(lacking.Count > 4 ? ", ..." : "")}, " +
                                            $"so the game won't make {v.Name}. Add them to its starting technologies, or tick Without the technology.", i);
        }
    }
}
