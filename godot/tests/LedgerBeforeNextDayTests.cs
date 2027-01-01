#if GDUNIT_TESTS
using GameSim;
using GameSim.Contracts;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Playtest finding, day 1: the player hurried the day along, snuffed the lanterns and pressed on
/// within a second or two. The Return Ritual holds the day-end Ledger back a few seconds after the
/// Evening tick, so the next press moved the day forward first, and "Evening Ledger — Day 1" opened
/// on day 2 during the quest, over the HUD, catching the next click. The night's ledger must come
/// before the next day moves on.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class LedgerBeforeNextDayTests
{
    private static GameState Day1Evening() =>
        GameComposition.NewCampaign(4243) with { Day = 1, Phase = DayPhase.Evening };

    [TestCase]
    public void ABellPress_WhileTheLedgerIsPending_OpensTheLedger_AndDoesNotMoveTheDay()
    {
        var ui = MountMainUi(new SimAdapter(Day1Evening()));
        try
        {
            ui.Adapter.AdvancePhase(); // completes Evening: arms the Return Ritual
            AssertThat(ui.LedgerDelayRemaining > 0)
                .OverrideFailureMessage("Setup check: completing Evening did not arm the ledger reveal.")
                .IsTrue();
            AssertThat(ui.Ledger.Visible)
                .OverrideFailureMessage("Setup check: the ledger opened at once; the reveal delay this test is about is gone.")
                .IsFalse();

            var dayBefore = ui.Adapter.CurrentState.Day;
            var phaseBefore = ui.Adapter.CurrentState.Phase;

            Find<Button>(ui, "AdvancePhase").EmitSignal(BaseButton.SignalName.Pressed);

            AssertThat(ui.Ledger.Visible)
                .OverrideFailureMessage("A bell press during the reveal delay did not open the night's ledger.")
                .IsTrue();
            AssertThat(ui.Adapter.CurrentState.Day)
                .OverrideFailureMessage("The press moved the day on before the night's ledger was shown.")
                .IsEqual(dayBefore);
            AssertThat(ui.Adapter.CurrentState.Phase)
                .OverrideFailureMessage($"The press advanced the phase from {phaseBefore} before the ledger was shown.")
                .IsEqual(phaseBefore);
            AssertThat(ui.LedgerDelayRemaining).IsEqual(0.0);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void TheReveal_StillComesOnItsOwn_WhenThePlayerWaits()
    {
        var ui = MountMainUi(new SimAdapter(Day1Evening()));
        try
        {
            ui.Adapter.AdvancePhase();
            for (var i = 0; i < 600 && ui.LedgerDelayRemaining > 0; i++)
            {
                ui._Process(0.016);
            }

            AssertThat(ui.Ledger.Visible)
                .OverrideFailureMessage("Waiting out the Return Ritual no longer opens the ledger.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
