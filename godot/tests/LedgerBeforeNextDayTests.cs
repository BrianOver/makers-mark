#if GDUNIT_TESTS
using GameSim;
using GameSim.Contracts;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Playtest findings, day 1: "Evening Ledger — Day 1" opened on day 2, over the HUD, under the
/// next click. It used to wait out a 3 s Return Ritual after the Evening tick, and by then the
/// player had moved on. Decision 2027-01-01 (reversible): the press that ends the Evening opens
/// the night's ledger at once, and the clock holds while it is open. Not taken: holding the HUD on
/// "Night" until it closes (the HUD behind the modal is dimmed).
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class LedgerBeforeNextDayTests
{
    private static GameState Day1Evening() =>
        GameComposition.NewCampaign(4243) with { Day = 1, Phase = DayPhase.Evening };

    [TestCase]
    public void SnuffingTheLanterns_OpensTheNightsLedgerAtOnce()
    {
        var ui = MountMainUi(new SimAdapter(Day1Evening()));
        try
        {
            AssertThat(ui.Ledger.Visible).IsFalse();

            Find<Button>(ui, "AdvancePhase").EmitSignal(BaseButton.SignalName.Pressed); // "Snuff the lanterns"

            AssertThat(ui.Ledger.Visible)
                .OverrideFailureMessage("The press that ended the Evening did not open the night's ledger at once.")
                .IsTrue();
            AssertThat(ui.Ledger.ShownDay).IsEqual(1);
            AssertThat(ui.Clock.Playing)
                .OverrideFailureMessage("The clock kept running behind the open ledger.")
                .IsFalse();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>An action queued during Evening reaches the same handler with no tick at all. It
    /// used to re-arm the reveal, so a purchase made at Evening popped the ledger again.</summary>
    [TestCase]
    public void AnActionDuringEvening_DoesNotReopenTheLedger()
    {
        var ui = MountMainUi(new SimAdapter(Day1Evening()));
        try
        {
            var lastCompleted = ui.LastCompletedDay;
            ui.Adapter.Queue(new CraftAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial));
            ui._Process(5.0); // past the old 3 s reveal delay, which this bug used to re-arm

            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(DayPhase.Evening);
            AssertThat(ui.Ledger.Visible)
                .OverrideFailureMessage("A craft during Evening, with no tick, opened the ledger.")
                .IsFalse();
            AssertThat(ui.LastCompletedDay)
                .OverrideFailureMessage("A craft during Evening was booked as a completed Evening.")
                .IsEqual(lastCompleted);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void WhileTheLedgerIsOpen_TheNextDayDoesNotMove()
    {
        var ui = MountMainUi(new SimAdapter(Day1Evening()));
        try
        {
            Find<Button>(ui, "AdvancePhase").EmitSignal(BaseButton.SignalName.Pressed);
            var day = ui.Adapter.CurrentState.Day;
            var phase = ui.Adapter.CurrentState.Phase;

            ui._Process(10.0); // a long wait behind the modal

            AssertThat(ui.Ledger.Visible).IsTrue();
            AssertThat(ui.Adapter.CurrentState.Day).IsEqual(day);
            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(phase);
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
