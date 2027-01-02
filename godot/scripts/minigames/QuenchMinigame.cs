using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Contracts;
using GameSim.Crafting;
using GameSim.Professions;
using Godot;
using GodotClient.Ui;

namespace GodotClient.Minigames;

/// <summary>
/// U7 (2026-08-04-001 "verify by playing" plan): ACT 2 of the two-act forge — "then you squelch
/// the item" (the owner's own description). A single TIMED plunge: heat keeps falling on its own
/// once <see cref="ForgeMinigame"/> hands off (no bellows here — Act 1 already spent that skill),
/// x auto-advances from <see cref="ForgeMinigame.ShapingFinishPermille"/> to 1000 over
/// <see cref="QuenchDurationSeconds"/>, and the player has exactly ONE decisive input —
/// <see cref="Plunge"/> — to lock the quench in. Pressing while heat sits inside
/// <see cref="BandHalfWidthPermille"/> of the target trough (<see cref="TargetTroughPermille"/>,
/// the SAME <c>ForgePath.HeatAt</c> the sim scores against) is a good quench; waiting out the
/// timer auto-plunges at whatever heat is left, so the act can never hang.
///
/// <para><b>Short and decisive by construction.</b> The timer is fixed regardless of skill — this
/// act is about TIMING, not endurance — but a player who reads the gauge and plunges the instant
/// it enters the band finishes well before the timeout rather than waiting out the full window
/// (measured via a standalone harness referencing the REAL <c>ForgePath</c> directly: a decisive
/// plunge off a typical Act 1 hand-off heat lands in roughly 1-3s, chaining with Act 1's own ~8.6s
/// skilled run to ~9.7s combined — under the plan's ~10s bar — against the ~4.0s a passive player
/// gets from the auto-timeout alone). <see cref="BandHalfWidthPermilleForTier"/> narrows for
/// higher-tier metal (R6's "high metals are more precise") — a pure function, independent of Act 1's
/// skill-curve knob (<see cref="ForgeMinigame.RequiredStrikes"/>), so the two owner asks ("faster
/// with skill" / "more precise at high tier") come from one coherent skill-curve SYSTEM without
/// being the same number.</para>
///
/// <para><b>Owns the ONE <see cref="CraftAction"/> (PKD8 single-action contract).</b> Act 1 never
/// builds one — it only has a partial trace. This class completes the trace with its own
/// quench-zone samples, submits it to the SAME pure <c>ForgeScorer</c> the old single-meter overlay
/// used (read-only, for the UI preview only), and raises <see cref="Finished"/> EXACTLY ONCE, on
/// <see cref="Plunge"/> (manual or auto-timeout). <see cref="Cancel"/> raises <see cref="Cancelled"/>
/// instead and the caller queues nothing — same as Act 1, so cancelling here ALSO leaves no spent
/// material: nothing was ever queued until this point either way.</para>
///
/// <para><b>Adapter-only (KTD2):</b> integer trace only, no floats/RNG/wall-clock crossing the
/// boundary. Plain 2D <see cref="Control"/> canvas — never a 3D <c>SubViewport</c>.</para>
/// </summary>
public sealed partial class QuenchMinigame : PanelContainer
{
    public const double SampleIntervalSeconds = ForgeMinigame.SampleIntervalSeconds;
    public const int MaxSamples = ForgeMinigame.MaxSamples;

    /// <summary>Fixed real-time window for the whole act — "roughly five seconds" per the plan,
    /// picked slightly under so a decisive plunge plus Act 1 comfortably clears the "~10s combined"
    /// bar even on the slowest legal path (auto-timeout).</summary>
    public const double QuenchDurationSeconds = 4.0;

    /// <summary>Heat falls far faster here than Act 1's ambient drain (<see
    /// cref="ForgeMinigame.HeatDrainPermillePerSecond"/>, 50/s) — this act has no bellows to fight
    /// it, and the whole point is a SHORT, decisive cool-down into the trough rather than a long wait.</summary>
    public const int QuenchHeatDrainPermillePerSecond = 180;

    private const int Tier1BandHalfWidthPermille = 140;
    private const int Tier2BandHalfWidthPermille = 100;
    private const int Tier3BandHalfWidthPermille = 70;

