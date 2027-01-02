#if GDUNIT_TESTS
using System.Collections.Immutable;
using System.Threading.Tasks;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// Two ways the forge went dead under a real mouse, both found 2027-01-01 by clicking for real:
/// the on-screen Bellows button did nothing on a plain click (it was hold-only, while its label
/// said "tap to toggle"), and after a click on any button outside the minigame (the mentor's
/// "Got it") Shift and Space stopped working for the rest of the craft.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ForgeBellowsClickAndKeyFocusTests
{
    private static async Task<(Control Host, ForgeMinigame Forge)> Mount()
    {
        var host = new Control { Name = "DrawerContentStandIn", Size = new Vector2(600f, 426f) };
        var forge = new ForgeMinigame { Name = "ForgeMinigame" };
        var tree = (SceneTree)Engine.GetMainLoop();
        tree.Root.AddChild(host);
        host.AddChild(forge);
        forge.Configure(
            ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
            ScriptedSession.CraftMaterial,
            ProfessionRegistry.Blacksmith,
            ImmutableSortedSet<string>.Empty,
            day: 0);
        for (var i = 0; i < 4; i++)
        {
            await forge.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        return (host, forge);
    }

    [TestCase]
    public async Task ClickingTheBellowsButton_StartsThePump_AndASecondClickStopsIt()
    {
        var (host, forge) = await Mount();
        try
        {
            forge.BellowsButtonDown();
            forge.BellowsButtonUp();
            AssertThat(forge.IsPumping)
                .OverrideFailureMessage(
                    "A plain click on the Bellows button (down, then up straight away) left the pump off. "
                    + "A click must start the bellows and leave them running; otherwise a player who "
                    + "clicks the button gets a billet that never heats.")
                .IsTrue();

            forge.BellowsButtonDown();
            forge.BellowsButtonUp();
            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("A second click on the Bellows button did not stop the pump.")
                .IsFalse();

            // And the click after that starts it again: the stopping click's release is not mistaken for a tap.
            forge.BellowsButtonDown();
            forge.BellowsButtonUp();
            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("The third click did not start the pump again.")
                .IsTrue();
        }
        finally
        {
            host.QueueFree();
        }
    }

    [TestCase]
    public async Task AKeyPress_TakesTheKeyboardBack_AfterAClickOutsideTheMinigame()
    {
        var (host, forge) = await Mount();
        var outside = new Button { Name = "SomethingOutsideTheMinigame", Text = "Got it" };
        try
        {
            host.GetParent().AddChild(outside);
            outside.GrabFocus();
            AssertThat(forge.HasFocus()).IsFalse();
            outside.Visible = false; // "Got it" was pressed and its card went away

            forge._Input(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = true });

            AssertThat(forge.HasFocus())
                .OverrideFailureMessage(
                    "A key press did not return keyboard focus to the forge minigame after a button "
                    + "outside it had taken focus. Its keys arrive through _GuiInput, which only the "
                    + "focused control receives, so Shift and Space stay dead until the player happens "
                    + "to click the anvil.")
                .IsTrue();
        }
        finally
        {
            outside.QueueFree();
            host.QueueFree();
        }
    }

    /// <summary>The reverse case, from review: a visible button the player tabbed to (a lesson's
    /// "Got it") must keep its key. Taking focus here would swallow the Enter that dismisses the
    /// lesson, and in the quench could plunge instead.</summary>
    [TestCase]
    public async Task AKeyPress_LeavesAVisibleFocusedButtonAlone()
    {
        var (host, forge) = await Mount();
        var gotIt = new Button { Name = "GotIt", Text = "Got it" };
        try
        {
            host.GetParent().AddChild(gotIt);
            gotIt.GrabFocus();

            forge._Input(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space, Pressed = true });

            AssertThat(gotIt.HasFocus())
                .OverrideFailureMessage("The forge minigame took the keyboard from a visible button the player had focused.")
                .IsTrue();
        }
        finally
        {
            gotIt.QueueFree();
            host.QueueFree();
        }
    }

    /// <summary>From review: hold the key, click the button, let go of the key. The key coming up
    /// must not end a pump the mouse started.</summary>
    [TestCase]
    public async Task ReleasingTheKey_DoesNotStopAPumpTheButtonStarted()
    {
        var (host, forge) = await Mount();
        try
        {
            forge.BellowsButtonDown();
            forge.BellowsButtonUp();
            AssertThat(forge.IsPumping).IsTrue();

            forge._GuiInput(new InputEventKey { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = false });

            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("Letting go of the bellows key stopped a pump that a click on the button had started.")
                .IsTrue();
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>From review of #999: click Bellows, cancel the craft, start another. The next
    /// craft must not inherit "the mouse started this pump", or its Shift release is ignored and the
    /// pump never stops.</summary>
    [TestCase]
    public async Task AfterACancelledClick_TheNextCraftsKeyReleaseStopsThePump()
    {
        var (host, forge) = await Mount();
        try
        {
            forge.BellowsButtonDown(); // the mouse is still down when the player cancels
            forge.Cancel();
            forge.Configure(
                ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
                ScriptedSession.CraftMaterial,
                ProfessionRegistry.Blacksmith,
                ImmutableSortedSet<string>.Empty,
                day: 1);

            forge._GuiInput(ShiftKey(pressed: true));
            await WaitPastTheTapWindow(forge);
            forge._GuiInput(ShiftKey(pressed: false));

            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("After a craft was cancelled mid-click, the next craft's Shift hold-and-release left the pump running.")
                .IsFalse();
        }
        finally
        {
            host.QueueFree();
        }
    }

    /// <summary>From review of #999: hold Shift past the tap time, click a button outside the
    /// minigame ("Got it"), let go of Shift. The release must still reach the forge and stop the
    /// pump, though focus moved away between the press and the release.</summary>
    [TestCase]
    public async Task AKeyRelease_AfterAClickOutside_StillStopsTheHeldPump()
    {
        var (host, forge) = await Mount();
        var gotIt = new Button { Name = "GotIt", Text = "Got it" };
        try
        {
            forge.GrabFocus();
            forge._GuiInput(ShiftKey(pressed: true));
            await WaitPastTheTapWindow(forge);
            AssertThat(forge.IsPumping).IsTrue();

            host.GetParent().AddChild(gotIt);
            gotIt.GrabFocus();
            gotIt.Visible = false; // pressed; its card went away

            var release = ShiftKey(pressed: false);
            forge._Input(release);
            if (forge.HasFocus())
            {
                forge._GuiInput(release); // GUI dispatch follows _Input to the focus owner
            }

            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("Letting go of Shift after clicking a button outside the forge left the pump running with no key held.")
                .IsFalse();
        }
        finally
        {
            gotIt.QueueFree();
            host.QueueFree();
        }
    }

    /// <summary>From review of #1025: the same hold, but Shift comes up while the mouse is still
    /// down on "Got it", so the button is visible and focused at the release. The pump must still
    /// stop, and the button must keep its focus.</summary>
    [TestCase]
    public async Task AKeyRelease_WhileAVisibleButtonHoldsFocus_StopsThePump_AndLeavesTheButtonFocused()
    {
        var (host, forge) = await Mount();
        var gotIt = new Button { Name = "GotIt", Text = "Got it" };
        try
        {
            forge.GrabFocus();
            forge._GuiInput(ShiftKey(pressed: true));
            await WaitPastTheTapWindow(forge);
            AssertThat(forge.IsPumping).IsTrue();

            host.GetParent().AddChild(gotIt);
            gotIt.GrabFocus();

            forge._Input(ShiftKey(pressed: false));

            AssertThat(forge.IsPumping)
                .OverrideFailureMessage("Letting go of Shift while a visible button held focus left the pump running.")
                .IsFalse();
            AssertThat(gotIt.HasFocus())
                .OverrideFailureMessage("Stopping the pump took focus from the visible button the player was pressing.")
                .IsTrue();
        }
        finally
        {
            gotIt.QueueFree();
            host.QueueFree();
        }
    }

    private static InputEventKey ShiftKey(bool pressed) =>
        new() { PhysicalKeycode = Key.Shift, Keycode = Key.Shift, Pressed = pressed };

    private static async Task WaitPastTheTapWindow(Node node)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var until = Time.GetTicksMsec() + (ulong)(ForgeMinigame.BellowsTapMaxHoldSeconds * 1000) + 100;
        while (Time.GetTicksMsec() < until)
        {
            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task AKeyPress_LeavesATextFieldAlone()
    {
        var (host, forge) = await Mount();
        var field = new LineEdit { Name = "ATextField" };
        try
        {
            host.GetParent().AddChild(field);
            field.GrabFocus();

            forge._Input(new InputEventKey { PhysicalKeycode = Key.Space, Keycode = Key.Space, Pressed = true });

            AssertThat(field.HasFocus())
                .OverrideFailureMessage("The forge minigame took focus away from a text field the player was typing in.")
                .IsTrue();
        }
        finally
        {
            field.QueueFree();
            host.QueueFree();
        }
    }
}
#endif
