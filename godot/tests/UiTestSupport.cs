#if GDUNIT_TESTS
using System;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using GameSim.Contracts;
using Godot;
using GodotClient.Panels;
using GodotClient.Ui;

namespace GodotClient.Tests;

/// <summary>Helpers for driving the U11 panels through their real Controls.</summary>
public static class UiTestSupport
{
    /// <summary>Hard cap on ticks per day: a stuck phase machine fails the test instead of
    /// hanging. Above any real day length (3 today, 5 after staged-plan U2).</summary>
    public const int MaxPhasesPerDay = 8;

    /// <summary>
    /// Advance whole days WITHOUT hardcoding a day's phase count (loop-until-Morning): tick
    /// AdvancePhase() until the sim reports Morning again. Day-length agnostic by design —
    /// green on the 3-tick day (today) and the 5-tick staged-resolution kernel (staged-plan
    /// U2) alike. The DayPhase enum grew two values (contracts PR #34) one PR BEFORE the day
    /// grows two ticks (U2), so counting phases — <c>Enum.GetValues&lt;DayPhase&gt;().Length</c>
    /// or a literal 3 — would break in exactly that window. Called at a fresh Morning it
    /// advances one full day; called mid-day it finishes the current day.
    /// </summary>
    public static void AdvanceDay(MainUi ui, int days = 1)
    {
        for (var day = 0; day < days; day++)
        {
            var ticks = 0;
            do
            {
                ui.Adapter.AdvancePhase();
                if (++ticks > MaxPhasesPerDay)
                {
                    throw new InvalidOperationException(
                        $"AdvanceDay exceeded {MaxPhasesPerDay} ticks without returning to Morning.");
                }
            }
            while (ui.Adapter.CurrentState.Phase != DayPhase.Morning);
        }
    }

    /// <summary>
    /// Tick AdvancePhase() until the sim sits AT <paramref name="phase"/> (no-op if already
    /// there), capped like <see cref="AdvanceDay"/>. Day-length agnostic — use when a test
    /// needs a specific phase within a day (e.g. day-N Evening) instead of a literal tick count.
    /// </summary>
    public static void AdvanceToPhase(MainUi ui, DayPhase phase)
    {
        var ticks = 0;
        while (ui.Adapter.CurrentState.Phase != phase)
        {
            ui.Adapter.AdvancePhase();
            if (++ticks > MaxPhasesPerDay)
            {
                throw new InvalidOperationException(
                    $"AdvanceToPhase did not reach {phase} within {MaxPhasesPerDay} ticks.");
            }
        }
    }
    /// <summary>Instantiate main_ui.tscn into the live scene tree with the auto-clock gated
    /// and paused.</summary>
    public static MainUi MountMainUi() => MountMainUi(adapterOverride: null);