    /// <summary>R6, "high metals are more precise": the acceptable-plunge band narrows as recipe
    /// tier rises. Pure and static so a headless test can pin the narrowing without building an
    /// overlay at all.</summary>
    public static int BandHalfWidthPermilleForTier(int tier) => Math.Clamp(tier, 1, 3) switch
    {
        1 => Tier1BandHalfWidthPermille,
        2 => Tier2BandHalfWidthPermille,
        _ => Tier3BandHalfWidthPermille,
    };

    /// <summary>A billet always crosses the whole band at least this long before the time runs out.
    /// At the plain rate a white-hot one reached the gold with 0.3 of its 4 seconds left, so the
    /// player who finished shaping hottest had no fair press at all. It now cools faster instead.</summary>
    public const double BandLeadSeconds = 0.4;

    private int _startHeat;
    private double _coolingPerSecond = QuenchHeatDrainPermillePerSecond;

    public string RecipeId { get; private set; } = string.Empty;
    public string MaterialKey { get; private set; } = string.Empty;
    public int PathSeed { get; private set; }
    public ImmutableList<int> Path { get; private set; } = ImmutableList<int>.Empty;

    /// <summary>Where on the forging line the trace has got to: the end of the shaping until the
    /// piece goes in, then the end of the line. The press is the only thing this act records.</summary>
    public int XPermille { get; private set; }

    public int HeatYPermille { get; private set; }

    /// <summary>This craft's acceptable-plunge half-width, set from the recipe's tier in
    /// <see cref="Configure"/>. See <see cref="BandHalfWidthPermilleForTier"/>.</summary>
    public int BandHalfWidthPermille { get; private set; }

    /// <summary>The target heat at the END of the path (<c>ForgePath.HeatAt(Path, 1000)</c>) — the
    /// SAME quench-trough value the sim scores the tail of the trace against. Exposed read-only so
    /// the canvas (and a test) can judge "is the gauge in the band" without duplicating sim math.</summary>
    public int TargetTroughPermille => ForgePath.HeatAt(Path, 1000);

    public bool Completed { get; private set; }
    public bool WasCancelled { get; private set; }

    public CraftAction? EmittedAction { get; private set; }
    public int? PreviewGradePermille { get; private set; }
    public ImmutableList<int>? PreviewSubScores { get; private set; }

    /// <summary>Raised EXACTLY ONCE, on <see cref="Plunge"/> (manual or auto-timeout), with the one
    /// action to queue.</summary>
    public event Action<CraftAction>? Finished;

    /// <summary>Raised on <see cref="Cancel"/> — the caller queues nothing.</summary>
    public event Action? Cancelled;

    /// <summary>Raised inside <see cref="Plunge"/>, before the run finishes — drives the
    /// steam-plume VFX at the moment the player locks the quench in.</summary>
    public event Action? Quenched;

    private readonly List<int> _samples = new();
    private readonly List<int> _strikes = new();
    private double _elapsed;

    private Recipe? _recipe;
    private ProfessionDefinition? _profession;
    private ImmutableSortedSet<string> _unlockedTalents = ImmutableSortedSet<string>.Empty;

    private Label _titleLabel = null!;
    private QuenchCanvas _canvas = null!;
    private ProgressBar _timeBar = null!;
    private Label _readoutLabel = null!;
    private Button _plungeButton = null!;
    private Button _cancelButton = null!;
    private bool _built;

    /// <summary>U6 (campaign finding: <c>_Process</c> called <see cref="Advance"/> unconditionally
    /// from tree entry, and <see cref="ForgePanel"/> pre-builds this node — hidden, but still
    /// ticking — at its own <c>_Ready</c>. With <see cref="RecipeId"/>/<see cref="MaterialKey"/>
    /// defaulting to empty until the first real <see cref="Configure"/> call, that meant 4.0s
    /// (<see cref="QuenchDurationSeconds"/>) after boot the auto-plunge timeout fired anyway and
    /// emitted a phantom <c>CraftAction("", "")</c> through <see cref="Finished"/> — rejected
    /// <c>Unknown recipe ''.</c> in every one of 34/34 campaign runs, before the player had ever
    /// opened the forge.) Set true at the end of <see cref="Configure"/>; <see cref="Advance"/>
    /// no-ops until then. <see cref="Configure"/> runs fresh on every real reuse (Act 1 → Act 2
    /// handoff, <c>ForgePanel.OnShapingDone</c>), so this only ever gates the PRE-first-craft
    /// window — once true it stays true, and <see cref="Completed"/>/<see cref="WasCancelled"/>
    /// already gate ticking between one real run finishing and the next one's <see
    /// cref="Configure"/> call.</summary>
    private bool _configured;

