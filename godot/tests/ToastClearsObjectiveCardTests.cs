#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Real-mouse playtest, 2027-01-01: a toast ("The winch's chain hangs taut. It just raises the
/// gate...") showed as "...angs taut. It just raises the gate", because the objective card docks
/// in the same row under the header and covered part of it (the start when the card docks left,
/// as it does during the tutorial; the end when it docks right, as it does in this test).
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ToastClearsObjectiveCardTests
{
    [TestCase]
    public async Task ALiveToast_IsNotCoveredByTheObjectiveCard_AndTheCardReturnsAfterwards()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var banner = ui.FindChild("ToastBanner", recursive: true, owned: false) as Control;
            var label = ui.FindChild("RejectionToast", recursive: true, owned: false) as Label;
            AssertThat(banner).IsNotNull();
            AssertThat(label).IsNotNull();
            AssertThat(ui.Objective.IsVisibleInTree())
                .OverrideFailureMessage("Setup check: the objective card is not on screen.")
                .IsTrue();
            var restingTop = ui.Objective.GetGlobalRect().Position.Y;

            label!.Text = "The winch's chain hangs taut. It just raises the gate — try the muster board or the bounty ledger.";
            banner!.Visible = true;
            await SettleLayout(ui);

            var toast = banner.GetGlobalRect();
            var card = ui.Objective.GetGlobalRect();
            AssertThat(toast.Intersects(card))
                .OverrideFailureMessage(
                    $"The objective card {card} (min {ui.Objective.GetCombinedMinimumSize()}, viewport {ui.GetViewportRect().Size}) overlaps the live toast {toast}. The card must dock below a toast "
                    + "while one is showing, or the start of the message is hidden.")
                .IsFalse();

            banner.Visible = false;
            await SettleLayout(ui);
            AssertThat(ui.Objective.GetGlobalRect().Position.Y)
                .OverrideFailureMessage("The objective card did not return to its resting place after the toast cleared.")
                .IsEqual(restingTop);
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
