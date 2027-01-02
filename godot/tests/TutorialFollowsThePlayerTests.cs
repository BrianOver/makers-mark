#if GDUNIT_TESTS
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// W1-6 (#1011, Brian's note 5: "The intro text stays even after opening hte forge"). Two halves,
/// both walked through the real entry path:
/// <list type="bullet">
/// <item>Bryn's cold open, spoken in the square, must be gone once the player is inside a building,
/// and the room's own first lesson takes the banner.</item>
/// <item>The objective line must change the moment the drawer it points at opens: it names the
/// button in front of the player, and goes back when the drawer closes.</item>
/// </list>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TutorialFollowsThePlayerTests
{
    private static string ColdOpen => ObjectiveTracker.Plain(MentorVoice.Speak(TutorialFlow.FirstMorningBeatText));

    [TestCase]
    public void WalkingIntoTheForge_RetiresTheColdOpen()
    {
        MainUi.FirstMorningBeatPending = true; // what NewGameSelect's Begin press sets
        var ui = MountMainUi();
        try
        {
            AssertThat(ui.Mentor.Visible && ui.Mentor.CurrentLine == ColdOpen)
                .OverrideFailureMessage("Fixture guard: a fresh Begin must open with Bryn's cold open on screen.")
                .IsTrue();

            ui.Town.FindBuilding("forge").RaisePick(); // the real E / click terminus

            AssertThat(ui.Town.InteriorActive)
                .OverrideFailureMessage("Fixture guard: picking the forge must put the player inside it.")
                .IsTrue();
            AssertThat(ui.Mentor.Visible && ui.Mentor.CurrentLine == ColdOpen)
                .OverrideFailureMessage("Bryn's square-side cold open was still on screen inside the forge (Brian's note 5).")
                .IsFalse();
        }
        finally
        {
            MainUi.FirstMorningBeatPending = false;
            Unmount(ui);
        }
    }

    [TestCase]
    public void OpeningTheForgeDrawer_NamesTheBuyButton_AndClosingItPutsTheLineBack()
    {
        var ui = MountMainUi();
        try
        {
            ui.Town.FindBuilding("forge").RaisePick();
            var inRoom = ui.Objective.Reason.Text;

            ui.OpenPanel("Forge");
            var drawerOpen = ui.Objective.Reason.Text;

            AssertThat(drawerOpen)
                .OverrideFailureMessage($"With the forge drawer open the line still read: \"{drawerOpen}\"")
                .Contains("Buy 2");
            AssertThat(drawerOpen).IsNotEqual(inRoom);

            // Walked up to the shelf instead: no recipe card is on screen, so no "Press Buy 2".
            ui.Forge.FocusSection("materials");
            ui.RefreshAll();
            AssertThat(ui.Objective.Reason.Text).IsEqual("Buy 2 copper here.");

            ui.Drawer.Close();

            AssertThat(ui.Objective.Reason.Text)
                .OverrideFailureMessage("Closing the drawer left the line naming a button that is no longer on screen.")
                .IsEqual(inRoom);
        }
        finally { Unmount(ui); }
    }
}
#endif