    public override void _Ready() => EnsureBuilt();

    /// <summary>How long the keys must rest after the hand-off before a press counts. Shaping is a
    /// run of Space presses on a 0.6 second beat and the quench is one Space press, so the blow that
    /// followed the last one used to plunge the piece while it was still white-hot. The wait starts
    /// over on every press, so a player still hammering is never read as a player who is ready.</summary>
    public const double HandsOffSeconds = 0.7;

    private double _handsOff;

    /// <summary>True once the player has said go and the billet is cooling. Until then nothing moves
    /// and nothing is scored: no clock runs while a player is still reading the screen.</summary>
    public bool Started { get; private set; }

    /// <summary>True when the next press starts the cooling (see <see cref="HandsOffSeconds"/>).</summary>
    public bool ReadyToStart => !Started && _handsOff >= HandsOffSeconds;

    /// <summary>What the one press was: "Early", "In range", "Late" or "Timed out". Empty until the
    /// quench is over.</summary>
    public string ResultWord { get; private set; } = string.Empty;

    public override void _Process(double delta)
    {
        if (!_configured || Completed || WasCancelled)
        {
            return;
        }

        if (Started)
        {
            Advance(delta);
            return;
        }

        var wasReady = ReadyToStart;
        _handsOff += delta;
        if (ReadyToStart != wasReady)
        {
            RepaintUi();
        }
    }

    /// <summary>How long the piece takes to go into the water once the player has pressed. The heat
    /// is locked at the press; this only lets them see what they did before the result covers it.</summary>
    public const double DropSeconds = 0.7;

    private double _dropped = -1;

    private bool IsDropping => _dropped >= 0;

    private void BeginDrop(string word)
    {
        ResultWord = word;
        _dropped = 0;
        RepaintUi();
    }

    private string WordForThisHeat() =>
        HeatYPermille > TargetTroughPermille + BandHalfWidthPermille ? "Early"
        : HeatYPermille < TargetTroughPermille - BandHalfWidthPermille ? "Late"
        : "In range";

    /// <summary>The one input, from the key or the button: the first press starts the cooling, the
    /// next one quenches.</summary>
    private void Press()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        if (Started)
        {
            if (!IsDropping)
            {
                BeginDrop(WordForThisHeat());
            }

            return;
        }