    /// <summary>
    /// Mount with an injected adapter (U12 scenario tests — e.g., a crafted wipe-day
    /// campaign). Pass null for the default fresh seed-2026 campaign.
    /// </summary>
    /// <param name="adapterOverride">Injected campaign, or null for a fresh seed-2026 one.</param>
    /// <param name="forceGated">
    /// U15: the living clock now defaults to auto-advance ON, and a leftover
    /// <c>ClockSettings</c> file from an earlier test/run could otherwise leak a preference
    /// into this mount. Defaults true — every existing suite drives phases explicitly via
    /// <see cref="AdvanceDay"/>/<see cref="AdvanceToPhase"/>/direct <c>Adapter.AdvancePhase</c>
    /// calls and must see a fully inert clock regardless of persisted state. Pass false only
    /// to observe what <c>MainUi._Ready</c> itself applied (e.g. asserting the persisted
    /// setting/AE1 default landed) before this override would mask it.
    /// </param>
    /// <param name="keepRendering">
    /// Leave the mount's SubViewports rendering. Defaults FALSE — every mount stops rendering unless
    /// a test opts in, and that default is deliberate.
    ///
    /// <para><b>Why the default flipped (2026-08-03).</b> Rendering while a test holds a mount is the
    /// documented gdUnit headless hang, and the guard used to be one hand-written line per test naming
    /// <c>ui.Town.WorldViewport</c>. That line is a list of one, maintained by memory, and it went
    /// stale: <c>MineWatch</c>'s constructor builds a SECOND viewport ("MineViewport") at
    /// <c>UpdateMode.Always</c>, so tests that opened the watch panel kept rendering while the code
    /// above them claimed rendering was off. It cost a full day of debugging, and produced three
    /// confident wrong diagnoses (a "fixed wall-clock cap", a "random flaky test", and a
    /// peak-vs-residue memory theory) before anyone checked the premise.
    ///
    /// <para>So this is no longer something a test must remember. Opting IN is visible in a diff and
    /// needs a reason; forgetting to opt OUT was invisible and needed nothing. Only pass true when the
    /// test genuinely asserts on rendered pixels, and say why at the call site.</para>
    /// </param>
    public static MainUi MountMainUi(SimAdapter? adapterOverride, bool forceGated = true, bool keepRendering = false)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var ui = GD.Load<PackedScene>("res://scenes/panels/main_ui.tscn").Instantiate<MainUi>();
        MainUi.AdapterOverride = adapterOverride; // static handoff (U4) — _Ready consumes it
        tree.Root.AddChild(ui); // triggers _Ready: adapter + panels + bindings
        if (forceGated)
        {
            ui.Clock.Pause();          // tests drive phases explicitly
            ui.Clock.SetAutoAdvance(false); // U15: never let a persisted/ON default fire a tick
        }

        if (!keepRendering)
        {
            // Walks the tree rather than naming a field, so the next viewport anybody adds is covered
            // on the day it is added. See the keepRendering doc for what the naming approach cost.
            DisableAllRendering(ui);
        }

