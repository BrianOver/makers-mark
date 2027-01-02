#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotClient.Town2d;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// W1-6 (#1011, Brian's note 6): on the Craft step the course pointed at the anvil, but the
/// furnace's bright ember box outshone the anvil's faint pulse, so the player read "go to the
/// furnace". This walks the real first-day path (enter the forge, press the real Buy button twice)
/// and checks what the room shows once the step has moved on to Craft: the anvil is the one station
/// with the pulse and an arrow over it, and every other station, the furnace included, is dimmed.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TutorialStationFocusTests
{
    [TestCase]
    public async Task OnTheCraftStep_TheAnvilCarriesTheArrow_AndTheFurnaceStepsBack()
    {
        var ui = MountMainUi();
        try
        {
            ui.Town.EnterInterior("forge");
            await SettleLayout(ui);

            var buy = Find<Button>(ui.Forge, "BuyMat_copper");
            buy.EmitSignal(BaseButton.SignalName.Pressed);
            buy = Find<Button>(ui.Forge, "BuyMat_copper");
            buy.EmitSignal(BaseButton.SignalName.Pressed);
            await SettleLayout(ui);

            AssertThat(ui.Tutorial.Step)
                .OverrideFailureMessage("Fixture guard: two copper bought on day 1 must move the course on to Craft.")
                .IsEqual(TutorialStep.Craft);

            var anvil = ui.Town.FindStation("forge", "anvil");
            var furnace = ui.Town.FindStation("forge", "furnace");

            AssertThat(anvil.IsTutorialPulsing)
                .OverrideFailureMessage("The Craft step must point at the anvil.")
                .IsTrue();
            AssertThat(anvil.TutorialArrow is { Visible: true })
                .OverrideFailureMessage("The anvil must carry the tutorial arrow while the Craft step points at it.")
                .IsTrue();
            AssertThat(anvil.Modulate)
                .OverrideFailureMessage("The pointed station must never be dimmed.")
                .IsEqual(Colors.White);
            AssertThat(furnace.Modulate)
                .OverrideFailureMessage("The furnace must step back while the anvil carries the pulse; at full strength its ember box outshines the anvil.")
                .IsEqual(Building2D.DampedStationModulate);
            AssertThat(furnace.TutorialArrow is { Visible: true })
                .OverrideFailureMessage("Only the pointed station carries the arrow.")
                .IsFalse();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void WhenTheAnchorClears_EveryStationIsFullStrength_AndTheArrowIsGone()
    {
        var ui = MountMainUi();
        try
        {
            ui.Town.EnterInterior("forge");
            var anvil = ui.Town.FindStation("forge", "anvil");
            var furnace = ui.Town.FindStation("forge", "furnace");

            ui.Overlay.RefreshAnchor(TutorialAnchor.ForStation("forge", "anvil"), ui.Town, ui.Drawer, ui);
            ui.Overlay.RefreshAnchor(TutorialAnchor.None, ui.Town, ui.Drawer, ui);

            AssertThat(furnace.Modulate).IsEqual(Colors.White);
            AssertThat(anvil.Modulate).IsEqual(Colors.White);
            AssertThat(anvil.TutorialArrow is { Visible: true })
                .OverrideFailureMessage("The arrow must hide the moment the course stops pointing at the station.")
                .IsFalse();
        }
        finally { Unmount(ui); }
    }
}
#endif
