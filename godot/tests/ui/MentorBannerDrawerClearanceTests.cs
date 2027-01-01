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
}
#endif
