#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using GodotClient.Tools;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Live replay, 2027-01-01, after the geometry-only fix: on a fresh save, first forge entry, no
/// drawer open, the playtest probe still found the objective card's More / Again / Skip buttons
/// under the mentor lesson ("pointer is over VBoxContainer 'MentorBannerBody'"). This drives the
/// same route end to end (walk in, lesson fires, layout settles) and asks the same probe.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ForgeEntryLessonClearsObjectiveTests
{
    [TestCase]
    public async Task FirstForgeEntry_TheLessonLeavesTheObjectiveButtonsReachable()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var bridge = new AgentPlaytestBridge(ui);
            await bridge.Apply(ui, new AgentCommand("key", "interact", Why: "walk into the forge"));

            var player = new HumanPlayer(ui);
            AssertThat(await player.WaitUntil(() => ui.Town.InteriorActive))
                .OverrideFailureMessage("Setup check: the interact press at spawn did not enter the forge.")
                .IsTrue();
            await PumpWorldFrames(ui, 12);

            AssertThat(ui.Mentor.Visible)
                .OverrideFailureMessage("Setup check: no lesson is showing on first forge entry, so nothing can cover the card.")
                .IsTrue();
            AssertThat(ui.Objective.IsVisibleInTree())
                .OverrideFailureMessage("Setup check: the objective card is not on screen.")
                .IsTrue();

            var outcome = await bridge.Apply(ui, new AgentCommand("probe"));

            AssertThat(outcome)
                .OverrideFailureMessage($"The first-forge lesson covers an objective button. Probe said: {outcome}")
                .NotContains("Objective");
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