        return ui;
    }

    public static void Unmount(MainUi ui)
    {
        // U4 (shell-and-audio plan, KTD-D): MainUi._Ready sets GetTree().AutoAcceptQuit = false so
        // the real OS close-request path can save first. That is a SceneTree-global flag, not a
        // per-node one, and it survives this instance being freed — a test that mounts MainUi and
        // never exercises "Save & quit"/"Quit game" (which are the only things that flip it back)
        // would otherwise leak `false` into every later suite in this same headless process,
        // including whatever teardown the test runner itself relies on to exit. Reset it BEFORE
        // freeing, mirroring the ClockSettings/TutorialFlow leak guards below.
        ui.GetTree().AutoAcceptQuit = true;

        ui.GetParent()?.RemoveChild(ui);
        ui.Free();

        // U15: every MountMainUi pairs with Unmount (one shared teardown, every call site) —
        // wipe any ClockSettings file a pressed Auto toggle may have written mid-test so a
        // local test run can never leak a persisted "manual mode" preference into the
        // developer's own real Godot user:// data, and no suite can leak one into another.
        MainUi.ClockSettings.DeleteForTests();

        // U23: same leak guard for the tutorial-flow chain's own user:// file — a completed/
        // dismissed flag from one test must never suppress the next suite's tutorial chip.
        TutorialFlow.DeleteForTests();

        // U4: same leak guard for the shell's fullscreen preference (UiSettings) — a test that
        // toggled it via the Settings checkbox or F11 must never leave a persisted choice for a
        // later suite (or the developer's own real user:// data) to inherit.
        UiSettings.DeleteForTests();

        // P2-SCREEN-17: and the campaign save itself, which is the fourth user:// file a test can
        // leave behind and was the only one nothing cleaned up.
        //
        // Harmless for years, because nothing READ it at a moment a test cared about. The
        // replace-confirm changed that: Begin now asks `CampaignSave.Peek()` whether there is a
        // campaign to destroy, so a save written by any earlier suite makes the confirm appear in
        // every later suite that presses Begin expecting a campaign to start. Measured cost of the
        // gap on the day it was found: 34 failures across twelve unrelated suites — TutorialFlow,
        // FirstMorningBeat, WarrantSeed, SurfaceArbiterDiscovery, MarketLife — none of which has
        // anything to do with saving.
        //
        // The leak was always there; the feature only made it visible. Cleared here with its three
        // siblings so the next feature to read a user:// file at a load-bearing moment does not
        // rediscover this the same way.
        //
        // DeleteForTests, never Clear: Clear is production behaviour and also resets ArcSceneFlow's
        // revealed set, which a teardown must not do — ArcScenesTests reveals a scene, unmounts,
        // and then asserts on the caption that scene granted. Using Clear here traded 34 failures
        // for 1, which is the shape of a fix that has not finished.
        CampaignSave.DeleteForTests();

        // U16 (§11.14.14): BuildUi already consumes and clears this on every mount that actually
        // reads it true, so this is belt-and-suspenders only — a test that sets it directly (rather
        // than through NewGameSelect.OnBeginPressed) and then fails before that mount completes
        // must still never leak a pending cold-open beat into a later suite's own MountMainUi().
        MainUi.FirstMorningBeatPending = false;
    }

    /// <summary>
    /// Stop EVERY SubViewport under <paramref name="root"/> from rendering — not just the one you
    /// happen to know about.
    ///
    /// <para><b>Why this exists.</b> Awaiting frames while any SubViewport renders is the documented
    /// gdUnit headless hang, and the usual guard is one hand-written line naming
    /// <c>ui.Town.WorldViewport</c>. That line is a list of one, maintained by memory, and it went
    /// stale: <c>MineWatch</c>'s constructor builds a SECOND viewport ("MineViewport") at
    /// <c>UpdateMode.Always</c>, so a long test that opened the watch panel kept rendering all the
    /// way through while its author believed rendering was off. Measured 2026-08-03 on the
    /// click-through sweep, which disabled Town's viewport and nothing else.</para>
    ///
    /// <para>Walking the tree instead of naming one field means the next viewport anybody adds is
    /// covered on the day it is added, with no test to remember to update.</para>
    /// </summary>
    /// <summary>
    /// P2-HONEST-04: whatever <c>SimPanel.Confirm</c> appends for a genuinely DEFERRED action —
    /// the promise clause, read off the live panel rather than hardcoded.
    ///
    /// <para>Three suites used to pin that clause as literal 2026-08 words ("resolves when",
    /// "Press Advance"). When the copy was rewritten — it named the advance control by its NODE
    /// name, a string no player ever sees, and printed the raw <c>DayPhase</c> enum beside a HUD
    /// printing <c>PhaseVocab</c>'s word — every one of those guards went green while asserting the
    /// absence of a sentence the game had stopped saying. This is the family-C fix: the guard asks
    /// the production code what its own promise clause IS, so no copy rewrite can make it
    /// tautological.</para>
    ///
    /// <para><see cref="GameSim.Contracts.UpgradeForgeAction"/> is one of the three real bell-riders
    /// (<c>ActionTiming.ResolvesImmediately</c> is false for it). If that ever changes, the caller's
    /// own premise assertion is what should fail, not this helper silently.</para>
    /// </summary>
    public static string DeferredPromiseClauseOf(SimPanel panel)
    {
        const string probe = "PROBE-WHAT-HAPPENED";
        var method = typeof(SimPanel).GetMethod("Confirm", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException(
                "SimPanel.Confirm not found by reflection — was it renamed? Update this helper alongside it.");
        var deferred = (string)method.Invoke(panel, new object[] { new UpgradeForgeAction(), probe })!;
        if (!deferred.StartsWith(probe, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"SimPanel.Confirm returned '{deferred}' for a deferred action, which does not begin with "
                + "the caller's own text — this helper can no longer isolate the promise clause.");
        }

        return deferred[probe.Length..];
    }

    public static int DisableAllRendering(Node root)
    {
        var stopped = 0;
        if (root is SubViewport viewport)
        {
            viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            stopped++;
        }

        foreach (var child in root.GetChildren())
        {
            stopped += DisableAllRendering(child);
        }

        return stopped;
    }

    /// <summary>Find a (code-built, unowned) control by name anywhere under root.</summary>
    public static T Find<T>(Node root, string name) where T : Node =>
        root.FindChild(name, recursive: true, owned: false) as T
        ?? throw new InvalidOperationException($"No {typeof(T).Name} named '{name}' under {root.Name}.");

    /// <summary>
    /// C2 (input substrate plan): temporarily replaces every <see cref="InputMap"/> event on
    /// <paramref name="action"/> with <paramref name="temporary"/>, runs <paramref name="body"/>,
    /// then restores the original events — so a test proving "this minigame reads the LIVE
    /// InputMap, not a hardcoded key" never leaks a changed keybinding into whichever test the
    /// gdUnit runner happens to execute next in the same process. <see cref="InputMap"/> is a
    /// process-wide singleton, so this is the one safe way to prove a rebind actually takes effect.
    /// </summary>
    public static void WithTemporaryBinding(string action, InputEventKey temporary, Action body)
    {
        var original = InputMap.ActionGetEvents(action);
        InputMap.ActionEraseEvents(action);
        InputMap.ActionAddEvent(action, temporary);
        try
        {
            body();
        }
        finally
        {
            InputMap.ActionEraseEvents(action);
            foreach (var evt in original)
            {
                InputMap.ActionAddEvent(action, evt);
            }
        }
    }

    /// <summary>Press a button the way a user would — through its pressed signal.</summary>
    public static void Press(Node root, string buttonName) =>
        Find<Button>(root, buttonName).EmitSignal(BaseButton.SignalName.Pressed);

    /// <summary>
    /// Press like <see cref="Press"/> but fail loudly when the control renders Disabled —
    /// the U8 loop's proof that the driven path never leans on a gated-off button (a real
    /// player could not have clicked it, so the test must not either).
    /// </summary>
    public static void PressEnabled(Node root, string buttonName)
    {
        var button = Find<Button>(root, buttonName);
        if (button.Disabled)
        {
            throw new InvalidOperationException($"Button '{buttonName}' was Disabled at press time.");
        }

        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    /// <summary>Opens an item's card in the Shop by clicking its shelf slot, or its tile when it is
    /// still in hand. Only the picked item's buttons exist.</summary>
    public static void PickInShop(MainUi ui, int itemId)
    {
        var onShelf = ui.Shop.FindChild($"ShelfCard_{itemId}", recursive: true, owned: false) is not null;
        ClickBox(ui.Shop, onShelf ? $"ShelfCard_{itemId}" : $"UnshelvedCard_{itemId}");
    }

    /// <summary>A plain left click on a named box: the press and the release its own handler sees.</summary>
    public static void ClickBox(Node root, string name)
    {
        var box = Find<Control>(root, name);
        box._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
        box._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false });
    }

    /// <summary>
    /// What a player does right after the Evening bell: read the night's ledger (it opens the moment
    /// the Evening ends, <c>LedgerBeforeNextDayTests</c>) and the raid forecast it chains to, then
    /// close both. A no-op when neither is open.
    /// </summary>
    public static void ReadTheNightsLedger(MainUi ui)
    {
        if (ui.Ledger.Visible)
        {
            PressEnabled(ui.Ledger, "CloseLedger");
        }

        if (ui.Forecast.Visible)
        {
            PressEnabled(ui.Forecast, "ForecastClose");
        }
    }

    /// <summary>Left-click a plain Control (U12 town markers) — through its gui_input signal.</summary>
    public static void Click(Control control) =>
        control.EmitSignal(
            Control.SignalName.GuiInput,
            new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });

    /// <summary>
    /// World-rework U8 (gate G1) — RED, kept for the record, NOT on the passing path.
    /// Attempted: left-click a WORLD position inside a SubViewport by pushing a
    /// mouse-motion then a mouse-button <see cref="InputEventMouseButton"/> through
    /// <see cref="SubViewport.PushInput"/> (positions transformed world→viewport-local via
    /// <see cref="Viewport.CanvasTransform"/> so it stays correct under a scrolled
    /// Camera2D), with physics frames settled both before and after the push.
    /// Verdict (observed on a real Godot_v4.6.3-stable_mono_win64 binary via GODOT_BIN,
    /// not just "no runner found"): the click never reaches Area2D physics picking in
    /// gdUnit4Net's headless run — see <c>Area2dPickingSpikeTests</c> for the red output.
    /// Do not build tests on this path. Use <see cref="TryClickArea"/> instead.
    /// </summary>
    public static async Task ClickWorld(SubViewport viewport, Vector2 worldPos)
    {
        var screenPos = viewport.CanvasTransform * worldPos;

        viewport.PushInput(
            new InputEventMouseMotion { Position = screenPos, GlobalPosition = screenPos },
            inLocalCoords: true);
        viewport.PushInput(
            new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = screenPos, GlobalPosition = screenPos },
            inLocalCoords: true);
        viewport.PushInput(
            new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = screenPos, GlobalPosition = screenPos },
            inLocalCoords: true);

        await SettlePhysics(viewport);
    }

    /// <summary>
    /// World-rework U8 (gate G1) FALLBACK — the seam tests must actually use. Since headless
    /// physics picking is unproven (see <see cref="ClickWorld"/>), world-clickable Area2D
    /// nodes are driven directly: this reimplements the same rectangle hit-test the engine's
    /// picking pass would do (centered on <paramref name="area"/>'s global position, against
    /// its first <see cref="RectangleShape2D"/> child), and on a hit emits the SAME
    /// <see cref="Area2D.SignalName.InputEvent"/> signal real picking would emit — so
    /// production click-handling code does not need to know it is under test. Mirrors the
    /// existing <see cref="Click"/> seam for Controls (drives GuiInput directly rather than
    /// real OS input). Camera-agnostic by construction: it hit-tests in world space, so a
    /// scrolled Camera2D cannot desync it the way a screen-coordinate helper could.
    /// Returns whether the point hit (so miss-case tests can assert on the return value too).
    /// </summary>
    public static bool TryClickArea(Area2D area, Vector2 worldPos)
    {
        foreach (var child in area.GetChildren())
        {
            if (child is not CollisionShape2D { Disabled: false, Shape: RectangleShape2D rect } shape)
            {
                continue;
            }

            var local = worldPos - (area.GlobalPosition + shape.Position);
            if (Mathf.Abs(local.X) > rect.Size.X / 2f || Mathf.Abs(local.Y) > rect.Size.Y / 2f)
            {
                continue;
            }

            area.EmitSignal(
                Area2D.SignalName.InputEvent,
                area.GetViewport(),
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true },
                0);
            return true;
        }

        return false;
    }

    /// <summary>
    /// World-rework U8 (gate G1) MANUAL-SMOKE RECIPE — not automated, never runs in CI.
    /// <see cref="TryClickArea"/> intentionally bypasses the engine's own picking pass, so it
    /// cannot catch a regression IN that pass. Run this by hand once per milestone that
    /// touches world-click wiring (U14 TownWorld promotion, any later Area2D interactable):
    /// launch the real game (`dotnet run` / the Godot editor's Play), hover and left-click a
    /// world-clickable Area2D on screen, and confirm the expected in-game reaction fires.
    /// If it does not, physics picking itself is broken — a defect this suite cannot see.
    /// </summary>
    public const string ManualSmokeRecipe =
        "Launch the real game, left-click a world-clickable Area2D, confirm its in-game " +
        "reaction fires. TryClickArea cannot catch a regression in real picking.";

    /// <summary>All user-visible text rendered under a control (labels, buttons, item lists).</summary>
    public static string RenderedText(Node root)
    {
        var text = new StringBuilder();
        Collect(root, text);
        return text.ToString();
    }

    private static void Collect(Node node, StringBuilder text)
    {
        switch (node)
        {
            case Label label:
                text.AppendLine(label.Text);
                break;
            case Button button:
                text.AppendLine(button.Text);
                break;
            case ItemList list:
                for (var i = 0; i < list.ItemCount; i++)
                {
                    text.AppendLine(list.GetItemText(i));
                }

                break;
        }

        foreach (var child in node.GetChildren())
        {
            Collect(child, text);
        }
    }

    /// <summary>
    /// P007 U8 cross-screen smoke guard: let container layout settle over a few real process
    /// frames before reading geometry. A container's <c>queue_sort()</c> is deferred, and nested
    /// containers can cascade across several frames, so <see cref="Control.Size"/>/
    /// <see cref="Control.GetCombinedMinimumSize"/> read immediately after a mutation (a mount, a
    /// tab switch, a Refresh) can still show stale — often zero — values without this pump.
    /// Mirrors <c>LayoutTests</c>' private helper of the same shape, promoted here so any suite
    /// asserting layout geometry can reuse it.
    /// </summary>
    public static async Task SettleLayout(Node node)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < 3; i++)
        {
            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    /// <summary>
    /// Condition-waiting twin of <see cref="SettleLayout"/>, for the narrower case
    /// <see cref="SettleLayout"/> is NOT for: a single mutation whose effect must propagate before
    /// an assertion reads it, where that effect IS expressible as one boolean (unlike a general
    /// container layout cascade, which has no single value to poll — <see cref="SettleLayout"/>
    /// still owns that case). Diagnosed 2026-09-04: <c>OffCameraPointerTests</c>' own camera-move
    /// assertion flaked in CI twice in one day under a fixed 3-frame <see cref="SettleLayout"/>
    /// pump, because "3 frames" is a GUESSED duration, not the condition itself — CI is slower on
    /// wall-clock but FASTER per-frame (rendering disabled), so 3 frames can elapse before the one
    /// frame's worth of real propagation the assertion actually needs has landed.
    ///
    /// <para>Checks <paramref name="until"/> BEFORE each pump (so an already-true predicate never
    /// waits a single frame), then pumps one real process frame and checks again, up to
    /// <paramref name="frameBudget"/> times. On exhausting the budget without <paramref
    /// name="until"/> ever holding, throws naming <paramref name="conditionDescription"/> — a bare
    /// "timed out" teaches nothing about what to fix; the condition that never became true is the
    /// whole point of the message.</para>
    /// </summary>
    public static async Task SettleUntil(
        Node node, Func<bool> until, int frameBudget, string conditionDescription)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < frameBudget; i++)
        {
            if (until())
            {
                return;
            }

            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }

        if (!until())
        {
            throw new InvalidOperationException(
                $"SettleUntil timed out after {frameBudget} frames waiting for: {conditionDescription}");
        }
    }

    /// <summary>
    /// World-rework U8: pump a few physics frames so 2D physics-space mutations (a freshly
    /// added CollisionShape2D, a camera scroll, a queued picking event) are committed before
    /// the test reads results. The physics twin of <see cref="SettleLayout"/>.
    /// </summary>
    public static async Task SettlePhysics(Node node)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < 3; i++)
        {
            await node.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
        }
    }

    /// <summary>
    /// U20: pump both process AND physics frames for real, letting the engine's own
    /// <c>_Process</c>/<c>_PhysicsProcess</c> run at their normal cadence — the avatar/world-input
    /// twin of <see cref="SettlePhysics"/>, just for longer stretches (walking a real distance, or
    /// letting a click-to-move path settle, needs many ticks). Deliberately real engine frames
    /// rather than manual method calls, so a WASD/collision test exercises the exact same code
    /// path production does.
    /// </summary>
    public static async Task PumpWorldFrames(Node node, int frames)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < frames; i++)
        {
            await node.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await node.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
        }
    }

    /// <summary>
    /// P007 U8 cross-screen smoke guard: true iff the U1 Theme cascade (<see cref="GameTheme.
    /// Build"/>, assigned ONLY at the <c>MainUi</c> root) reaches <paramref name="panel"/> at a
    /// legible size. <see cref="Control.GetThemeDefaultFontSize"/> walks the ancestor chain for
    /// the nearest assigned <see cref="Theme"/> and returns THAT theme's <c>DefaultFontSize</c> —
    /// so this reads the cascade source itself rather than probing an arbitrary descendant
    /// Label. Deliberately NOT a Label-text probe: several panels carry Labels with intentional
    /// LOCAL per-node overrides (Town's building/gate markers, <c>UiKit.StatChip</c>/Section-
    /// header pills) smaller than the legibility floor by design, which would make a Label-probe
    /// a false negative even though the cascade itself reaches the panel fine.
    /// </summary>
    public static bool ThemeReachesPanel(Control panel) =>
        panel.GetThemeDefaultFontSize() >= GameTheme.LegibilityFloor;

    /// <summary>
    /// P007 U8 cross-screen smoke guard: true iff <paramref name="control"/> laid out to a real,
    /// non-zero footprint — the general panel-level guard against the "one-character-per-line"
    /// layout-collapse *class* (R7/R15) that <c>LayoutTests</c> hunts at the individual-autowrap-
    /// label instance level. Checks the settled <see cref="Control.Size"/> OR
    /// <see cref="Control.GetCombinedMinimumSize"/>, whichever is non-zero, since a fixed-
    /// <c>CustomMinimumSize</c> widget can report a healthy minimum a frame before its parent's
    /// Size catches up (call after <see cref="SettleLayout"/>, on a control whose tab is current
    /// — a hidden <c>TabContainer</c> page is never laid out).
    /// </summary>
    public static bool HasNonDegenerateLayout(Control control) =>
        (control.Size.X > 1f && control.Size.Y > 1f) ||
        (control.GetCombinedMinimumSize().X > 1f && control.GetCombinedMinimumSize().Y > 1f);

    /// <summary>
    /// T5 (T6 click-to-move consumes this): the 3D twin of <see cref="TryClickArea"/> — headless
    /// physics *picking* is unproven on this build (G1 verdict), so a 3D click-target Area3D is
    /// driven directly instead: reimplements the same point-in-box hit test real picking would do
    /// (centered on <paramref name="area"/>'s global position, against its first <see
    /// cref="BoxShape3D"/> child), and on a hit emits the SAME 5-arg <c>Area3D.InputEvent</c>
    /// signal (<c>camera, event, position, normal, shape_idx</c>) real picking would emit — so
    /// production click-handling code does not need to know it is under test. Returns whether the
    /// point hit (so miss-case tests can assert on the return value too).
    /// </summary>
    public static bool TryClickArea3D(Area3D area, Camera3D camera, Vector3 worldPos)
    {
        foreach (var child in area.GetChildren())
        {
            if (child is not CollisionShape3D { Disabled: false, Shape: BoxShape3D box } shape)
            {
                continue;
            }

            var local = worldPos - (area.GlobalPosition + shape.Position);
            var half = box.Size / 2f;
            if (Mathf.Abs(local.X) > half.X || Mathf.Abs(local.Y) > half.Y || Mathf.Abs(local.Z) > half.Z)
            {
                continue;
            }

            area.EmitSignal(
                Area3D.SignalName.InputEvent,
                camera,
                new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true },
                worldPos,
                Vector3.Up,
                0);
            return true;
        }

        return false;
    }
}
#endif
