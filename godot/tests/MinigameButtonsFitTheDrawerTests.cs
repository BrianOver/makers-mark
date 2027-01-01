#if GDUNIT_TESTS
using System.Collections.Immutable;
using System.Threading.Tasks;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The forge minigame's Hammer, Bellows and Cancel buttons must be inside the drawer a mouse can
/// reach. They were not: the column was unanchored and its canvas asked for 340px, so on the 648px
/// floor window the button row sat at y=631..666 with only a sliver on screen and a real click at
/// its centre landed outside the window. The keyboard still worked, which is why every scripted
/// playtest (they press by signal or by key) stayed green. Found 2027-01-01 by clicking for real.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MinigameButtonsFitTheDrawerTests
{
    /// <summary>The drawer's content box at the 1152x648 floor window: 600px wide, and what is
    /// left of 648px once the top bar and the drawer's own header are taken away. Measured from a
    /// rendered frame, where the content began at y=222.</summary>
    private static readonly Vector2 DrawerContentAtTheFloorWindow = new(600f, 426f);

    [TestCase]
    public async Task ForgeMinigame_ButtonRow_IsInsideTheDrawer_AtTheFloorWindow()
    {
        var host = new Control { Name = "DrawerContentStandIn", Size = DrawerContentAtTheFloorWindow };
        var forge = new ForgeMinigame { Name = "ForgeMinigame" };
        try
        {
            var tree = (SceneTree)Engine.GetMainLoop();
            tree.Root.AddChild(host);
            host.AddChild(forge);
            forge.Configure(
                ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
                ScriptedSession.CraftMaterial,
                ProfessionRegistry.Blacksmith,
                ImmutableSortedSet<string>.Empty,
                day: 0);

            for (var i = 0; i < 4; i++)
            {
                await forge.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            var hostRect = host.GetGlobalRect();
            foreach (var name in new[] { "HammerStrike", "Bellows", "ForgeMinigameCancel" })
            {
                var button = forge.FindChild(name, recursive: true, owned: false) as Button;
                AssertThat(button).OverrideFailureMessage($"The forge minigame has no '{name}' button.").IsNotNull();

                var rect = button!.GetGlobalRect();
                AssertThat(rect.End.Y <= hostRect.End.Y + 0.5f)
                    .OverrideFailureMessage(
                        $"'{name}' ends at y={rect.End.Y:0} but the drawer content ends at y={hostRect.End.Y:0} — "
                        + "the button row has been pushed off the bottom of the drawer again, where a mouse "
                        + "cannot reach it. The column must stay pinned to the overlay and the canvas must "
                        + "keep a floor the drawer can pay at 648px.")
                    .IsTrue();
            }
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>The other four minigames share the layout and shared the defect. Their canvases
    /// take the same floor, by reference, so one cannot drift back to 340 on its own.</summary>
    [TestCase]
    public void TheCanvasFloor_IsOneTheDrawerCanPay()
    {
        // title + readout + button row + separations need roughly 110px of the 426 available.
        AssertThat(ForgeMinigame.CanvasMinHeight <= DrawerContentAtTheFloorWindow.Y - 110f)
            .OverrideFailureMessage(
                $"ForgeMinigame.CanvasMinHeight is {ForgeMinigame.CanvasMinHeight}px — too tall for the "
                + $"{DrawerContentAtTheFloorWindow.Y}px drawer to also hold the title, readout and buttons.")
            .IsTrue();
    }
}
#endif
