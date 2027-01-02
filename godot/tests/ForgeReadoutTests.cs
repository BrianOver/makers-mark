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

    /// <summary>Wave 4: the gauge, the status line and the word over the billet are one judgement.
    /// A strike outside the good band must never be called clean, whatever the beat was.</summary>
    [TestCase]
    public async Task EachStrike_SaysWhatItWas_AndAgreesWithTheGauge()
    {
        var (host, forge) = await Mount(560f);
        try
        {
            forge.SetProcess(false);
            AssertThat(forge.LastStrikeWord).IsEqual(string.Empty);
            AssertThat(forge.HeatWord).IsEqual("Good");
            forge.ForgeStrike(); // may already be a frame or two into the beat
            AssertThat(forge.LastStrikeWord is "Clean!" or "Glancing").IsTrue();

            for (var i = 0; i < 40 && forge.HeatYPermille > 0; i++)
            {
                forge.Advance(0.2);
            }

            AssertThat(forge.HeatWord).IsEqual("Cold");
            forge.ForgeStrike();
            AssertThat(forge.LastStrikeWord).IsEqual("Cold");

            forge.BellowsStart();
            for (var i = 0; i < 40 && forge.HeatYPermille < 1000; i++)
            {
                forge.Advance(0.2);
            }

            AssertThat(forge.HeatWord).IsEqual("Too hot");
            forge.ForgeStrike();
            AssertThat(forge.LastStrikeWord).IsEqual("Too hot");
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>The canvas's default mouse filter swallowed a click on the billet before the overlay
    /// saw it, so "click the billet to strike" only ever worked when a test called the handler.</summary>
    [TestCase]
    public async Task ARealClickOnTheBillet_Strikes()
    {
        var (host, forge) = await Mount(560f);
        try
        {
            var at = forge.GetGlobalTransform() * forge.BilletAnchor;
            var viewport = forge.GetViewport();
            viewport.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at }, true);
            viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = at, GlobalPosition = at }, true);
            viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = at, GlobalPosition = at }, true);
            await Frames(forge, 1);
            AssertThat(forge.StrikesLanded)
                .OverrideFailureMessage("A real click on the billet did not land a strike.")
                .IsEqual(1);
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>The status line clips rather than pushing the room about, so every line has to fit.</summary>
    [TestCase]
    public async Task EveryStatusLine_FitsItsPlaque_AtTheFloorWindow()
    {
        var (host, forge) = await Mount(576f);
        try
        {
            forge.SetProcess(false);
            var label = (Label)forge.FindChild("ForgeMinigameReadout", recursive: true, owned: false)!;
            var font = label.GetThemeFont("font");
            var size = label.GetThemeFontSize("font_size");
            var seen = new System.Collections.Generic.HashSet<string>();
            void Check()
            {
                seen.Add(forge.StatusText);
                var width = font.GetStringSize(forge.StatusText, HorizontalAlignment.Left, -1, size).X;
                AssertThat(width <= label.Size.X)
                    .OverrideFailureMessage($"\"{forge.StatusText}\" is {width:0}px wide in a {label.Size.X:0}px line.")
                    .IsTrue();
            }

            Check(); // good
            for (var i = 0; i < 40; i++) { forge.Advance(0.2); }
            Check(); // cold
            forge.BellowsStart();
            for (var i = 0; i < 100 && forge.HeatYPermille < 1000; i++) { forge.Advance(0.05); Check(); } // pumping, all three zones
            forge.BellowsStop();
            Check(); // too hot
            AssertThat(seen.Count).IsEqual(6);
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>The plaque, the two key caps and Cancel must not sit on each other or on the billet.</summary>
    [TestCase]
    public async Task ThePlaqueTheCapsAndTheBillet_KeepClearOfEachOther_AtTheFloorWindow()
    {
        var (host, forge) = await Mount(576f);
        try
        {
            Rect2 RectOf(string name) => ((Control)forge.FindChild(name, recursive: true, owned: false)!).GetGlobalRect();
            var billet = new Rect2(forge.GetGlobalTransform() * forge.BilletAnchor - new Vector2(48f, 20f), new Vector2(96f, 40f));
            var rects = new[]
            {
                ("plaque", RectOf("ForgeShapePlaque")), ("strike", RectOf("HammerStrikeStack")),
                ("bellows", RectOf("BellowsStack")), ("cancel", RectOf("ForgeMinigameCancel")), ("billet", billet),
            };
            for (var i = 0; i < rects.Length; i++)
            {
                for (var j = i + 1; j < rects.Length; j++)
                {
                    AssertThat(rects[i].Item2.Intersects(rects[j].Item2))
                        .OverrideFailureMessage($"{rects[i]} overlaps {rects[j]}.")
                        .IsFalse();
                }
            }
        }
        finally
        {
            host.QueueFree();
        }
    }
}
#endif
