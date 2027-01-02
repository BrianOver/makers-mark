#if GDUNIT_TESTS
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Playtest findings on the Craft tab, 2027-01-01 (decisions reversible):
/// <list type="bullet">
/// <item>the forge overlay's title showed the recipe's raw id ("Shape it: buckler");</item>
/// <item>the list put recipes you can make now among ones you cannot; it now reads can make now,
/// then short on materials, then locked.</item>
/// </list>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class CraftTabTests
{
    [TestCase]
    public async Task TheForgeOverlayTitle_NamesTheRecipe_NotItsId()
    {
        var recipe = ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId];
        var act1 = new ForgeMinigame();
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(act1);
            act1.Configure(recipe, ScriptedSession.CraftMaterial, ProfessionRegistry.Blacksmith,
                ImmutableSortedSet<string>.Empty, day: 0, demonstratedAccuracyPermille: 500);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            act1.Advance(0.01);

            var title = (Label)act1.FindChild("ForgeMinigameTitle", recursive: true, owned: false)!;
            AssertThat(title.Text).IsEqual($"Shape it: {recipe.Name}");
        }
        finally
        {
            act1.Free();
        }
    }

    [TestCase]
    public void TheCraftList_PutsWhatYouCanMakeNowFirst_ThenShortOnMaterials_ThenLocked()
    {
        // Copper only: copper recipes can be made now, recipes needing anything else are short,
        // and higher tiers stay locked — all three ranks on one screen.
        var fresh = GameSim.GameComposition.NewCampaign(ScriptedSession.Seed, ProfessionRegistry.BlacksmithId);
        var copperOnly = fresh with
        {
            Player = fresh.Player with
            {
                Materials = System.Collections.Immutable.ImmutableSortedDictionary<string, int>.Empty.Add("copper", 100),
            },
        };
        var ui = MountMainUi(new GodotClient.SimAdapter(copperOnly));
        try
        {
            ui.OpenPanel("Forge");
            var categories = new List<(string Name, int Rank)>();
            Walk(ui.Forge, categories);

            AssertThat(categories.Exists(c => c.Rank == 0) && categories.Exists(c => c.Rank == 1) && categories.Exists(c => c.Rank == 2))
                .OverrideFailureMessage($"Setup check: the fixture needs makeable, short and locked recipes. Saw: {string.Join(", ", categories)}")
                .IsTrue();
            for (var i = 1; i < categories.Count; i++)
            {
                AssertThat(categories[i].Rank >= categories[i - 1].Rank)
                    .OverrideFailureMessage(
                        $"'{categories[i].Name}' (rank {categories[i].Rank}) is listed after '{categories[i - 1].Name}' "
                        + $"(rank {categories[i - 1].Rank}). Order: {string.Join(", ", categories)}")
                    .IsTrue();
            }
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Wave 7 (#1011, row A): day 1 shows the recipes the smith can start, and folds the
    /// rest — locked tiers, and materials they neither hold nor can pay for — under one closed line.</summary>
    [TestCase]
    public void OnDayOne_RecipesOutOfReach_AreFoldedUnderOneLine_AndTheRestAreInPlainView()
    {
        var fresh = GameSim.GameComposition.NewCampaign(ScriptedSession.Seed, ProfessionRegistry.BlacksmithId);
        var ui = MountMainUi(new GodotClient.SimAdapter(fresh));
        try
        {
            ui.OpenPanel("Forge");
            var main = ui.Forge.FindChild("RecipeRows", recursive: true, owned: false)!;
            var later = (Control)ui.Forge.FindChild("LaterRecipeRows", recursive: true, owned: false)!;
            var laterRoot = (Control)ui.Forge.FindChild("LaterRecipesSection", recursive: true, owned: false)!;

            var inView = new List<(string Name, int Rank)>();
            Walk(main, inView);
            AssertThat(inView.Count > 0).OverrideFailureMessage("Day 1 shows no recipe at all.").IsTrue();
            AssertThat(inView.Exists(r => r.Rank == 0))
                .OverrideFailureMessage($"Day 1's open list has nothing the smith can make now: {string.Join(", ", inView)}")
                .IsTrue();
            AssertThat(inView.Exists(r => r.Rank == 2))
                .OverrideFailureMessage($"Day 1's open list still holds locked rows: {string.Join(", ", inView)}")
                .IsFalse();

            var folded = new List<(string Name, int Rank)>();
            Walk(later, folded);
            AssertThat(folded.Count > 0).OverrideFailureMessage("Nothing was folded away on day 1.").IsTrue();
            AssertThat(laterRoot.Visible).IsTrue();
            AssertThat(later.IsVisibleInTree())
                .OverrideFailureMessage("The folded recipes are open on day 1.")
                .IsFalse();
            AssertThat(RenderedText(ui.Forge)).Contains("recipes you cannot start today");
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>In tree order: a Craft_ button with no refusal is "can make now" (0), a refused one
    /// is "short" (1; day 1 has slots, so materials are the reason); a Locked_ row is 2.</summary>
    private static void Walk(Node node, List<(string Name, int Rank)> into)
    {
        if (node is Button button)
        {
            var name = button.Name.ToString();
            if (name.StartsWith("Craft_", System.StringComparison.Ordinal))
            {
                // A refused verb stays pressable with its reason in the tooltip (SimPanel.AddButton).
                into.Add((name, string.IsNullOrEmpty(button.TooltipText) && !button.Disabled ? 0 : 1));
            }
            else if (name.StartsWith("Locked_", System.StringComparison.Ordinal))
            {
                into.Add((name, 2));
            }
        }

        foreach (var child in node.GetChildren())
        {
            Walk(child, into);
        }
    }
}
#endif
