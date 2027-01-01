#if GDUNIT_TESTS
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotClient.Tools;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// The playtest harness's <c>probe</c> command decides which on-screen buttons a real mouse can
/// reach. Three ways it used to answer wrong, each pinned here with a button the test places on a
/// top canvas layer of its own, so nothing else in the game covers it:
/// <list type="bullet">
/// <item>a button fully covered by its own child set to <c>MouseFilter.Stop</c> read as reachable,
/// because the pointer was "inside" the button; the child keeps every click;</item>
/// <item>a button scrolled half out of its ScrollContainer was skipped as "scrolled out of view"
/// because only its centre was checked, though a player sees and clicks the other half;</item>
/// <item>a button hanging off the window's edge was reported "OFF SCREEN" when part of it shows.</item>
/// </list>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class AgentPlaytestProbeTests
{
    private static CanvasLayer TopLayer(MainUi ui)
    {
        var layer = new CanvasLayer { Name = "ProbeTestLayer", Layer = 120 };
        ui.AddChild(layer);
        return layer;
    }

    private static async Task<string> Probe(MainUi ui) =>
        await new AgentPlaytestBridge(ui).Apply(ui, new AgentCommand("probe"));

    [TestCase]
    public async Task AButtonCoveredByItsOwnStopChild_IsNotReachable()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var button = new Button { Name = "ProbeCoveredButton", Text = "Covered", Position = new Vector2(300, 300), Size = new Vector2(160, 48) };
            var cover = new Panel { Name = "ProbeCover", MouseFilter = Control.MouseFilterEnum.Stop };
            button.AddChild(cover);
            cover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            TopLayer(ui).AddChild(button);

            var outcome = await Probe(ui);

            AssertThat(outcome)
                .OverrideFailureMessage($"A button fully covered by a Stop child was called reachable. Probe said: {outcome}")
                .Contains("ProbeCoveredButton at");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public async Task AButtonWhoseChildPassesTheClick_IsReachable()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var button = new Button { Name = "ProbePassButton", Text = "Pass", Position = new Vector2(300, 300), Size = new Vector2(160, 48) };
            var icon = new Panel { Name = "ProbePassIcon", MouseFilter = Control.MouseFilterEnum.Pass };
            button.AddChild(icon);
            icon.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            TopLayer(ui).AddChild(button);

            var outcome = await Probe(ui);

            AssertThat(outcome)
                .OverrideFailureMessage($"A button whose child passes clicks up was called blocked. Probe said: {outcome}")
                .NotContains("ProbePassButton");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public async Task AButtonHalfScrolledOutOfView_IsProbedAtTheHalfThatShows()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var layer = TopLayer(ui);
            var scroll = new ScrollContainer { Name = "ProbeScroll", Position = new Vector2(300, 300), Size = new Vector2(200, 100) };
            var column = new VBoxContainer { Name = "ProbeColumn" };
            scroll.AddChild(column);
            column.AddChild(new Control { CustomMinimumSize = new Vector2(180, 76) });
            // With the column's default 4px separation the button takes rows 80..128: its top 20px show
            // inside the 100px window and its centre (104) is clipped.
            column.AddChild(new Button { Name = "ProbeHalfShownButton", Text = "Half", CustomMinimumSize = new Vector2(180, 48) });
            column.AddChild(new Control { CustomMinimumSize = new Vector2(180, 200) });
            layer.AddChild(scroll);

            // A Stop blocker over the half that shows, so a probe that really checks it must say blocked.
            var blocker = new Panel { Name = "ProbeBlocker", MouseFilter = Control.MouseFilterEnum.Stop, Position = new Vector2(300, 370), Size = new Vector2(200, 30) };
            layer.AddChild(blocker);
            await SettleLayout(ui);

            var outcome = await Probe(ui);

            // Naming the blocker proves the probe checked the half that shows: a probe at the
            // clipped centre would land below the blocker and name something else.
            AssertThat(outcome)
                .OverrideFailureMessage($"A half-visible button under a blocker was not probed at the half that shows. Probe said: {outcome}")
                .Contains("ProbeHalfShownButton at");
            AssertThat(outcome)
                .OverrideFailureMessage($"The half-visible button was reported, but not as covered by the blocker. Probe said: {outcome}")
                .Contains("'ProbeBlocker'");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public async Task AButtonHangingOffTheWindowEdge_IsReportedAsPartlyOffScreen()
    {
        var ui = MountMainUi();
        try
        {
            await SettleLayout(ui);
            var window = ui.GetViewport().GetVisibleRect();
            var button = new Button
            {
                Name = "ProbeEdgeButton",
                Text = "Edge",
                Position = new Vector2(window.End.X - 40, 300),
                Size = new Vector2(160, 48),
            };
            TopLayer(ui).AddChild(button);

            var outcome = await Probe(ui);

            AssertThat(outcome)
                .OverrideFailureMessage($"A button with 40px showing at the window's edge was not called partly off screen. Probe said: {outcome}")
                .Contains("ProbeEdgeButton: PARTLY OFF SCREEN");
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
