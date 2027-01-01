#if GDUNIT_TESTS
using System.Linq;
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// Real-click playtest, 2027-01-01: on first forge entry the mentor lesson sat over the objective
/// card's More / Again / Skip buttons (probe: 3 of 9 buttons unreachable, pointer on
/// MentorBannerBody). With a drawer open, MainUi parks that card in the same top-left column as the
/// mentor box. <see cref="MentorBanner.PositionDock"/>'s <c>keepClearBelow</c> is that card's rect;
/// these pin that the box's top stops below it, that a card elsewhere changes nothing, and that a
/// lesson too tall for the space left keeps its full box rather than becoming unreadable.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MentorBannerObjectiveClearanceTests
{
    /// <summary>The objective card parked top-left at the floor window, as MainUi docks it beside an
    /// open drawer: x 16..336 (ObjectiveTracker.DockWidth 320), y 80..300.</summary>
    private static readonly Rect2 LeftParkedObjective = new(16f, 80f, 320f, 220f);

    private static MentorBanner Built(string line)
    {
        var banner = new MentorBanner();
        banner.Build();
        banner.Size = new Vector2(1152f, 648f);
        banner.Show(line);
        return banner;
    }

    /// <summary>In the tree and laid out, asserting on the rendered CARD's rect rather than the box
    /// offsets — the card is what covers buttons, and it is centred in the box.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task AnObjectiveCardInTheSameColumn_KeepsTheLessonBelowIt()
    {
        var banner = Built("Pick a recipe, then strike on the beat.");
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(banner);
            banner.Size = new Vector2(1152f, 648f);
            for (var i = 0; i < 3; i++)
            {
                banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: true, keepClearBelow: LeftParkedObjective);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            var card = (Control)banner.FindChild("MentorBannerCard", recursive: true, owned: false)!;
            var cardRect = card.GetGlobalRect();
            AssertThat(cardRect.Position.Y >= LeftParkedObjective.End.Y)
                .OverrideFailureMessage(
                    $"The lesson card spans y {cardRect.Position.Y:0}..{cardRect.End.Y:0}; the objective card "
                    + $"beside the open drawer ends at {LeftParkedObjective.End.Y:0}px. The lesson covers its "
                    + "More / Again / Skip buttons.")
                .IsTrue();
        }
        finally { banner.Free(); }
    }

    /// <summary>Live replay, first forge entry with no drawer open: the objective card sat at
    /// y 185..355 in the left column and the lesson was too tall to fit under it, so it kept its full
    /// box and still covered the card's buttons. It now moves to the right of the card.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task ALessonTooTallToFitUnderTheCard_MovesBesideIt_WhenNoDrawerIsOpen()
    {
        var objective = new Rect2(16f, 185f, 320f, 170f);
        var tall = string.Join(" ", Enumerable.Repeat("Strike while the metal glows and watch the heat.", 8));
        var banner = Built(tall);
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(banner);
            banner.Size = new Vector2(1152f, 648f);
            for (var i = 0; i < 3; i++)
            {
                banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: false, keepClearBelow: objective);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            var card = (Control)banner.FindChild("MentorBannerCard", recursive: true, owned: false)!;
            var cardRect = card.GetGlobalRect();
            AssertThat(648f - 16f - 44f - (objective.End.Y + 24f) < cardRect.Size.Y)
                .OverrideFailureMessage($"Setup check: this lesson ({cardRect.Size.Y:0}px) fits under the card, so it does not test the fallback.")
                .IsTrue();
            AssertThat(cardRect.Intersects(objective))
                .OverrideFailureMessage(
                    $"The lesson card spans {cardRect}; the objective card is {objective}. It still covers "
                    + "the More / Again / Skip buttons.")
                .IsFalse();
        }
        finally { banner.Free(); }
    }

    /// <summary>The sideways move must not put the lesson over the control the pointer is showing.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task TheSidewaysMove_NeverCoversThePointersTarget()
    {
        var objective = new Rect2(16f, 185f, 320f, 170f);
        var target = new Rect2(800f, 300f, 50f, 50f);
        var tall = string.Join(" ", Enumerable.Repeat("Strike while the metal glows and watch the heat.", 8));
        var banner = Built(tall);
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(banner);
            banner.Size = new Vector2(1152f, 648f);
            for (var i = 0; i < 3; i++)
            {
                banner.PositionDock(target, reserveAboveBottom: 44f, drawerOpen: false, keepClearBelow: objective);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }

            AssertThat(banner.DockLeftEdge)
                .OverrideFailureMessage("The lesson moved beside the objective card onto the pointer's own target.")
                .IsEqual(16f);
        }
        finally { banner.Free(); }
    }

    [TestCase]
    public void AnObjectiveCardOnTheRight_ChangesNothing()
    {
        var banner = Built("Pick a recipe, then strike on the beat.");
        try
        {
            banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: false);
            var unconstrained = banner.DockTopEdge;

            var rightParked = new Rect2(1152f - 16f - 320f, 80f, 320f, 220f);
            banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: false, keepClearBelow: rightParked);

            AssertThat(banner.DockTopEdge).IsEqual(unconstrained);
        }
        finally { banner.Free(); }
    }

    /// <summary>In the tree and one frame processed: a wrapped label only knows its real height
    /// once it has been laid out at its width, and that height is what the fallback keys on.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task ALessonTooTallForTheSpaceLeft_KeepsItsFullBox()
    {
        var tall = string.Join(" ", Enumerable.Repeat("A very long lesson line that wraps again and again.", 40));
        var banner = Built(tall);
        var tree = (SceneTree)Engine.GetMainLoop();
        try
        {
            tree.Root.AddChild(banner);
            banner.Size = new Vector2(1152f, 648f);
            banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: true);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var unconstrained = banner.DockTopEdge;

            banner.PositionDock(null, reserveAboveBottom: 44f, drawerOpen: true, keepClearBelow: LeftParkedObjective);

            AssertThat(banner.DockTopEdge)
                .OverrideFailureMessage(
                    "A lesson taller than the space under the objective card was squeezed into it anyway — "
                    + "it would overflow both edges of a too-short box and be unreadable.")
                .IsEqual(unconstrained);
        }
        finally { banner.Free(); }
    }
}
#endif
