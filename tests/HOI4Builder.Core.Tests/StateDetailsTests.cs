using HOI4Builder.Core.Map;
using HOI4Builder.Core.Projects;
using Xunit;

namespace HOI4Builder.Core.Tests;

public sealed class StateDetailsTests
{
    private const string Brandenburg = """
        state = {
        	id = 64
        	name = "STATE_64"
        	manpower = 7265029
        	state_category = megalopolis
        	resources = {
        		steel = 12 # mines
        	}
        	history = {
        		owner = GER
        		add_core_of = GER
        		victory_points = {
        			6521 50 # Berlin
        		}
        		victory_points = {
        			3522 5
        		}
        		buildings = {
        			infrastructure = 4
        			arms_factory = 5
        			6521 = {
        				landmark_berlin_reichstag = {
        					level = 1
        				}
        			}
        			3499 = {
        				land_facility = 1
        			}
        		}
        		1939.1.1 = {
        			buildings = {
        				arms_factory = 10
        			}
        		}
        	}
        	provinces = {
        		375 3499 3522 6521
        	}
        }
        """;

    private static StateInfo Parse(string text) => StateFiles.Parse("64-Brandenburg.txt", text, new())!;

    [Fact]
    public void ReadsManpowerResourcesVictoryPointsAndBuildings()
    {
        var d = Parse(Brandenburg).Details;

        Assert.Equal(7265029, d.Manpower);
        Assert.Equal("megalopolis", d.Category);
        Assert.Equal(12m, d.ResourceOf("steel"));
        Assert.Equal(new[] { new VictoryPoint(3522, 5), new VictoryPoint(6521, 50) }, d.VictoryPoints);
        Assert.Equal(4, d.LevelOf("infrastructure"));
        Assert.Equal(5, d.LevelOf("arms_factory"));          // the start value, not 1939's
        Assert.Equal(new[] { new ProvinceBuilding(3499, "land_facility", 1) }, d.ProvinceBuildings);   // the landmark is scripted, not modelled
    }

    [Fact]
    public void WritingUnchangedDetailsChangesNothing()
    {
        var details = Parse(Brandenburg).Details;
        Assert.Equal(StateExporter.Rewrite(Brandenburg, null, null), StateExporter.Rewrite(Brandenburg, null, null, details));
    }

    [Fact]
    public void ChangesOnlyWhatWasEditedAndKeepsTheRest()
    {
        var details = Parse(Brandenburg).Details
            .WithVictoryPoint(6521, 40)
            .WithVictoryPoint(3522, 0)
            .WithVictoryPoint(375, 3)
            .WithStateBuilding("arms_factory", 0)
            .WithStateBuilding("air_base", 2)
            .WithProvinceBuilding(3499, "land_facility", 0)
            .WithProvinceBuilding(375, "bunker", 2)
            .WithResource("steel", 0)
            .WithManpower(100)
            .WithCategory("city");

        var text = StateExporter.Rewrite(Brandenburg, null, null, details);
        var back = Parse(text);

        Assert.Equal(details, back.Details);
        Assert.Contains("# Berlin", text);                    // the kept victory point keeps its comment
        Assert.Contains("landmark_berlin_reichstag", text);   // scripted building kept
        Assert.Contains("1939.1.1", text);                    // dated block kept
        Assert.DoesNotContain("resources", text);
        Assert.DoesNotContain("3499 =", text);                // its only plain building is gone
    }

    [Fact]
    public void EditsBackToTheGameRemoveTheEdit()
    {
        var project = ModProject.CreateNew("Test", "test", "1.19.*", Path.GetTempPath());
        var state = Parse(Brandenburg);

        project.History.Execute(StateDetailsEditing.Change(project, state, d => d.WithStateBuilding("air_base", 3), "Add air base")!);
        Assert.Equal(3, project.StateDetailEdits[64].LevelOf("air_base"));

        Assert.Null(StateDetailsEditing.Change(project, state, d => d.WithStateBuilding("air_base", 3), "Again"));
        project.History.Execute(StateDetailsEditing.Change(project, state, d => d.WithStateBuilding("air_base", 0), "Remove")!);
        Assert.Empty(project.StateDetailEdits);
    }

    [Fact]
    public void ProjectFileKeepsDetailEdits()
    {
        var project = ModProject.CreateNew("Test", "test", "1.19.*", Path.GetTempPath());
        var details = Parse(Brandenburg).Details.WithVictoryPoint(375, 2.5m).WithProvinceBuilding(375, "naval_base", 3).WithResource("oil", 7);
        project.StateDetailEdits[64] = details;

        var loaded = ProjectFile.Deserialize(ProjectFile.Serialize(project));

        Assert.Equal(details, loaded.StateDetailEdits[64]);
    }
}