        if (ReadyToStart)
        {
            Started = true;
            RepaintUi();
        }
        else
        {
            _handsOff = 0;
        }
    }

    /// <summary>Bind a fresh Act 2 run from Act 1's handoff — regenerates the SAME <c>ForgePath</c>
    /// from the carried seed (byte-for-byte agreement with both Act 1 and the sim scorer) and
    /// continues the SAME sample/strike stream <paramref name="handoff"/> carries.</summary>
    public void Configure(
        Recipe recipe, string materialKey, ProfessionDefinition profession, ImmutableSortedSet<string> unlockedTalents,
        ForgeMinigame.ShapingResult handoff)
    {
        EnsureBuilt();

        RecipeId = recipe.RecipeId;
        MaterialKey = materialKey;
        _recipe = recipe;
        _profession = profession;
        _unlockedTalents = unlockedTalents;

        PathSeed = handoff.PathSeed;
        Path = ForgePath.Generate(recipe.Tier, recipe.Slot, recipe.BaseStats.Weight, PathSeed);
        BandHalfWidthPermille = BandHalfWidthPermilleForTier(recipe.Tier);

        _samples.Clear();
        // Two pairs are this act's own: where it starts, and the press. A shaping run longer than 25
        // seconds fills the whole trace, and the press, the one thing scored here, had nowhere to go.
        _samples.AddRange(handoff.Samples.Take(2 * (MaxSamples - 2)));
        _strikes.Clear();
        _strikes.AddRange(handoff.Strikes);

        XPermille = ForgeMinigame.ShapingFinishPermille;
        HeatYPermille = _startHeat = handoff.HeatYPermille;
        var bandBottom = Math.Max(0, TargetTroughPermille - BandHalfWidthPermille);
        _coolingPerSecond = Math.Max(
            QuenchHeatDrainPermillePerSecond,
            (HeatYPermille - bandBottom) / (QuenchDurationSeconds - BandLeadSeconds));
        Completed = false;
        WasCancelled = false;
        EmittedAction = null;
        PreviewGradePermille = null;
        PreviewSubScores = null;
        _elapsed = 0;
        _handsOff = 0;
        _dropped = -1;
        _canvas.Dropped = 0f;
        Started = false;
        ResultWord = string.Empty;
        RecordSample(); // seed the domain-boundary sample at the exact x Act 1 handed off

        _configured = true; // U6: only now may Advance() actually tick — see the field's own doc
        RepaintUi();
    }

    /// <summary>Advance the timed window by <paramref name="delta"/> accumulated-clock seconds — no
    /// wall-clock, no engine RNG, so a scripted test drives this exactly like <see
    /// cref="ForgeMinigame.Advance"/>. Auto-plunges the instant the window closes, so the act can
    /// never hang waiting on an input a player forgot to give.</summary>
    public void Advance(double delta)
    {
        // U6: unconfigured — never bound to a real recipe/material by Configure() — must no-op,
        // not auto-plunge a phantom CraftAction("", "") once the fixed timeout elapses. See
        // _configured's own doc for the exact campaign-observed failure this guards.
        if (!_configured || Completed || WasCancelled || delta <= 0)
        {
            return;
        }

        if (IsDropping)
        {
            _dropped += delta;
            _canvas.Dropped = (float)Math.Min(1.0, _dropped / DropSeconds);
            if (_dropped >= DropSeconds)
            {
                Plunge();
            }

            return;
        }

        Started = true; // a scripted caller owns the clock, so its first step is its ready press
        _elapsed += delta;
        // From the start and the whole elapsed time, never frame by frame: rounding each frame's own
        // share lost it all at a high frame rate, and the piece never cooled.
        HeatYPermille = Math.Max(0, _startHeat - (int)Math.Round(_coolingPerSecond * _elapsed));

        RepaintUi();

        if (_elapsed >= QuenchDurationSeconds)
        {
            BeginDrop("Timed out");
        }
    }

    /// <summary>The ONE decisive input: lock the quench in NOW, at the current (x, heat). Legal any
    /// time after <see cref="Configure"/> — there is no minimum wait, because timing the plunge
    /// WELL (not just eventually) is the entire skill this act teaches.</summary>
    public void Plunge()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        if (ResultWord.Length == 0)
        {
            ResultWord = WordForThisHeat();
        }

        // One sample, at the far end of the line, at the heat the piece went in: the sim then scores
        // exactly what the gauge showed, how far that heat is from the middle of the gold. Every
        // moment of the cooling used to be recorded too, and that average drowned the press out.
        XPermille = 1000;
        RecordSample();
        Quenched?.Invoke();
        Finish();
    }

    /// <summary>Abandon the run — queues nothing. Act 1 never queued anything either, so a cancel
    /// here leaves no partial item and no spent material, same guarantee as cancelling Act 1.</summary>
    public void Cancel()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        if (IsDropping)
        {
            Plunge(); // the piece is already going in: it is made, and leaving now must not lose it
            return;
        }

        WasCancelled = true;
        Cancelled?.Invoke();
        RepaintUi();
    }

    /// <summary>Escape cancels the run — same <see cref="ModalEscape"/> mechanism and reverse-tree-
    /// order reasoning as <see cref="ForgeMinigame._Input"/>.</summary>
    public override void _Input(InputEvent @event)
    {
        // Keys reach this overlay through _GuiInput, which needs focus; a click on anything
        // outside it (the mentor's button, the HUD) takes focus away. Take it back on the key.
        UiKit.ReclaimKeyboardOnKey(this, @event);
        ModalEscape.TryClose(@event, GetViewport(), Visible, Cancel);
    }

    /// <summary>The <c>plunge</c> action (C2, <see cref="MinigameInput"/>) — Space/Enter/KpEnter,
    /// same as before, just routed through the <see cref="InputMap"/> instead of a raw <see
    /// cref="Key"/> match; nothing else to input here — Act 2 has no aim, no bellows, just
    /// timing.</summary>
    public override void _GuiInput(InputEvent @event)
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        if (@event.IsActionPressed("plunge"))
        {
            Press();
        }
    }

    private void RecordSample()
    {
        if (_samples.Count / 2 >= MaxSamples)
        {
            return;
        }

        _samples.Add(XPermille);
        _samples.Add(HeatYPermille);
    }

    private void Finish()
    {
        Completed = true;
        var samples = ImmutableList.CreateRange(_samples);
        var strikes = ImmutableList.CreateRange(_strikes);
        var puzzle = new ForgeTraceInput(samples, strikes, PathSeed);

        if (_recipe is not null && _profession is not null)
        {
            var preview = ForgeScorer.Score(_recipe, puzzle, _unlockedTalents, _profession);
            PreviewGradePermille = preview.GradePermille;
            PreviewSubScores = preview.SubScores;
        }

        var action = new CraftAction(RecipeId, MaterialKey, PerformanceGrade: null, Puzzle: puzzle, SubScores: PreviewSubScores);
        EmittedAction = action;
        RepaintUi();
        Finished?.Invoke(action);
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        MinigameInput.RegisterActions(); // C2: plunge must exist before any _GuiInput can fire

        Name = "QuenchMinigame";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop;
        UiKit.ClaimKeyboard(this);

        // Pinned to the overlay: see ForgeMinigame's own body comment.
        var body = new VBoxContainer { Name = "QuenchMinigameBody" };
        body.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(body);

        _titleLabel = new Label { Name = "QuenchMinigameTitle" };
        _titleLabel.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        _titleLabel.ThemeTypeVariation = GameTheme.HeaderThemeType;
        body.AddChild(_titleLabel);

        _canvas = new QuenchCanvas { Name = "QuenchCanvas", CustomMinimumSize = new Vector2(0, ForgeMinigame.CanvasMinHeight) };
        _canvas.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _canvas.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(_canvas);

        // The bar is the time left. It is full until the ready press and then runs down, so the
        // plunge at the end of it is never a surprise.
        var plaque = new ScenePlaque(
            "QuenchPlaque", "QuenchLabel", "QuenchTimeBar", "QuenchMinigameReadout", new Color(0.36f, 0.66f, 0.86f));
        plaque.Title.Text = "Quench";
        _timeBar = plaque.Bar;
        _readoutLabel = plaque.Line;
        _canvas.AddChild(plaque.Root);

        // C2: the cap reads the LIVE InputMap binding instead of a hardcoded key name.
        _plungeButton = KeyCap.Cap("QuenchPlunge", MinigameInput.KeyLabelFor("plunge"), width: 190f);
        _plungeButton.Pressed += Press;
        _canvas.AddChild(KeyCap.OnPlaque(_plungeButton, StartVerb, anchorX: 0.505f));

        _cancelButton = ScenePlaque.CornerCancel("QuenchMinigameCancel");
        _cancelButton.Pressed += Cancel;
        _canvas.AddChild(_cancelButton);

        UiKit.MakeButtonsMouseOnly(this);

        _built = true;
        RepaintUi();
    }

    private void RepaintUi()
    {
        if (!_built)
        {
            return;
        }

        _canvas.HeatPermille = HeatYPermille;
        _canvas.GoodFromPermille = Math.Max(0, TargetTroughPermille - BandHalfWidthPermille);
        _canvas.GoodToPermille = TargetTroughPermille + BandHalfWidthPermille;
        _canvas.QueueRedraw();

        _titleLabel.Text = $"Quench it: {_recipe?.Name ?? RecipeId}";
        _timeBar.Value = 100.0 * (1.0 - Math.Clamp(_elapsed / QuenchDurationSeconds, 0.0, 1.0));
        _readoutLabel.Text = StatusText;
        KeyCap.SetVerb(_plungeButton, Started ? "Quench" : StartVerb);
        _plungeButton.Disabled = Completed || WasCancelled || IsDropping;
    }

    private const string StartVerb = "Start cooling";

    /// <summary>The one line under the time bar: what to do now, never a number.
    /// tools/agent-playtest/pilot.ps1 reads these words.</summary>
    public string StatusText
    {
        get
        {
            if (WasCancelled) return "Cancelled.";
            if (Completed || IsDropping) return $"{ResultWord}.";

            var key = MinigameInput.KeyLabelFor("plunge");
            if (!Started)
            {
                return ReadyToStart ? $"Press {key} to start cooling." : "Shaped! Now the quench.";
            }

            return HeatYPermille > TargetTroughPermille + BandHalfWidthPermille ? "Let it cool to the gold..."
                : HeatYPermille < TargetTroughPermille - BandHalfWidthPermille ? $"Gone cold. Press {key}."
                : $"Now! Press {key}.";
        }
    }

    /// <summary>Act 2 in the same room as Act 1 (<see cref="ForgeSceneCanvas"/>): the finished piece
    /// held in the tongs over the trough, cooling through the gauge's gold band. The view has moved
    /// along to the trough, so the piece and the water are what the picture is about.</summary>
    private sealed partial class QuenchCanvas : ForgeSceneCanvas
    {
        private readonly Texture2D?[] _billet = new Texture2D?[4];

        /// <summary>0 while the piece hangs over the trough, then 0..1 through its drop.</summary>
        public float Dropped;

        protected override void LoadOwnTextures()
        {
            for (var i = 0; i < _billet.Length; i++)
            {
                _billet[i] = LoadTex($"billet_{i}");
            }
        }

        public override void _Process(double delta)
        {
            StepScene((float)delta, frozen: false);
            QueueRedraw();
        }

        public override void _Draw()
        {
            if (Size.X <= 0 || Size.Y <= 0)
            {
                return;
            }

            var u = UnitFor(Size);
            DrawQuenchRoom(Size);
            DrawHeatGauge(Size, Size.X * 0.70f);

            // Down into the water on the press, and gone under it: steam takes its place.
            var water = QuenchWater(Size);
            var fall = Mathf.Ease(Math.Min(1f, Dropped / 0.35f), 2f);
            var bob = Dropped > 0f ? 0f : 3f * Mathf.Sin(Anim * 2f);
            var piece = water + new Vector2(0f, Mathf.Lerp(-96f, 0f, fall) + bob) * u;
            if (fall < 1f)
            {
                DrawBillet(_billet, piece, shapeFraction: 1f, u, scale: 4f);
                DrawTongs(piece, u);
            }

            if (Dropped > 0.3f)
            {
                DrawSteam(water, (Dropped - 0.3f) / 0.7f, u);
            }
        }

        private void DrawTongs(Vector2 piece, float u)
        {
            foreach (var (width, color) in new[] { (9f, new Color(0.10f, 0.09f, 0.12f)), (5f, new Color(0.48f, 0.48f, 0.55f)) })
            {
                foreach (var side in new[] { -1f, 1f })
                {
                    var pivot = piece + new Vector2(0f, -42f) * u;
                    DrawPolyline(
                        new[] { piece + new Vector2(side * 13f, 9f) * u, piece + new Vector2(side * 19f, -17f) * u, pivot, pivot + new Vector2(-side * 13f, -70f) * u },
                        color,
                        width * u);
                }
            }
        }

        private void DrawSteam(Vector2 water, float t, float u)
        {
            DrawArc(water, (20f + 50f * t) * u, 0f, Mathf.Tau, 32, new Color(0.75f, 0.90f, 1f, 0.8f * (1f - t)), 3f * u);
            for (var puff = 0; puff < 9; puff++)
            {
                var x = (puff - 4) * 15f + 6f * Mathf.Sin(puff * 2.1f + t * 5f);
                var rise = (40f + 17f * (puff * 5 % 4)) * t;
                DrawCircle(water + new Vector2(x, -rise) * u, (9f + 15f * t) * u, new Color(0.93f, 0.95f, 1f, 0.55f * (1f - t * 0.7f)));
            }
        }
    }

    /// <summary>Claim the keyboard the moment Act 2 actually appears on screen — the SAME fix
    /// <see cref="ForgeMinigame"/> carries, repeated here deliberately: PT1 was a dead-keyboard bug
    /// from a missing <c>GrabFocus</c> equivalent, and the two-act split introduces a SECOND overlay
    /// swap (Act 1 hides, Act 2 shows) where the same mistake could silently reappear if this
    /// notification handler were skipped "because ForgeMinigame already claims focus once".</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationVisibilityChanged && IsVisibleInTree())
        {
            GodotClient.Ui.UiKit.ClaimKeyboard(this);
        }
    }
}
