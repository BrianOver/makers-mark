#if GDUNIT_TESTS
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// W1-2 (#1011). Note 10: the forge readout was a counter sheet ("Shaped 64% — Strike 30/22 —
/// Heat 689 — idle"); it is now a shape bar and one short line with a heat word. Note 9's second
/// reading: that one long line changed length the moment the bellows started, and its width pushed
/// the whole canvas sideways. Both are checked here on a drawer-sized host.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ForgeReadoutTests
{
    private static async Task<(Control Host, ForgeMinigame Forge)> Mount(float width)
    {
        var host = new Control { Name = "DrawerContentStandIn", Size = new Vector2(width, 426f) };
        var forge = new ForgeMinigame { Name = "ForgeMinigame" };
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(host);
        host.AddChild(forge);
        forge.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        forge.Configure(
            ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
            ScriptedSession.CraftMaterial,
            ProfessionRegistry.Blacksmith,
            ImmutableSortedSet<string>.Empty,
            day: 0);
        await Frames(forge, 4);
        return (host, forge);
    }

    private static async Task Frames(Node node, int n)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < n; i++)
        {
            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task StartingTheBellows_DoesNotMoveOrResizeTheCanvas()
    {
        var (host, forge) = await Mount(560f);
        try
        {
            var canvas = forge.FindChild("AnvilMapCanvas", recursive: true, owned: false) as Control;
            AssertThat(canvas).IsNotNull();
            var before = canvas!.GetGlobalRect();
            var forgeWidthBefore = forge.Size.X;

            forge.BellowsButtonDown();
            forge.BellowsButtonUp();
            AssertThat(forge.IsPumping).IsTrue();
            await Frames(forge, 4);

            AssertThat(canvas.GetGlobalRect())
                .OverrideFailureMessage($"The canvas moved or resized when the bellows started: {before} -> {canvas.GetGlobalRect()}.")
                .IsEqual(before);
            AssertThat(forge.Size.X)
                .OverrideFailureMessage("The forge overlay grew wider than its drawer when the status line changed.")
                .IsEqual(forgeWidthBefore);
        }
        finally
        {
            host.QueueFree();
        }
    }

    [TestCase]
    public async Task TheReadout_IsAShapeBarAndAWord_WithNoStrikeCountOrHeatNumber()
    {
        var (host, forge) = await Mount(560f);
        try
        {
            var bar = forge.FindChild("ForgeShapeBar", recursive: true, owned: false) as ProgressBar;
            AssertThat(bar).IsNotNull();
            AssertThat((int)bar!.Value).IsEqual(forge.ShapedPercent);

            var line = ((Label)forge.FindChild("ForgeMinigameReadout", recursive: true, owned: false)!).Text;
            AssertThat(line.Any(char.IsDigit))
                .OverrideFailureMessage($"The status line still shows a number: \"{line}\".")
                .IsFalse();
            AssertThat(line).NotContains("Strike ");
            AssertThat(line.StartsWith(forge.HeatWord))
                .OverrideFailureMessage($"The status line should lead with the heat word \"{forge.HeatWord}\": \"{line}\".")
                .IsTrue();
        }
        finally
        {
            host.QueueFree();
        }
    }
}
#endif
