#if GDUNIT_TESTS
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The mentor banner's docked box must not cover an open drawer. It did: the box rests at
/// x=16..656 and the drawer is 600px wide and right-anchored, so on this program's floor window
/// (1152px) the drawer starts at x=552 and every lesson that fired with a drawer open covered its
/// left 104px — recipe icons and the first tab included. The class doc said bottom-left was clear
/// "by construction"; nobody had run the arithmetic.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MentorBannerDrawerClearanceTests
{
    private static MentorBanner Built(float width)
    {
        var banner = new MentorBanner();
        banner.Build();
        banner.Size = new Vector2(width, 648f);
        return banner;
    }

    [TestCase]
    public void AtTheFloorWindow_AnOpenDrawer_NarrowsTheBoxClearOfIt()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: true);

            var drawerLeft = 1152f - DrawerHost.DrawerWidth;
            AssertThat(banner.DockRightEdge <= drawerLeft)
                .OverrideFailureMessage(
                    $"The mentor box's right edge is at {banner.DockRightEdge:0}px with a drawer open; the "
                    + $"drawer starts at {drawerLeft:0}px. She is covering the panel the lesson is about.")
                .IsTrue();

            var body = banner.FindChild("MentorBannerBody", recursive: true, owned: false) as Control;
            AssertThat(body!.CustomMinimumSize.X < banner.DockRightEdge)
                .OverrideFailureMessage(
                    "The box narrowed but the card's wrap width did not — CenterContainer centers a child "
                    + "wider than itself, so the card would still overflow onto the drawer.")
                .IsTrue();
        }
        finally { banner.Free(); }
    }

    /// <summary>The narrowing is for the drawer only. With none open she keeps the full width her
    /// longest line (the cold open) was tuned against.</summary>
    /// <summary>Seen in the running game, 2027-01-02: inside the forge the centred card covered the
    /// shelf, the furnace, the bellows, the anvil and the smith. In a room the card keeps left of the
    /// doorway (bottom centre) and rests on the bottom of its box, under the station row.</summary>
    [TestCase]
    public void InsideARoom_TheCardKeepsLeftOfTheDoor_AndRestsOnTheBottomEdge()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: false, inRoom: true);

            AssertThat(banner.DockRightEdge <= (1152f / 2f) - 32f)
                .OverrideFailureMessage(
                    $"In a room the mentor box's right edge is at {banner.DockRightEdge:0}px; the smith stands "
                    + "in the doorway at the centre line (576px) and would be under the card.")
                .IsTrue();

            var card = banner.FindChild("MentorBannerCard", recursive: true, owned: false) as Control;
            var boxHeight = banner.DockBottomEdge - banner.DockTopEdge;
            AssertThat(Mathf.Abs(boxHeight - card!.GetCombinedMinimumSize().Y) <= 1f)
                .OverrideFailureMessage(
                    $"In a room the box is {boxHeight:0}px tall and the card {card.GetCombinedMinimumSize().Y:0}px: "
                    + "a taller box centres the card over the station row again.")
                .IsTrue();
            AssertThat(banner.DockBottomEdge).IsEqual(648f - 16f);
        }
        finally { banner.Free(); }
    }

    [TestCase]
    public void OutsideARoom_NothingAboutTheBoxChanges()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: false, inRoom: true);
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: false);
            AssertThat(banner.DockRightEdge).IsEqual(656f);
            AssertThat(banner.DockBottomEdge - banner.DockTopEdge).IsEqual(500f);
        }
        finally { banner.Free(); }
    }

    [TestCase]
    public void WithNoDrawerOpen_TheBoxKeepsItsFullWidth()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: true);
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: false);
            AssertThat(banner.DockRightEdge).IsEqual(656f);
        }
        finally { banner.Free(); }
    }

    /// <summary>On a window wide enough for both, an open drawer changes nothing.</summary>
    [TestCase]
    public void OnAWideWindow_AnOpenDrawer_ChangesNothing()
    {
        var banner = Built(1920f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 0f, drawerOpen: true);
            AssertThat(banner.DockRightEdge).IsEqual(656f);
        }
        finally { banner.Free(); }
    }

    /// <summary>Found by an outside review of the drawer fix, and older than it: the box hangs a
    /// fixed 500px from its bottom edge, so with the docket expanded (a 316px reserve) its top sat
    /// at y=-184 on the 648px floor window and the card, centred on the box, was drawn off the top
    /// of the screen.</summary>
    [TestCase]
    public void WithTheDocketExpanded_TheBoxStaysInsideTheWindow()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(avoidPointerTarget: null, reserveAboveBottom: 316f, drawerOpen: true);

            AssertThat(banner.DockTopEdge >= 0f)
                .OverrideFailureMessage($"The mentor box's top edge is at y={banner.DockTopEdge:0} — above the window.")
                .IsTrue();
            AssertThat(banner.DockBottomEdge <= 648f)
                .OverrideFailureMessage($"The mentor box's bottom edge is at y={banner.DockBottomEdge:0} — below the window.")
                .IsTrue();
            AssertThat(banner.DockBottomEdge - banner.DockTopEdge >= 240f)
                .OverrideFailureMessage("The clamp squeezed the box too short to hold a lesson.")
                .IsTrue();
        }
        finally { banner.Free(); }
    }

    /// <summary>Same root cause through the other door: a pulsing target high in the left column
    /// pushes the box's bottom edge up to clear it, which used to carry the top off-screen.</summary>
    [TestCase]
    public void AvoidingATargetNearTheTop_TheBoxStaysInsideTheWindow()
    {
        var banner = Built(1152f);
        try
        {
            banner.PositionDock(new Rect2(40f, 200f, 120f, 40f), reserveAboveBottom: 0f, drawerOpen: false);
            AssertThat(banner.DockTopEdge >= 0f)
                .OverrideFailureMessage($"The mentor box's top edge is at y={banner.DockTopEdge:0} — above the window.")
                .IsTrue();
        }
        finally { banner.Free(); }
    }
}
#endif
