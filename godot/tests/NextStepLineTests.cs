#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Wave 2 part 2 (#1011 rule 1): the objective card became one next-step line, bottom centre of the
/// world area. These pin the placement rules the layout keeps every frame, in the smallest window:
/// centred on the world (left of the drawer when it is open), never over the "Tomorrow at the
/// Counter" docket or the drawer, text at least 20px, and the folded buttons one "?" away.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class NextStepLineTests
{
    private static Rect2 Docket(MainUi ui) =>
        ((Control)ui.Docket.FindChild("DocketToggle", recursive: true, owned: false)!).GetGlobalRect();

    [TestCase]
    public async Task InTown_TheLineSitsBottomCentre_ClearOfTheDocket()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var line = ui.Objective.GetGlobalRect();
            var viewport = ui.GetViewportRect().Size;

            AssertThat(Mathf.Abs(line.GetCenter().X - (viewport.X / 2f)) <= 2f)
                .OverrideFailureMessage($"The line is not centred on the world: {line} in {viewport}.")
                .IsTrue();
            AssertThat(line.End.Y >= viewport.Y * 0.75f)
                .OverrideFailureMessage($"The line is not at the bottom of the world: {line}.")
                .IsTrue();
            AssertThat(line.Intersects(Docket(ui)))
                .OverrideFailureMessage($"The line covers the Tomorrow at the Counter button: {line} vs {Docket(ui)}.")
                .IsFalse();
            AssertThat(ui.Objective.Reason.GetThemeFontSize("font_size") >= 20)
                .OverrideFailureMessage("The next-step line's text is smaller than 20px.")
                .IsTrue();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public async Task WithTheDrawerOpen_TheLineCentresOnWhatIsLeft_AndNeverEntersTheDrawer()
    {
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge");
            await SettleLayout(ui);
            ui.RefreshAll();
            await SettleLayout(ui);

            AssertThat(ui.Objective.IsVisibleInTree())
                .OverrideFailureMessage("Fixture guard: on day 1 the tutorial line stays up with the Forge open.")
                .IsTrue();
            var line = ui.Objective.GetGlobalRect();
            // The host spans the window; the drawer itself is its right-hand DrawerWidth strip.
            var drawerLeft = ui.Drawer.GetGlobalRect().End.X - DrawerHost.DrawerWidth;
            AssertThat(line.End.X <= drawerLeft + 1f)
                .OverrideFailureMessage($"The line runs into the open drawer: {line} vs drawer from x={drawerLeft}.")
                .IsTrue();
            AssertThat(line.Intersects(Docket(ui)))
                .OverrideFailureMessage($"With the drawer open the line covers the docket: {line} vs {Docket(ui)}.")
                .IsFalse();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public async Task TheQuestionMark_ShowsLessonsAndSkip_AndLessonsOpensTheBook()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var lessons = Find<Button>(ui.Objective, "ObjectiveLessons");
            AssertThat(lessons.IsVisibleInTree())
                .OverrideFailureMessage("The folded row shows before \"?\" is pressed.")
                .IsFalse();

            ui.Objective.HelpButton.EmitSignal(BaseButton.SignalName.Pressed);
            await SettleLayout(ui);
            AssertThat(lessons.IsVisibleInTree()).IsTrue();
            AssertThat(ui.Objective.TutorialDismiss.IsVisibleInTree())
                .OverrideFailureMessage("Skip the course is not reachable behind \"?\".")
                .IsTrue();

            lessons.EmitSignal(BaseButton.SignalName.Pressed);
            await SettleLayout(ui);
            AssertThat(ui.Drawer.CurrentPanelId).IsEqual("Lessons");
        }
        finally { Unmount(ui); }
    }
}
#endif
