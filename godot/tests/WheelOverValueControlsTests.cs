#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Playtest finding: scrolling the haggle drawer with the mouse wheel stopped dead over the coin
/// stacks, and turned the offer up or down instead. A coin stack (and a price tag, which shares the
/// code) took every wheel turn and kept it. Now the wheel changes the value only once the player has
/// picked the control; passing over it scrolls the drawer.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class WheelOverValueControlsTests
{
    private sealed record Rig(ScrollContainer Scroll, Control Value);

    private static async Task<Rig> Build(MainUi ui, Control value)
    {
        var layer = new CanvasLayer { Name = "WheelTestLayer", Layer = 120 };
        ui.AddChild(layer);
        var scroll = new ScrollContainer { Name = "WheelScroll", Position = new Vector2(100, 100), Size = new Vector2(420, 200) };
        var column = new VBoxContainer();
        scroll.AddChild(column);
        column.AddChild(value);
        column.AddChild(new Control { CustomMinimumSize = new Vector2(400, 900) }); // content to scroll through
        layer.AddChild(scroll);
        await SettleLayout(ui);
        return new Rig(scroll, value);
    }

    private static async Task WheelDownOver(MainUi ui, Control target)
    {
        var at = target.GetGlobalRect().GetCenter();
        var viewport = ui.GetViewport();
        viewport.PushInput(new InputEventMouseMotion { Position = at, GlobalPosition = at });
        await PumpWorldFrames(ui, 2);
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Position = at, GlobalPosition = at });
        viewport.PushInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = false, Position = at, GlobalPosition = at });
        await PumpWorldFrames(ui, 3);
    }

    [TestCase]
    public async Task TheWheel_OverAnUnpickedCoinStack_ScrollsTheDrawer_AndLeavesTheOffer()
    {
        var ui = MountMainUi();
        try
        {
            var stack = new CoinStack { Name = "WheelCoinStack" };
            stack.SetValue(50);
            var rig = await Build(ui, stack);

            await WheelDownOver(ui, stack);

            AssertThat(stack.Value)
                .OverrideFailureMessage($"Scrolling over an unpicked coin stack changed the offer to {stack.Value}.")
                .IsEqual(50);
            AssertThat(rig.Scroll.ScrollVertical > 0)
                .OverrideFailureMessage("Scrolling over the coin stack did not scroll the drawer.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public async Task TheWheel_OverAPickedCoinStack_StillChangesTheOffer()
    {
        var ui = MountMainUi();
        try
        {
            var stack = new CoinStack { Name = "WheelCoinStack" };
            stack.SetValue(50);
            var rig = await Build(ui, stack);
            stack.GrabFocus();

            await WheelDownOver(ui, stack);

            AssertThat(stack.Value)
                .OverrideFailureMessage("The wheel over a coin stack the player picked no longer changes the offer.")
                .IsEqual(40);
            AssertThat(rig.Scroll.ScrollVertical)
                .OverrideFailureMessage("The wheel both changed the picked stack and scrolled the drawer.")
                .IsEqual(0);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public async Task TheWheel_OverAnUnpickedPriceTag_ScrollsTheDrawer_AndLeavesThePrice()
    {
        var ui = MountMainUi();
        try
        {
            var tag = new PriceTag { Name = "WheelPriceTag" };
            tag.SetValue(20);
            var rig = await Build(ui, tag);

            await WheelDownOver(ui, tag);

            AssertThat(tag.Value)
                .OverrideFailureMessage($"Scrolling over an unpicked price tag changed the price to {tag.Value}.")
                .IsEqual(20);
            AssertThat(rig.Scroll.ScrollVertical > 0)
                .OverrideFailureMessage("Scrolling over the price tag did not scroll the drawer.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
