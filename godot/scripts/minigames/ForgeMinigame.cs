using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using GameSim.Contracts;
using GameSim.Crafting;
using GameSim.Flavor;
using GameSim.Professions;
using Godot;
using GodotClient.Ui;

namespace GodotClient.Minigames;

/// <summary>
/// U7 (2026-08-04-001 "verify by playing" plan): ACT 1 of the two-act forge — "anvil + bellows
/// work together" (the owner's own description), the paired heat/shape act. Renders the shared
/// target line (<see cref="GameSim.Crafting.ForgePath.Generate"/>/<see cref="GameSim.Crafting.ForgePath.HeatAt"/>
/// — the SAME sim-owned polyline the scorer grades against) on a plain 2D canvas (never a 3D
/// <c>SubViewport</c> — a known gdUnit headless hang) and drives a cursor (the billet: X = shape
/// progress, Y = current heat) the player steers with a hammer strike (advance X, cost heat,
/// bonus near the tempo window) and the bellows (hold: raise heat, shape drifts back slightly —
/// mutually exclusive with hammering). Runs on the SAME accumulated-clock <see cref="Advance"/>
/// pattern the rest of this codebase's minigames prove — no wall-clock, no engine RNG anywhere
/// in the path that shapes the emitted trace.
///
/// <para><b>This is HALF a craft, not the whole one (the U7 split).</b> Earlier revisions of this
/// class owned the entire 0..1000 meter AND the finale plunge — which is exactly why two prior
/// pacing fixes ("Dude the forge mini game is identical - still takes too long") failed: they
/// moved the length knob on a single long meter instead of splitting it. This class now stops at
/// <see cref="ShapingFinishPermille"/> (the sim's own forge-zone boundary, <c>ForgePath.ForgeZoneEnd</c>)
/// and hands off to <see cref="QuenchMinigame"/> — "then you squelch the item" — via
/// <see cref="ShapingDone"/>. Splitting at that exact x is not arbitrary: it is the boundary the
/// SIM scorer already uses to bucket smelt/forge samples from quench samples
/// (<c>ForgeScorer</c>'s three zones), so Act 1's trace is a legitimate, independently-scorable
/// prefix of the full craft rather than an ad-hoc cut.</para>
///
/// <para><b>The skill curve (R6): required strikes fall as demonstrated accuracy rises.</b>
/// <see cref="RequiredStrikes"/> is computed in <see cref="Configure"/> from the caller's own
/// <c>demonstratedAccuracyPermille</c> (the player's session-scoped track record, owned by
/// <c>ForgePanel</c> — never persisted to the sim save) and directly sets how far EACH strike
/// advances the shape (<see cref="ShapingFinishPermille"/> divided across
/// <see cref="RequiredStrikes"/> strikes) — so a proven player covers the same distance in fewer,
/// bigger strikes.</para>
///
/// <para><b><see cref="BaseRequiredStrikes"/>/<see cref="MinRequiredStrikes"/> = 21/18 — measured
/// against the CI-gating invariant, not guessed.</b> A standalone harness referencing the REAL
/// <c>ForgePath</c>/<c>ForgeScorer</c> directly (no Godot) swept the required-strike floor against
/// <c>ForgeWinnabilityTests</c>' own <c>TempoTight</c>/<c>TempoLoose</c> pair — the exact invariant
/// that went red at 50 strikes before U6. Below ~15 required strikes the tempo-tight mean grade
/// started LOSING to tempo-loose on the 5 CI seeds (e.g. at 9 strikes it flips outright) — not U6's
/// old bug (strike-count-coupled scoring), but ordinary sampling noise: too few strikes makes ANY
/// per-strike average unreliable, however it is computed. 18 sits in the empirically robust zone
/// (measured: tempo-tight 313.2 vs tempo-loose 298.2, a healthy +15 margin) while still being 14%
/// fewer strikes than a first-craft player needs. A rapid-fire (no artificial one-swing-per-beat
/// throttle) scripted run at 18 required strikes finishes Act 1 in ~8.6s (19 strikes); chained into
/// <see cref="QuenchMinigame"/>'s own decisive plunge that is ~9.7s combined — under the plan's ~10s
/// bar. A first-craft player (<see cref="BaseRequiredStrikes"/> = 21, unchanged from the value
/// already CI-proven safe) still finishes, just slower (~15.5s Act 1 in the same driver shape).</para>
///
/// <para>This is the SAME mechanism that answers "high metals are more precise" — <see
/// cref="QuenchMinigame"/> narrows ITS OWN band by tier — so the two owner asks come from one
/// skill-curve SYSTEM, not two unrelated knobs.</para>
///
/// <para><b>Adapter-only (KTD2):</b> this class only captures the presentation-layer trace — an
/// INTEGER (xPermille, yPermille) sample stream plus strike events, quantized at a fixed cadence
/// and capped at <see cref="MaxSamples"/> pairs. <see cref="ShapingDone"/> hands that PARTIAL
/// trace (plus the ending heat) to whatever opens <see cref="QuenchMinigame"/>; the actual quality
/// math (deviation scoring, grade fold, RNG jitter, material ceiling) lives sim-side in
/// <c>ForgeScorer</c>/<c>QualityRoller</c> and never runs here.</para>
/// </summary>
public sealed partial class ForgeMinigame : PanelContainer
{
    // ── Tunable adapter-only knobs (never sim rules — only the resulting integer trace crosses
    // the KTD2 boundary). The target line's own tier/weight-driven shape (ForgePath) already
    // carries the "harder recipe = harder track" difficulty axis, so these stay constant across
    // recipes; only the field to steer through changes shape.  ─────────────────────────────────
    public const double SampleIntervalSeconds = 0.1;
    public const int MaxSamples = 256;

    /// <summary>The least height the shaping canvas will accept. It expands past this whenever the
    /// drawer has room; it must never be so tall that the button row below it leaves the window.</summary>
    public const float CanvasMinHeight = 200f;

    /// <summary>Heat lost per second while the bellows rest, and gained per second while they pump.
    /// These are the rates the pinned pacing runs in <c>ForgeTwoActTests</c> actually played at (their
    /// 0.02 s step): the old per-frame rounding turned the nominal 70 and 260 into 50 and 250 there,
    /// and into something different at every other frame rate. Now every frame rate plays at these.</summary>
    public const int HeatDrainPermillePerSecond = 50;

    /// <inheritdoc cref="HeatDrainPermillePerSecond"/>
    public const int BellowsRaisePermillePerSecond = 250;

    /// <summary>
    /// Shape lost per second while the bellows are held. <b>Was 50, which made the craft very nearly
    /// unwinnable</b> — exactly what Brian reported: "also doesn't seem possible to complete? the shape
    /// keeps resetting to zero", then "i am incapable of creating anything - something is wrong lol".
    ///
    /// <para><b>Sized from measurement, not feel</b> (<c>ForgeWinnabilityTests</c> + <c>ForgePlayer</c>).
    /// 8 leaves the mechanic doing its actual job — pumping costs you tempo, so you cannot idle on the
    /// bellows — while a first-timer actually finishes. Unchanged by the U7 two-act split: this constant
    /// governs the heat/shape ECONOMY, not the finish line, and that economy is exactly what the owner
    /// called out as fun ("anvil + bellows work together") — only the distance to travel and the
    /// per-strike payoff moved.</para>
    /// </summary>
    public const int BellowsDriftBackPermillePerSecond = 8;

    public const int StrikeHeatCostPermille = 90;

    /// <summary>The smallest share of a full-heat blow a strike can land, however cold the billet.
    /// Exists so the act always terminates — see the note in <see cref="ForgeStrike"/>. Deliberately
    /// small: at 8% a cold-hammering player still finishes, but slowly and at a worse grade, which
    /// keeps heat management a real decision rather than a formality.</summary>
    public const double ColdStrikeFloor = 0.08;

    /// <summary>At or below this heat the billet reads as cold and the readout points at the bellows
    /// rather than telling the player to keep striking.</summary>
    public const int ColdBilletHeatPermille = 120;
    public const double StrikeOnTempoBonusMultiplier = 2.2;
    public const double TempoPeriodSeconds = 0.6;
    public const int TempoOnBeatWindowPermille = 180;

    /// <summary>
    /// C3 (2026-08-09 shell-and-audio-menu plan) — the escape hatch that matters more than the
    /// rebind list around it. A key held shorter than this REAL WALL-CLOCK duration is read as a
    /// TAP, not a hold: the bellows keep running past release, and the SAME key's next press stops
    /// them. Above this threshold, releasing the key stops the bellows immediately, exactly as it
    /// always has.
    ///
    /// <para><b>Real wall-clock, deliberately, not <see cref="_elapsed"/>.</b> <see
    /// cref="ForgePlayer"/> (the scripted skill-curve harness behind <c>ForgeWinnabilityTests</c>'
    /// pinned numbers) calls <see cref="Node.SetProcess"/><c>(false)</c> specifically because "this
    /// policy owns the clock" and drives <see cref="Advance"/> in fixed simulated steps that can be
    /// far shorter than a human's real reaction time — measuring THAT against a real-time threshold
    /// would read a scripted 0.05s pump as a tap and silently corrupt a pinned measurement. Gated on
    /// <see cref="Node.IsProcessing"/> in <see cref="_GuiInput"/>: while a caller has taken the
    /// clock away from the engine, this feature does not exist at all and every press/release pair
    /// behaves exactly as it did before C3. A live session never calls <c>SetProcess(false)</c>, so
    /// a real player always gets the escape hatch.</para>
    ///
    /// <para>This exists because holding <c>bellows</c> (Shift by default) for real windows of time
    /// runs into three concrete accessibility failures, none of which require opening a settings
    /// menu to hit: on Windows, ~8 seconds on Shift triggers FilterKeys and five taps trigger
    /// StickyKeys — the OS itself interrupts the craft — and a left-handed mouse user or a
    /// one-handed player needs a hand free for Space while something else holds Shift down, which a
    /// pure hold-gesture never allows. Tap-to-toggle removes the HOLD requirement entirely for
    /// anyone who wants it, while changing nothing for a player who never notices — holding past
    /// this threshold is bit-for-bit the old behaviour.</para>
    /// </summary>
    public const double BellowsTapMaxHoldSeconds = 0.35;

    /// <summary>
    /// Act 1's finish line — the SAME boundary <c>ForgeScorer</c> already uses to end its "forge"
    /// sample bucket (<c>ForgePath.ForgeZoneEnd</c>, 666). Referencing the sim's own constant
    /// rather than duplicating the number means the two can never drift apart: whatever x the
    /// scorer treats as "smelt+forge finished, quench begins" is exactly the x this overlay stops
    /// at and hands to <see cref="QuenchMinigame"/>.
    /// </summary>
    public const int ShapingFinishPermille = ForgePath.ForgeZoneEnd;

    /// <summary>Strikes required to finish Act 1 with NO demonstrated accuracy yet (a first craft,
    /// or a different recipe this session has no track record on) — unchanged from the value
    /// already CI-proven safe against the tempo invariant. See <see cref="RequiredStrikes"/>.</summary>
    public const int BaseRequiredStrikes = 21;

    /// <summary>Strikes required at maximum demonstrated accuracy (1000‰) — the skill floor a
    /// proven player converges toward, and the lowest value measured to keep
    /// <c>ForgeWinnabilityTests</c>' tempo-tight-beats-tempo-loose invariant robust. See <see
    /// cref="RequiredStrikes"/>'s own doc for the measurement.</summary>
    public const int MinRequiredStrikes = 18;

    /// <summary>
    /// Per-strike payoff bonus granted for each strike landed BEYOND <see cref="RequiredStrikes"/>
    /// — the low-accuracy assist (owner playtest, third report of "takes too long").
    ///
    /// <para><b>Why an overrun assist and not a shorter strike requirement.</b> A beginner does not
    /// overrun because <see cref="RequiredStrikes"/> is too high; they overrun because a strike's
    /// payoff scales with heat (<see cref="ForgeStrike"/>), and a beginner lets heat sag. At an
    /// average heat around 550‰ each strike banks barely half its nominal advance, which is exactly
    /// why the measured beginner run took ~38 strikes to cover a 21-strike distance. Lowering
    /// <see cref="BaseRequiredStrikes"/> would shorten a GOOD run (which is already short) without
    /// touching the bad one, and cutting <see cref="TempoPeriodSeconds"/> was measured to make the
    /// skilled run WORSE via beat/mash aliasing. So the assist is keyed on the one thing that
    /// actually identifies a struggling player: still swinging after the strike budget is spent.</para>
    ///
    /// <para>It cannot help a skilled player meaningfully — they finish at or near their budget, so
    /// their overrun is 0-1 strikes — and it never makes a bad run score well: quality comes from
    /// <c>ForgeScorer</c> over the heat/tempo trace, which the assist does not touch. It only stops
    /// a poorly-heated billet from turning into a two-minute grind.</para>
    /// </summary>
    public const double AssistPerOverrunStrike = 0.4;

    /// <summary>Ceiling on the overrun assist (see <see cref="AssistPerOverrunStrike"/>) — a strike
    /// never pays more than this multiple of its nominal advance, so the act cannot end in a single
    /// runaway blow and the shape bar never jumps in a way that reads as a bug.
    ///
    /// <para>Measured: raising this to 4.5 changed the beginner run by nothing at all (28 strikes /
    /// 11.6s either way), because a run completes before the overrun grows large enough for the cap
    /// to bind. It is kept at the tighter value for the visual reason above, not the pacing one.</para>
    /// </summary>
    public const double MaxAssistMultiplier = 3.0;

    /// <summary>Aimed-strike hit box: a left-click only registers as a strike inside this generous
    /// square (px), centred on the billet's actual screen anchor — Space stays unaimed/always valid
    /// (KTD-C keyboard parity).</summary>
    public const float BilletHitBoxSize = 96f;

    /// <summary>One bellows pump stroke's fixed heat quantum (per-mille) — the discrete counterpart
    /// to holding the bellows, fired once per <see cref="PumpStrokeDragPixels"/> of downward
    /// right-drag (KTD-B: raw motion floats never reach a scorer, only these integer calls do).</summary>
    public const int PumpStrokeHeatPermille = 55;

    /// <summary>Downward right-drag pixels per <see cref="PumpStroke"/> call.</summary>
    public const int PumpStrokeDragPixels = 18;

    public string RecipeId { get; private set; } = string.Empty;
    public string MaterialKey { get; private set; } = string.Empty;

    /// <summary>The integer seed selecting this craft's forging-line variant — derived
    /// deterministically from the recipe id + day (<see cref="Configure"/>), never RNG, and
    /// carried forward through <see cref="ShapingDone"/> so <see cref="QuenchMinigame"/> and the
    /// sim regenerate the IDENTICAL line this overlay rendered.</summary>
    public int PathSeed { get; private set; }

    /// <summary>The shared target line (<c>ForgePath.Generate</c>) this overlay renders — spans the
    /// FULL sim domain (x 0..1000) even though this act only travels x 0..<see cref="ShapingFinishPermille"/>,
    /// because the heat GAUGE reads ahead of the cursor (<see cref="AnvilMapCanvas"/>'s anticipation
    /// cue) and because <see cref="QuenchMinigame"/> regenerates the SAME path from the SAME seed
    /// for its own x 667..1000 stretch.</summary>
    public ImmutableList<int> Path { get; private set; } = ImmutableList<int>.Empty;

    /// <summary>Shape progress, per-mille — the cursor's X axis. Clamped to
    /// [0, <see cref="ShapingFinishPermille"/>]: this act never sees x beyond its own finish line.</summary>
    public int ShapeXPermille { get; private set; }

    /// <summary>Current heat, per-mille [0..1000] — the cursor's Y axis.</summary>
    public int HeatYPermille { get; private set; } = 500;

    /// <summary>True while the bellows are held — hammering is disabled during a pump
    /// (the two inputs are mutually exclusive, per spec).</summary>
    public bool IsPumping { get; private set; }

    /// <summary>True once <see cref="ShapeXPermille"/> has reached <see cref="ShapingFinishPermille"/> —
    /// Act 1 is done and <see cref="ShapingDone"/> has fired exactly once.</summary>
    public bool Completed { get; private set; }

    public bool WasCancelled { get; private set; }

    /// <summary>How many strikes this run has landed so far — test/inspection surface and the
    /// player-facing progress readout (against <see cref="RequiredStrikes"/>).</summary>
    public int StrikesLanded => _strikes.Count / 2;

    /// <summary>
    /// Strikes needed to finish Act 1 THIS run, computed once in <see cref="Configure"/> from the
    /// caller's demonstrated accuracy: <see cref="BaseRequiredStrikes"/> at 0‰ falling linearly to
    /// <see cref="MinRequiredStrikes"/> at 1000‰. Falling <see cref="RequiredStrikes"/> is the whole
    /// mechanism behind "you get faster as you get better" (R6) — it does not just shorten the
    /// count, it directly sets each strike's shape payoff (<see cref="ShapingFinishPermille"/>
    /// divided across this many strikes), so a proven player's swings are literally bigger, not
    /// just more frequent.
    /// </summary>
    public int RequiredStrikes { get; private set; } = BaseRequiredStrikes;

    /// <summary>
    /// Payoff multiplier from the low-accuracy assist: 1.0 until this run has spent its strike
    /// budget, then climbing by <see cref="AssistPerOverrunStrike"/> per extra strike up to
    /// <see cref="MaxAssistMultiplier"/>. Read by <see cref="ForgeStrike"/> and shown to the
    /// player once it engages, so an unusually large blow is explained rather than mysterious.
    /// </summary>
    public double AssistMultiplier => Math.Min(
        MaxAssistMultiplier,
        1.0 + (AssistPerOverrunStrike * Math.Max(0, StrikesLanded - RequiredStrikes)));

    /// <summary>Whether the assist is currently doing anything — the condition the readout uses,
    /// kept here so the UI and the tests agree on one definition of "engaged".</summary>
    public bool AssistEngaged => StrikesLanded > RequiredStrikes;

    /// <summary>
    /// Exactly the line the player reads under the anvil. A property rather than a string built
    /// inline at the label, so a test can assert on the words the player actually sees — the
    /// 2026-08-14 defect was half arithmetic and half COPY (at zero heat the readout said "the
    /// billet is yielding, keep going", which is the one action that could not work), and only the
    /// arithmetic half was reachable from a test before this.
    /// </summary>
    public string ReadoutText => $"Shaped {ShapedPercent}% — {StatusText}";

    /// <summary>W1-2 (#1011, Brian's note 10): how far the billet is shaped, 0-100. Shape is the
    /// finish line (a cold blow moves it a fraction of a hot one), so this is the one number the
    /// forge shows, drawn as the shape bar. The strike count and the 0-1000 heat number are gone
    /// from the screen: neither was something the player could act on (#1011 rule 4).</summary>
    public int ShapedPercent => Math.Clamp(ShapeXPermille * 100 / Math.Max(1, ShapingFinishPermille), 0, 100);

    /// <summary>How far either side of the forging line still counts as good heat, in permille.</summary>
    public const int GoodHeatHalfWidthPermille = 90;

    /// <summary>The good band for where the shaping has got to: the forging line the sim scores
    /// against, plus or minus <see cref="GoodHeatHalfWidthPermille"/>. It climbs as the piece takes
    /// shape. The gauge, the status line and the strike word all read these two numbers, so they can
    /// never disagree.</summary>
    public int GoodHeatFromPermille =>
        Math.Max(ColdBilletHeatPermille + 1, ForgePath.HeatAt(Path, ShapeXPermille) - GoodHeatHalfWidthPermille);

    /// <inheritdoc cref="GoodHeatFromPermille"/>
    public int GoodHeatToPermille => Math.Min(999, ForgePath.HeatAt(Path, ShapeXPermille) + GoodHeatHalfWidthPermille);

    /// <summary>The heat as the word written on the gauge beside it: "Cold" wants the bellows,
    /// "Too hot" wants the hammer, which cools it.</summary>
    public string HeatWord =>
        HeatYPermille < GoodHeatFromPermille ? "Cold"
        : HeatYPermille > GoodHeatToPermille ? "Too hot"
        : "Good";

    /// <summary>What the last blow was, for the word that jumps off the billet: heat first, because
    /// a cold billet barely moves however well the beat was met. Empty until a strike lands.</summary>
    public string LastStrikeWord { get; private set; } = string.Empty;

    /// <summary>The line under the shape bar: the heat word, then what to do about it. One short
    /// sentence, never a number. tools/agent-playtest/pilot.ps1 reads "Shaped N%", the heat word
    /// and ", pumping". The heat word is the gauge's own.</summary>
    public string StatusText
    {
        get
        {
            if (WasCancelled) return "Cancelled.";
            if (Completed) return "Shaped! Quenching next...";

            // Cold beats overrun: a player at zero heat needs the bellows, and telling them the
            // billet is "yielding" while it is stone cold is worse than saying nothing.
            if (HeatWord == "Cold")
            {
                return IsPumping
                    ? "Cold, pumping — wait for the gold."
                    : $"Cold — work the bellows ({MinigameInput.KeyLabelFor("bellows")}).";
            }

            // Above the band never send the player back to the bellows: at full heat they do no
            // work at all (see Advance's own clamp note). A strike is what cools the billet.
            if (HeatWord == "Too hot")
            {
                return IsPumping
                    ? "Too hot, pumping — swing now."
                    : "Too hot — swing now to cool it.";
            }

            if (IsPumping)
            {
                return "Good, pumping — strike now.";
            }

            // Past the old strike budget the assist pays more per blow so the act closes out.
            // See AssistPerOverrunStrike.
            return AssistEngaged ? "Good — it's yielding, keep going." : "Good — strike on the beat.";
        }
    }

    /// <summary>A read-only PARTIAL preview of Act 1's own smelt+forge zones, computed once
    /// <see cref="ShapingDone"/> fires by calling the SAME pure <c>ForgeScorer.Score</c> on the
    /// trace captured so far (quench zone necessarily scores 0 — Act 2 hasn't run yet — so this is
    /// a pessimistic lower bound, never the craft's real grade). Telemetry/test surface only; never
    /// shown as "the grade" in the readout, which would misrepresent an unfinished craft.</summary>
    public int? PreviewGradePermille { get; private set; }

    private int _strikeAdvancePermille;
    private Recipe? _recipe;
    private ProfessionDefinition? _profession;
    private ImmutableSortedSet<string> _unlockedTalents = ImmutableSortedSet<string>.Empty;

    /// <summary>Raised EXACTLY ONCE, the instant <see cref="ShapeXPermille"/> reaches
    /// <see cref="ShapingFinishPermille"/> — Act 1's handoff to <see cref="QuenchMinigame"/>.
    /// Carries the partial trace (samples/strikes so far), the ending heat, and the path seed;
    /// no <see cref="CraftAction"/> exists yet — the craft is not scoreable until Act 2 supplies
    /// the quench-zone samples.</summary>
    public event Action<ShapingResult>? ShapingDone;

    /// <summary>Raised on <see cref="Cancel"/> — the caller queues nothing and spends nothing:
    /// Act 1 never builds a <see cref="CraftAction"/>, so an abandoned run leaves no partial item
    /// and no spent material by construction (there is nothing to un-queue).</summary>
    public event Action? Cancelled;

    /// <summary>Raised inside <see cref="ForgeStrike"/> with whether THAT strike landed inside the
    /// tempo window — judged before the strike itself mutates anything, so a listener is reading
    /// the same judgement the trace is about to score, never a second opinion. Drives the
    /// spark-burst/flash VFX + hammer-clang SFX (G1 staging, same idiom as the old minigame).</summary>
    public event Action<bool>? Struck;

    /// <summary>
    /// Raised at the start of a bellows breath — <see cref="BellowsStart"/> (Shift held) or one
    /// discrete <see cref="PumpStroke"/> (right-drag quantum) — whichever gesture the player is
    /// actually using. Drives <see cref="GodotClient.Audio.Cue.Bellows"/>.
    /// </summary>
    public event Action? BellowsPumped;

    /// <summary>The Act 1 -> Act 2 handoff payload — everything <see cref="QuenchMinigame"/> needs
    /// to continue the SAME trace without re-deriving anything sim-side.</summary>
    /// <param name="Samples">Act 1's captured (xPermille, yPermille) sample stream so far.</param>
    /// <param name="Strikes">Act 1's captured (xPermille, tempoErrorPermille) strike stream so far.</param>
    /// <param name="PathSeed">The seed both acts and the sim regenerate the SAME <c>ForgePath</c> from.</param>
    /// <param name="HeatYPermille">The heat Act 1 ended on — Act 2's quench starts from here, cooling further.</param>
    /// <param name="StrikesLanded">How many strikes Act 1 took — carried for telemetry/UI only.</param>
    public readonly record struct ShapingResult(
        ImmutableList<int> Samples,
        ImmutableList<int> Strikes,
        int PathSeed,
        int HeatYPermille,
        int StrikesLanded);

    private readonly List<int> _samples = new();
    private readonly List<int> _strikes = new();
    private double _elapsed;
    private double _sampleAccumulator;

    // Fractions of a permille carried between frames. Advance used to round each frame's change on
    // its own, so the real rate depended on the frame rate: at 600 fps the bellows' 0.43 a frame
    // rounded to zero and raised no heat at all, and at 144 fps the drain never moved. Carrying the
    // remainder makes the per-second rates hold at any frame rate. (Drift-back still rounds per
    // frame and so stays at zero above ~16 fps, as it always has; changing that is a tuning call.)
    private double _raiseCarry;
    private double _drainCarry;

    private bool _pumpDragArmed;
    private double _pumpDragAccumulatorPixels;

    /// <summary>C3's bellows tap-to-toggle state machine — see <see
    /// cref="BellowsTapMaxHoldSeconds"/> and <see cref="_GuiInput"/> for the full mechanism.</summary>
    private enum BellowsGesture
    {
        Idle,
        AwaitingRelease,
        ToggledOn,
    }

    private BellowsGesture _bellowsGesture = BellowsGesture.Idle;

    /// <summary>Real wall-clock ms (<see cref="Time.GetTicksMsec"/>) of the current
    /// press-awaiting-release window's start — see <see cref="BellowsTapMaxHoldSeconds"/>'s own doc
    /// for why this is wall-clock and not <see cref="_elapsed"/>.</summary>
    private ulong _bellowsPressedAtMsec;

    private Label _titleLabel = null!;
    private AnvilMapCanvas _canvas = null!;
    private Label _readoutLabel = null!;
    private Label _shapeLabel = null!;
    private ProgressBar _shapeBar = null!;
    private Button _hammerButton = null!;
    private Button _bellowsButton = null!;
    private Button _cancelButton = null!;
    private bool _built;

    public override void _Ready() => EnsureBuilt();

    /// <summary>When set and returning true, the real-time clock does not run: no heat moves and
    /// nothing is scored. The forge panel points this at its own lesson card, which covers the
    /// whole drawer — without it the gauge ran (and the grade was lost) while a first-time player
    /// was still reading what the gauge is. Scripted callers of <see cref="Advance"/> are
    /// unaffected; only the engine's own per-frame tick waits.
    ///
    /// <para>The wait ends at the player's first input as well as when the card closes. A lesson
    /// is a toast, never a gate (law), so play is never refused; but the clock must then run, or
    /// input behind a frozen clock would be free (every strike at time zero).</para></summary>
    public System.Func<bool>? HoldClock { get; set; }

    private bool _holdReleased;

    public override void _Process(double delta)
    {
        if (!_holdReleased && HoldClock?.Invoke() == true)
        {
            return;
        }

        Advance(delta);
    }

    /// <summary>
    /// Bind a fresh run for this recipe/material/talent context and regenerate the shared target
    /// line from a seed derived (no RNG — <c>StableHash</c>) from the recipe id + <paramref name="day"/>.
    /// Safe to call repeatedly — always leaves a clean, un-completed run.
    /// </summary>
    /// <param name="demonstratedAccuracyPermille">The player's session-scoped track record (owned
    /// by the caller, e.g. <c>ForgePanel</c> — never persisted to the sim save), 0..1000. Defaults
    /// to 0 (no history) so every EXISTING call site compiles unchanged.</param>
    public void Configure(
        Recipe recipe, string materialKey, ProfessionDefinition profession, ImmutableSortedSet<string> unlockedTalents, int day,
        int demonstratedAccuracyPermille = 0)
    {
        _holdReleased = false; // a fresh craft waits on its own lesson again
        EnsureBuilt();

        RecipeId = recipe.RecipeId;
        MaterialKey = materialKey;
        _recipe = recipe;
        _profession = profession;
        _unlockedTalents = unlockedTalents;

        PathSeed = unchecked((int)StableHash.Avalanche(StableHash.Mix(StableHash.HashString(recipe.RecipeId), unchecked((ulong)day))));
        Path = ForgePath.Generate(recipe.Tier, recipe.Slot, recipe.BaseStats.Weight, PathSeed);

        var accuracy = Math.Clamp(demonstratedAccuracyPermille, 0, 1000);
        var reduction = (int)Math.Round((BaseRequiredStrikes - MinRequiredStrikes) * (accuracy / 1000.0));
        RequiredStrikes = Math.Clamp(BaseRequiredStrikes - reduction, MinRequiredStrikes, BaseRequiredStrikes);
        _strikeAdvancePermille = (int)Math.Round(ShapingFinishPermille / (double)RequiredStrikes);

        ShapeXPermille = 0;
        HeatYPermille = ForgePath.HeatAt(Path, 0);
        IsPumping = false;
        Completed = false;
        WasCancelled = false;
        PreviewGradePermille = null;
        LastStrikeWord = string.Empty;
        _canvas.ClearEffects();
        _samples.Clear();
        _strikes.Clear();
        _elapsed = 0;
        _sampleAccumulator = 0;
        _raiseCarry = 0;
        _drainCarry = 0;
        _bellowsGesture = BellowsGesture.Idle;
        // A craft cancelled mid-click used to carry these into the next one: a stale "the mouse
        // started this pump" made the next Shift release a no-op, so the pump never stopped.
        _bellowsStartedByButton = false;
        _bellowsButtonSwallowUp = false;

        RepaintUi();
    }

    /// <summary>Adds <paramref name="amount"/> to <paramref name="carry"/> and takes out the whole
    /// permilles, leaving the fraction for the next frame.</summary>
    private static int TakeWhole(ref double carry, double amount)
    {
        carry += amount;
        var whole = (int)Math.Floor(carry);
        carry -= whole;
        return whole;
    }

    /// <summary>Advance the run by <paramref name="delta"/> accumulated-clock seconds — public so
    /// tests drive scripted runs deterministically (no wall-clock, no engine RNG). Heat drains
    /// over time unless the bellows are held, in which case heat rises and shape drifts back
    /// slightly — UNLESS heat is already clamped at 1000, where the pump is doing no work and so
    /// costs nothing. A strike stops the pump before it lands (see <see cref="ForgeStrike"/>'s own
    /// "strike implies release" doc), so hammering and pumping are still mutually exclusive at any
    /// instant — a strike simply ends the pump rather than being blocked by it. Samples the cursor
    /// at a fixed cadence, capped at <see cref="MaxSamples"/> pairs.</summary>
    public void Advance(double delta)
    {
        if (Completed || WasCancelled || delta <= 0)
        {
            return;
        }

        _elapsed += delta;

        if (IsPumping)
        {
            // Once heat clamps at 1000 the pump is doing no work — a bellows stroke that raises
            // heat by zero must cost the shape nothing either, or the billet decays for free while
            // fully hot (the mechanism behind the reported softlock: heat pinned at 1000 forever,
            // shape draining to 0 with no strike able to land because ForgeStrike used to no-op
            // while pumping). Below the clamp the pump is still doing real work, so the drift-back
            // trade stands exactly as before.
            if (HeatYPermille < 1000)
            {
                ShapeXPermille = Math.Max(0, ShapeXPermille - (int)Math.Round(BellowsDriftBackPermillePerSecond * delta));
            }

            HeatYPermille = Math.Min(1000, HeatYPermille + TakeWhole(ref _raiseCarry, BellowsRaisePermillePerSecond * delta));
        }
        else
        {
            HeatYPermille = Math.Max(0, HeatYPermille - TakeWhole(ref _drainCarry, HeatDrainPermillePerSecond * delta));
        }

        _sampleAccumulator += delta;
        while (_sampleAccumulator >= SampleIntervalSeconds && _samples.Count / 2 < MaxSamples)
        {
            RecordSample();
            _sampleAccumulator -= SampleIntervalSeconds;
        }

        RepaintUi();
    }

    /// <summary>Hammer strike: advances shape-X proportional to the CURRENT heat (a cold billet
    /// barely moves) and to <see cref="RequiredStrikes"/> (fewer strikes required = bigger payoff
    /// per strike), costs heat, and advances further when it lands inside the tempo window.
    /// No-op once Act 1 is already done.
    ///
    /// <para><b>STRIKE IMPLIES RELEASE (owner ruling).</b> A strike arriving mid-pump stops the
    /// bellows first, then lands exactly as any other strike — it is the release, not a second
    /// input the pump blocks. The prior no-op-while-pumping behaviour combined with the bellows'
    /// hard clamp at <see cref="HeatYPermille"/> == 1000 to make the hammer permanently inert once
    /// a player latched the pump (C3's tap-to-toggle) at full heat: Brian's reported "Strike
    /// 24/21 — Heat 1000 — pumping — the billet is yielding, keep going" was that trap, not a
    /// rare edge case — a latched pump at full heat is exactly where a player who followed the
    /// old readout's own advice ends up.</para>
    /// </summary>
    public void ForgeStrike()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        _holdReleased = true; // the player has started playing: the clock no longer waits on a lesson

        if (IsPumping)
        {
            BellowsStop();
        }

        var tempoError = TempoErrorPermilleNow();
        var onTempo = tempoError <= TempoOnBeatWindowPermille;
        RecordStrike(tempoError);
        LastStrikeWord = HeatWord != "Good" ? HeatWord : onTempo ? "Clean!" : "Glancing";

        // Heat scales the blow, but never all the way to nothing. Brian's 2026-08-14 playtest sat at
        // "Strike 27/21 — Heat 0 — the billet is yielding, keep going": the factor was literally
        // zero, so every strike advanced the shape by zero and the act could not close no matter how
        // long he hammered. Worse, AssistMultiplier — the overrun mechanism that exists precisely to
        // close out a long act — is multiplied by the same term, so the escape hatch was zeroed by
        // the same bug as the trap. The floor keeps heat management the mechanic it is (a cold blow
        // buys a fraction of a hot one) while guaranteeing the act always terminates.
        var heatFactor = Math.Max(ColdStrikeFloor, HeatYPermille / 1000.0);
        var multiplier = onTempo ? StrikeOnTempoBonusMultiplier : 1.0;
        var advance = (int)Math.Round(_strikeAdvancePermille * heatFactor * multiplier * AssistMultiplier);
        ShapeXPermille = Math.Clamp(ShapeXPermille + Math.Max(0, advance), 0, ShapingFinishPermille);
        HeatYPermille = Math.Clamp(HeatYPermille - StrikeHeatCostPermille, 0, 1000);

        Struck?.Invoke(onTempo);
        _canvas.OnStruck(onTempo, LastStrikeWord);
        RepaintUi();

        if (ShapeXPermille >= ShapingFinishPermille)
        {
            FinishShaping();
        }
    }

    /// <summary>Start holding the bellows — heat rises, shape drifts back slightly, hammering is
    /// disabled until <see cref="BellowsStop"/>.</summary>
    public void BellowsStart()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        _holdReleased = true; // the player has started playing: the clock no longer waits on a lesson

        IsPumping = true;
        BellowsPumped?.Invoke();
        RepaintUi();
    }

    /// <summary>The on-screen Bellows button going down. A click is a tap: it starts the pump and
    /// leaves it running, and the next click stops it — the same rule the key follows, and what the
    /// button's own label promises ("or tap to toggle"). It used to be hold-only, so a player who
    /// simply clicked it (the obvious thing to do) got a pump that ran for one frame and a billet
    /// that stayed cold for the whole craft. Holding the button still pumps for as long as it is
    /// held.</summary>
    public void BellowsButtonDown()
    {
        if (_bellowsGesture == BellowsGesture.ToggledOn)
        {
            BellowsStop();
            _bellowsButtonSwallowUp = true;
            return;
        }

        _bellowsButtonSwallowUp = false;
        _bellowsPressedAtMsec = Time.GetTicksMsec();
        _bellowsGesture = BellowsGesture.AwaitingRelease;
        BellowsStart();
        _bellowsStartedByButton = IsPumping; // set after BellowsStart, which may refuse
    }

    /// <summary>The on-screen Bellows button coming up — see <see cref="BellowsButtonDown"/>.</summary>
    public void BellowsButtonUp()
    {
        if (_bellowsButtonSwallowUp)
        {
            _bellowsButtonSwallowUp = false; // this release belongs to the click that stopped it
            return;
        }

        if (_bellowsGesture == BellowsGesture.AwaitingRelease
            && (Time.GetTicksMsec() - _bellowsPressedAtMsec) / 1000.0 < BellowsTapMaxHoldSeconds)
        {
            _bellowsGesture = BellowsGesture.ToggledOn;
            return;
        }

        BellowsStop();
    }

    private bool _bellowsButtonSwallowUp;

    /// <summary>True while the running pump was started from the on-screen button. The key's own
    /// release must not end a gesture the mouse began (hold Shift, click Bellows, let go of Shift
    /// used to undo the click). Cleared by <see cref="BellowsStop"/>.</summary>
    private bool _bellowsStartedByButton;

    /// <summary>Release the bellows. The single owner of clearing <see cref="_bellowsGesture"/> back
    /// to <see cref="BellowsGesture.Idle"/> — every stop, from whichever input, goes through here.
    /// Before this, the mouse bellows button's <c>ButtonUp</c> called this method directly without
    /// touching the gesture field at all, so a keyboard tap-toggle latch (<see
    /// cref="BellowsGesture.ToggledOn"/>) could survive a mouse-driven stop: the pump was off, but
    /// the NEXT Shift press still read as "tap while toggled on, stop it" (a no-op, since it was
    /// already stopped) instead of starting the pump — Shift going dead until pressed twice.</summary>
    public void BellowsStop()
    {
        IsPumping = false;
        _bellowsGesture = BellowsGesture.Idle;
        _bellowsStartedByButton = false;
        RepaintUi();
    }

    /// <summary>One bellows PUMP STROKE — the discrete counterpart to holding the bellows: raises
    /// heat by exactly <see cref="PumpStrokeHeatPermille"/> (clamped at 1000) and applies the SAME
    /// shape-drifts-back rule <see cref="Advance"/> already uses while pumping, scaled to the
    /// equivalent time slice this quantum represents. No wall-clock, no RNG, callable directly by
    /// a headless test.</summary>
    public void PumpStroke()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        _holdReleased = true; // the player has started playing: the clock no longer waits on a lesson

        // The heat-clamp guard belongs here too, and its absence is what CI caught: a fully-shaped
        // billet still unwound 571 -> 531 across ninety seconds of pumping at full heat, because
        // this discrete stroke kept paying the drift-back that Advance had already stopped paying.
        // The rule is the same in both places and must stay the same in both places — a stroke that
        // raises heat by zero has done no work, so it costs the shape nothing. Read the clamp BEFORE
        // raising, exactly as Advance does, or the stroke that arrives at 1000 charges for a heat
        // rise it did not deliver.
        var equivalentSeconds = PumpStrokeHeatPermille / (double)BellowsRaisePermillePerSecond;
        var wasBelowTheClamp = HeatYPermille < 1000;
        HeatYPermille = Math.Clamp(HeatYPermille + PumpStrokeHeatPermille, 0, 1000);
        if (wasBelowTheClamp)
        {
            ShapeXPermille = Math.Max(0, ShapeXPermille - (int)Math.Round(BellowsDriftBackPermillePerSecond * equivalentSeconds));
        }

        BellowsPumped?.Invoke();
        RepaintUi();
    }

    /// <summary>Pure hit-test for an aimed strike: true iff <paramref name="localPos"/> — in
    /// THIS overlay's own local coordinate space — falls within a generous
    /// <see cref="BilletHitBoxSize"/>px square centred on where the billet is actually drawn.
    /// Side-effect-free, so a headless test can call it directly.</summary>
    public bool WouldHit(Vector2 localPos)
    {
        var anchor = BilletAnchorInPanelSpace();
        var half = BilletHitBoxSize / 2f;
        return Math.Abs(localPos.X - anchor.X) <= half && Math.Abs(localPos.Y - anchor.Y) <= half;
    }

    /// <summary>The billet's current screen anchor, in this overlay's own local space — exposed
    /// read-only purely so a headless test can locate <see cref="WouldHit"/>'s hit box without
    /// duplicating canvas-private layout math.</summary>
    public Vector2 BilletAnchor => BilletAnchorInPanelSpace();

    /// <summary>Abandon the run — queues nothing (<see cref="Cancelled"/> only). Leaves no partial
    /// item and no spent material: Act 1 never builds a <see cref="CraftAction"/> at all, so there
    /// is nothing for a cancel to un-do.</summary>
    public void Cancel()
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        WasCancelled = true;
        Cancelled?.Invoke();
        RepaintUi();
    }

    /// <summary>Escape cancels the run — routed through <see cref="Cancel"/> (shared mechanism, <see
    /// cref="ModalEscape"/>). Overrides <c>_Input</c> (not <c>_GuiInput</c>) deliberately: this
    /// overlay is nested DRAWER CONTENT, which already owns Escape for the WHOLE drawer. Godot
    /// calls <c>_Input</c> in reverse tree order — children before parents — so this fires and
    /// marks the event handled before the drawer ever sees it.</summary>
    public override void _Input(InputEvent @event)
    {
        // Keys reach this overlay through _GuiInput, which needs focus; a click on anything
        // outside it (the mentor's button, the HUD) takes focus away. Take it back on the key.
        UiKit.ReclaimKeyboardOnKey(this, @event);

        // Hold Shift, press the mouse on "Got it", let go of Shift, then let go of the mouse: the
        // button still holds visible focus when Shift comes up, so the reclaim above rightly leaves
        // it alone and _GuiInput never sees the release. A pump the key started must still stop on
        // the key's release, so take that one action here without taking focus or consuming it.
        if (!HasFocus() && IsVisibleInTree() && !Completed && !WasCancelled
            && @event.IsActionReleased("bellows"))
        {
            OnBellowsKeyReleased();
        }

        ModalEscape.TryClose(@event, GetViewport(), Visible, Cancel);
    }

    /// <summary>The bellows key coming up, from either input path: <see cref="_GuiInput"/> when
    /// this overlay has focus, or <see cref="_Input"/> when a visible control elsewhere holds it
    /// (see there).</summary>
    private void OnBellowsKeyReleased()
    {
        if (_bellowsStartedByButton)
        {
            return; // the mouse owns this pump; a key coming up does not end it
        }

        if (_bellowsGesture != BellowsGesture.AwaitingRelease)
        {
            BellowsStop(); // plain hold (IsProcessing() was false at press time) — stop as always
            return;
        }

        if ((Time.GetTicksMsec() - _bellowsPressedAtMsec) / 1000.0 < BellowsTapMaxHoldSeconds)
        {
            // A quick TAP: leave the bellows running rather than stopping on release. Fixes
            // FilterKeys/StickyKeys/the one-handed case without touching the hold gesture, which
            // still works exactly as before for anyone who holds past the threshold.
            _bellowsGesture = BellowsGesture.ToggledOn;
            return;
        }

        BellowsStop();
    }

    /// <summary>Real-time input mapping — routes to the SAME public seam methods a scripted test or
    /// the button row drives, so there is exactly one code path for "what a gesture does" regardless
    /// of input source. The keyboard side goes through <see cref="MinigameInput"/>'s
    /// <c>forge_strike</c>/<c>bellows</c> actions (C2, "input substrate before any rebind UI") —
    /// never a raw <see cref="Key"/> match — so a rebind screen can move these keys without this
    /// class changing at all. <c>forge_strike</c> always strikes unaimed (accessible path); a
    /// left-click only strikes if it lands on the billet (<see cref="WouldHit"/>); <c>bellows</c>
    /// holds the bellows (its press check allows echo — a held Shift's OS auto-repeat must keep
    /// re-arming the pump exactly as it always has) — UNLESS the press-release pair was shorter than
    /// <see cref="BellowsTapMaxHoldSeconds"/>, in which case C3's tap-to-toggle escape hatch takes
    /// over: the bellows keep running past release, and the key's NEXT press stops them (the mouse
    /// button, <see cref="_bellowsButton"/>, is unaffected — it stays pure hold, since the
    /// accessibility problem this solves is specific to a held KEYBOARD modifier); a right-button
    /// DRAG quantizes into discrete
    /// <see cref="PumpStroke"/> calls every <see cref="PumpStrokeDragPixels"/> of downward motion (no
    /// raw float ever reaches a scorer).</summary>
    public override void _GuiInput(InputEvent @event)
    {
        if (Completed || WasCancelled)
        {
            return;
        }

        if (@event.IsActionPressed("forge_strike"))
        {
            ForgeStrike();
            return;
        }

        if (@event.IsActionPressed("bellows", allowEcho: true))
        {
            if (_bellowsGesture == BellowsGesture.ToggledOn)
            {
                // A tap while toggled ON stops it — "tap to stop" (never reached via OS echo: the
                // key is not physically held while ToggledOn, so no echo event can occur here).
                // BellowsStop() clears _bellowsGesture back to Idle itself — see its own doc.
                BellowsStop();
                return;
            }

            // IsProcessing() is false only when a caller has taken the clock away from the engine
            // (ForgePlayer's "this policy owns the clock") — see BellowsTapMaxHoldSeconds' own doc
            // for why a real-time tap/hold read is meaningless (and dangerous) there. In that case
            // this whole gesture-tracking block is skipped and the release below always behaves as
            // a plain hold, bit-for-bit the pre-C3 code.
            if (!IsProcessing())
            {
                _bellowsGesture = BellowsGesture.Idle;
            }
            else if (@event is not InputEventKey { Echo: true })
            {
                // A genuine new press (or the on-screen button's own synthetic event, which never
                // echoes) starts a fresh hold-vs-tap measurement window. An OS auto-repeat ECHO
                // mid-hold falls through here and touches nothing, leaving the ORIGINAL press's
                // timestamp and AwaitingRelease state exactly as they were.
                _bellowsPressedAtMsec = Time.GetTicksMsec();
                _bellowsGesture = BellowsGesture.AwaitingRelease;
            }

            BellowsStart(); // every press AND every OS auto-repeat echo keeps the pump/cue going
            return;
        }

        if (@event.IsActionReleased("bellows"))
        {
            OnBellowsKeyReleased();
            return;
        }

        switch (@event)
        {
            case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mb:
                // Clicking must not cost the player their keyboard — and if a child button holds
                // focus, Space would press THAT instead of striking the billet.
                UiKit.ReclaimKeyboard(this);
                if (WouldHit(mb.Position))
                {
                    ForgeStrike();
                }

                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: true }:
                _pumpDragArmed = true;
                _pumpDragAccumulatorPixels = 0;
                break;
            case InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false }:
                _pumpDragArmed = false;
                _pumpDragAccumulatorPixels = 0;
                break;
            case InputEventMouseMotion mm:
                if (_pumpDragArmed)
                {
                    AccumulatePumpDrag(mm.Relative.Y);
                }

                break;
        }
    }

    /// <summary>Quantizes the right-button drag into discrete <see cref="PumpStroke"/> calls: every
    /// <see cref="PumpStrokeDragPixels"/> of DOWNWARD motion (pulling the bellows handle down) fires
    /// one stroke; upward jitter is ignored rather than subtracted, so an unsteady hand never loses
    /// banked progress.</summary>
    private void AccumulatePumpDrag(float relativeY)
    {
        if (relativeY <= 0)
        {
            return;
        }

        _pumpDragAccumulatorPixels += relativeY;
        while (_pumpDragAccumulatorPixels >= PumpStrokeDragPixels)
        {
            PumpStroke();
            _pumpDragAccumulatorPixels -= PumpStrokeDragPixels;
        }
    }

    private Vector2 BilletAnchorInPanelSpace() => ToPanelSpace(ForgeSceneCanvas.BilletOnAnvil(_canvas.Size));

    /// <summary>Translates a point from the Anvil Map canvas's own local coordinate space into this
    /// overlay's local space (composing global transforms).</summary>
    private Vector2 ToPanelSpace(Vector2 canvasLocalPos)
    {
        var globalPos = _canvas.GetGlobalTransform() * canvasLocalPos;
        return GetGlobalTransform().AffineInverse() * globalPos;
    }

    /// <summary>G1 result ceremony banding: a presentation-only PREVIEW of which
    /// <see cref="QualityGrade"/> band a folded per-mille grade is heading toward — mirrors
    /// <c>QualityRoller.RollActive</c>'s own band thresholds (200/550/780/930) but deliberately
    /// WITHOUT its ±25 jitter or its material-grade ceiling. Static/pure so every craft overlay
    /// (this one's Act 2 sibling, plus Brew/Assemble/Scrape) shares ONE banding rule.</summary>
    public static QualityGrade PreviewGrade(int performanceGradePermille)
    {
        var clamped = Math.Clamp(performanceGradePermille, 0, 1000);
        return clamped switch
        {
            < 200 => QualityGrade.Poor,
            < 550 => QualityGrade.Common,
            < 780 => QualityGrade.Fine,
            < 930 => QualityGrade.Superior,
            _ => QualityGrade.Masterwork,
        };
    }

    private void RecordSample()
    {
        if (_samples.Count / 2 >= MaxSamples)
        {
            return;
        }

        _samples.Add(ShapeXPermille);
        _samples.Add(HeatYPermille);
    }

    private void RecordStrike(int tempoErrorPermille)
    {
        if (_strikes.Count / 2 >= MaxSamples)
        {
            return;
        }

        _strikes.Add(ShapeXPermille);
        _strikes.Add(tempoErrorPermille);
    }

    /// <summary>Distance from the nearest tempo-metronome pulse, mapped to [0, 1000] (0 = dead on
    /// beat, 1000 = exactly off-beat at the half-period). A pure function of the accumulated clock
    /// — no engine RNG, no wall-clock.</summary>
    private int TempoErrorPermilleNow()
    {
        var phase = _elapsed % TempoPeriodSeconds;
        var halfPeriod = TempoPeriodSeconds / 2.0;
        var distance = Math.Min(phase, TempoPeriodSeconds - phase);
        return (int)Math.Round(Math.Clamp(distance / halfPeriod, 0.0, 1.0) * 1000.0);
    }

    private void FinishShaping()
    {
        Completed = true;

        if (_recipe is not null && _profession is not null)
        {
            var partial = new ForgeTraceInput(ImmutableList.CreateRange(_samples), ImmutableList.CreateRange(_strikes), PathSeed);
            PreviewGradePermille = ForgeScorer.Score(_recipe, partial, _unlockedTalents, _profession).GradePermille;
        }

        var result = new ShapingResult(
            ImmutableList.CreateRange(_samples),
            ImmutableList.CreateRange(_strikes),
            PathSeed,
            HeatYPermille,
            StrikesLanded);
        RepaintUi();
        ShapingDone?.Invoke(result);
    }

    private void EnsureBuilt()
    {
        if (_built)
        {
            return;
        }

        MinigameInput.RegisterActions(); // C2: forge_strike/bellows must exist before any _GuiInput can fire

        Name = "ForgeMinigame";
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MouseFilter = MouseFilterEnum.Stop; // an open overlay owns clicks — never passes through to what it covers

        // Sets FocusMode AND actually takes focus — see UiKit.ClaimKeyboard's own doc for why a
        // bare FocusMode assignment alone left the craft unplayable from the keyboard.
        UiKit.ClaimKeyboard(this);

        // Pinned to the overlay's own rect. Left unanchored, this box sized itself to its CONTENT's
        // minimum instead of to the room it has — and the canvas below used to ask for 340px, so on
        // the 648px floor window the column was taller than the drawer and the Hammer, Bellows and
        // Cancel buttons were pushed past the bottom edge: their rects sat at y=631..666 with only a
        // sliver showing, and a real mouse click at their centre landed outside the window. The
        // keyboard still worked, which is how every scripted playtest kept passing (they pressed by
        // signal or by key). Found 2027-01-01 by a playtest that clicks for real.
        var body = new VBoxContainer { Name = "ForgeMinigameBody" };
        body.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(body);

        _titleLabel = new Label { Name = "ForgeMinigameTitle" };
        _titleLabel.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        _titleLabel.ThemeTypeVariation = GameTheme.HeaderThemeType;
        body.AddChild(_titleLabel);

        // Fill the drawer: a short strip left most of the panel empty, which made the forge read as
        // a widget rather than a room.
        // A FLOOR, not the size: ExpandFill below gives the canvas every pixel the title, readout
        // and button row do not need, so it still fills the drawer on a tall window. 340 was a floor
        // the drawer could not pay at 648px (see the body's own comment above).
        _canvas = new AnvilMapCanvas { Name = "AnvilMapCanvas", CustomMinimumSize = new Vector2(0, CanvasMinHeight) };
        _canvas.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _canvas.SizeFlagsVertical = SizeFlags.ExpandFill;
        body.AddChild(_canvas);

        // Everything the player reads or presses hangs on the canvas at a fixed anchor, over the
        // picture it belongs to. Nothing here is in the column with the canvas, so no text that
        // changes can move the room (note 9: the backdrop jumped sideways on a Shift press).
        _canvas.AddChild(BuildShapePlaque());

        // C2: the cap reads the LIVE InputMap binding instead of a hardcoded key name.
        _hammerButton = KeyCap.Cap("HammerStrike", MinigameInput.KeyLabelFor("forge_strike"), width: 190f);
        _hammerButton.Pressed += ForgeStrike;
        _canvas.AddChild(KeyCap.OnPlaque(_hammerButton, "Strike", anchorX: 0.505f));

        // C3: the button follows the same rule as the key: hold to pump, or click once to start and
        // once to stop (BellowsButtonDown/Up). The cap stays pressed in while they run.
        _bellowsButton = KeyCap.Cap("Bellows", MinigameInput.KeyLabelFor("bellows"), width: 96f);
        _bellowsButton.TooltipText = "Hold, or tap to start and tap to stop.";
        _bellowsButton.ButtonDown += BellowsButtonDown;
        _bellowsButton.ButtonUp += BellowsButtonUp;
        _canvas.AddChild(KeyCap.OnPlaque(_bellowsButton, "Bellows", anchorX: 0.18f));

        _cancelButton = new Button { Name = "ForgeMinigameCancel", Text = "Cancel" };
        _cancelButton.Pressed += Cancel;
        _cancelButton.AnchorLeft = _cancelButton.AnchorRight = 1f;
        _cancelButton.AnchorTop = _cancelButton.AnchorBottom = 1f;
        _cancelButton.OffsetLeft = _cancelButton.OffsetRight = -8f;
        _cancelButton.OffsetTop = _cancelButton.OffsetBottom = -8f;
        _cancelButton.GrowHorizontal = GrowDirection.Begin;
        _cancelButton.GrowVertical = GrowDirection.Begin;
        _canvas.AddChild(_cancelButton);

        // Control buttons must never hold the keyboard — a focused Button eats Space to press
        // itself, which is why clicking "Bellows" once made Space pump instead of strike.
        UiKit.MakeButtonsMouseOnly(this);

        _built = true;
        RepaintUi();
    }

    /// <summary>The wooden plaque at the top of the room: "Shaped 64%", its bar, and the one line
    /// saying what to do now. Shape is the finish line, so it is the one number the forge shows.</summary>
    private Control BuildShapePlaque()
    {
        var column = new VBoxContainer { Name = "ForgeShapePlaque", MouseFilter = MouseFilterEnum.Ignore };
        column.AddThemeConstantOverride("separation", 3);
        column.AnchorLeft = 0.2f;
        column.AnchorRight = 0.8f;
        column.OffsetTop = 6f;

        var plaque = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore, SizeFlagsHorizontal = SizeFlags.ShrinkCenter };
        plaque.AddThemeStyleboxOverride("panel", KeyCap.PlaqueStyle());
        _shapeLabel = new Label { Name = "ForgeShapeLabel", MouseFilter = MouseFilterEnum.Ignore };
        _shapeLabel.AddThemeColorOverride("font_color", new Color("3a2010"));
        _shapeLabel.AddThemeFontSizeOverride("font_size", 20);
        plaque.AddChild(_shapeLabel);
        column.AddChild(plaque);

        _shapeBar = new ProgressBar
        {
            Name = "ForgeShapeBar",
            MinValue = 0,
            MaxValue = 100,
            Step = 1,
            ShowPercentage = false,
            CustomMinimumSize = new Vector2(0, 18),
            MouseFilter = MouseFilterEnum.Ignore,
        };
        var track = new StyleBoxFlat { BgColor = new Color(0.10f, 0.08f, 0.12f, 0.95f), BorderColor = new Color(0.62f, 0.62f, 0.68f) };
        track.SetBorderWidthAll(2);
        track.SetCornerRadiusAll(3);
        _shapeBar.AddThemeStyleboxOverride("background", track);
        var fill = new StyleBoxFlat { BgColor = new Color(0.55f, 0.80f, 0.24f) };
        fill.SetBorderWidthAll(2);
        fill.BorderColor = Colors.Transparent;
        fill.SetCornerRadiusAll(3);
        _shapeBar.AddThemeStyleboxOverride("fill", fill);
        column.AddChild(_shapeBar);

        _readoutLabel = new Label
        {
            Name = "ForgeMinigameReadout",
            ClipText = true,
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        _readoutLabel.AddThemeFontSizeOverride("font_size", 18);
        _readoutLabel.AddThemeColorOverride("font_outline_color", new Color(0.07f, 0.05f, 0.08f));
        _readoutLabel.AddThemeConstantOverride("outline_size", 6);
        column.AddChild(_readoutLabel);
        return column;
    }

    // Last-rendered label state — so the per-frame RepaintUi (called from _Process→Advance every
    // frame) only rebuilds the readout/title strings when something actually changed.
    private int _lastShapeX = int.MinValue;
    private int _lastHeatY = int.MinValue;
    private bool _lastPumping;
    private bool _lastCompleted;
    private bool _lastCancelled;

    /// <summary>Render-only — reads the current run state, writes no scoring state. Called after
    /// every state-changing call above AND every frame via <see cref="Advance"/> (for the canvas's
    /// live tempo/heat animation); the label/button rebuild is gated on an actual state change.</summary>
    private void RepaintUi()
    {
        if (!_built)
        {
            return;
        }

        _canvas.ShapeFraction = ShapeXPermille / (float)Math.Max(1, ShapingFinishPermille);
        _canvas.HeatPermille = HeatYPermille;
        _canvas.GoodFromPermille = GoodHeatFromPermille;
        _canvas.GoodToPermille = GoodHeatToPermille;
        _canvas.OnBeat = TempoErrorPermilleNow() <= TempoOnBeatWindowPermille;
        _canvas.TempoPhase = (float)(_elapsed % TempoPeriodSeconds / TempoPeriodSeconds);
        _canvas.IsPumping = IsPumping;
        _canvas.QueueRedraw();

        if (ShapeXPermille == _lastShapeX && HeatYPermille == _lastHeatY && IsPumping == _lastPumping
            && Completed == _lastCompleted && WasCancelled == _lastCancelled)
        {
            return; // nothing the text/buttons show has changed — skip the string work
        }

        if (IsPumping != _lastPumping)
        {
            KeyCap.SetHeld(_bellowsButton, IsPumping);
        }

        _lastShapeX = ShapeXPermille;
        _lastHeatY = HeatYPermille;
        _lastPumping = IsPumping;
        _lastCompleted = Completed;
        _lastCancelled = WasCancelled;

        _titleLabel.Text = $"Shape it: {_recipe?.Name ?? RecipeId}";

        _shapeBar.Value = ShapedPercent;
        _shapeLabel.Text = $"Shaped {ShapedPercent}%";
        _readoutLabel.Text = StatusText;

        _hammerButton.Disabled = Completed || WasCancelled;
        _bellowsButton.Disabled = Completed || WasCancelled;
    }

    /// <summary>
    /// Act 1's moving parts over the shared room (<see cref="ForgeSceneCanvas"/>): the billet on the
    /// anvil, and the hammer, which is the metronome. It lifts through the beat and lands on the
    /// billet exactly on it. A strike throws sparks and the word for what that blow was.
    /// </summary>
    private sealed partial class AnvilMapCanvas : ForgeSceneCanvas
    {
        public float ShapeFraction;
        public bool OnBeat;
        public float TempoPhase; // 0..1 through the beat period (fed each frame)

        // Deterministic spark directions (deg, speed): -90 is straight up. No RNG.
        private static readonly (float Ang, float Spd)[] SparkDirs =
        {
            (-95, 190), (-80, 150), (-110, 165), (-70, 205), (-100, 140), (-85, 225), (-120, 135), (-62, 175),
            (-90, 195), (-75, 160), (-105, 178), (-65, 152), (-115, 148), (-95, 212), (-82, 188), (-100, 168),
        };

        private static readonly Vector2[] ShakeTable = { new(1, -1), new(-1, 1), new(-1, -1), new(1, 1) };

        /// <summary>Hit-stop: how long an on-tempo strike freezes the scene's ambient clock, which
        /// is what reads as impact. Drained by the same accumulated clock as everything else here.</summary>
        private const float HitStopSeconds = 0.04f;

        private const float SparkSeconds = 0.4f;
        private const float WordSeconds = 0.9f;
        private const float RingSeconds = 0.15f;

        private readonly List<(Vector2 Pos, Vector2 Vel, float Life)> _sparks = new();
        private readonly Texture2D?[] _billet = new Texture2D?[4];
        private Texture2D? _hammer;
        private float _hitStop;
        private float _shake;
        private float _ring;      // seconds left of the on-beat ring
        private float _wordLife;  // seconds left of the strike word
        private string _word = string.Empty;

        protected override void LoadOwnTextures()
        {
            for (var i = 0; i < _billet.Length; i++)
            {
                _billet[i] = LoadTex($"billet_{i}");
            }

            _hammer = LoadTex("hammer");
        }

        public void ClearEffects()
        {
            _sparks.Clear();
            _hitStop = _shake = _ring = _wordLife = 0f;
        }

        public void OnStruck(bool onTempo, string word)
        {
            var origin = BilletOnAnvil(Size);
            var u = UnitFor(Size);
            for (var i = 0; i < (onTempo ? SparkDirs.Length : SparkDirs.Length / 2); i++)
            {
                var (ang, spd) = SparkDirs[i];
                _sparks.Add((origin, Vector2.FromAngle(Mathf.DegToRad(ang)) * spd * u, SparkSeconds));
            }

            _word = word;
            _wordLife = WordSeconds;
            _shake = onTempo ? 3.2f : 1.6f;
            if (onTempo)
            {
                _ring = RingSeconds;
                _hitStop = HitStopSeconds;
            }
        }

        public override void _Process(double delta)
        {
            var dt = (float)delta;
            StepScene(dt, frozen: _hitStop > 0f);
            _hitStop = Math.Max(0f, _hitStop - dt);
            _shake = Math.Max(0f, _shake - 14f * dt);
            _ring = Math.Max(0f, _ring - dt);
            _wordLife = Math.Max(0f, _wordLife - dt);
            for (var i = _sparks.Count - 1; i >= 0; i--)
            {
                var (pos, vel, life) = _sparks[i];
                vel.Y += 320f * dt;
                if (life <= dt)
                {
                    _sparks.RemoveAt(i);
                    continue;
                }

                _sparks[i] = (pos + vel * dt, vel, life - dt);
            }

            QueueRedraw();
        }

        public override void _Draw()
        {
            if (Size.X <= 0 || Size.Y <= 0)
            {
                return;
            }

            var u = UnitFor(Size);
            DrawRoom(Size);
            DrawHeatGauge(Size);

            // Only the work shakes. The room and the gauge hold still, so they can be read mid-blow.
            var shake = ShakeTable[(int)(Anim * 60f) % ShakeTable.Length] * _shake;
            var billet = BilletOnAnvil(Size) + shake;
            DrawBillet(_billet, billet, ShapeFraction, u);
            DrawHammer(billet, u);

            foreach (var (pos, _, life) in _sparks)
            {
                var spark = new Color(1f, 0.92f, 0.6f).Lerp(new Color(0.85f, 0.25f, 0.12f), 1f - life / SparkSeconds);
                DrawRect(new Rect2(pos - Vector2.One * 1.5f * u, Vector2.One * 3f * u), spark);
            }

            if (_ring > 0f)
            {
                var t = 1f - _ring / RingSeconds;
                DrawArc(billet, (10f + 30f * t) * u, 0f, Mathf.Tau, 28, new Color(1f, 0.96f, 0.7f, 1f - t), 2.5f * u);
            }

            if (_wordLife > 0f)
            {
                var t = 1f - _wordLife / WordSeconds;
                var color = _word switch
                {
                    "Clean!" => new Color(0.60f, 0.95f, 0.40f),
                    "Cold" => ColdColor,
                    "Too hot" => TooHotColor,
                    _ => new Color(0.92f, 0.88f, 0.95f),
                };
                DrawWords(_word, billet + new Vector2(-62f, -26f - 16f * t) * u, Mathf.RoundToInt(26f * u),
                    new Color(color, Math.Min(1f, _wordLife / 0.3f)), centred: true);
            }
        }

        /// <summary>The smith's hand is right of the billet, so the head lifts up and away and comes
        /// down flat on the bar. It turns gold inside the on-beat window: that is when to press.</summary>
        private void DrawHammer(Vector2 billet, float u)
        {
            const float down = -88f;
            const float up = -36f;
            var swing = TempoPhase < 0.78f
                ? Mathf.Lerp(down, up, Mathf.Sin(TempoPhase / 0.78f * Mathf.Pi / 2f))
                : Mathf.Lerp(up, down, Mathf.Pow((TempoPhase - 0.78f) / 0.22f, 2f));
            var hand = billet + new Vector2(60f, -20f) * u;
            var tint = OnBeat ? new Color(1.0f, 0.88f, 0.45f) : Colors.White;
            var scale = 2.5f * u;
            DrawSetTransform(hand, Mathf.DegToRad(swing), Vector2.One);
            if (_hammer is not null)
            {
                // The grip is at the bottom centre of the sprite (14, 27 of 28x28).
                DrawTextureRect(_hammer, new Rect2(new Vector2(-14f, -27f) * scale, _hammer.GetSize() * scale), false, tint);
            }
            else
            {
                DrawLine(Vector2.Zero, new Vector2(0f, -60f * u), tint, 4f * u);
            }

            DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
        }
    }

    /// <summary>
    /// Claim the keyboard the moment this overlay actually appears on screen.
    ///
    /// <para>Focus used to be claimed once from <c>EnsureBuilt</c>, which production runs at boot
    /// with the overlay HIDDEN — and <see cref="GodotClient.Ui.UiKit.ClaimKeyboard"/> defers its grab
    /// behind an <c>IsVisibleInTree()</c> guard, so that grab silently did nothing and was never
    /// retried. The only moment that is reliably correct is when THIS node becomes visible in the
    /// tree, which is exactly what this notification reports. The overlay owns its own focus; no
    /// caller has to remember — <see cref="QuenchMinigame"/> repeats this exact pattern for the
    /// SAME reason on Act 2's handoff (PT1's dead-keyboard bug, do not reintroduce it).</para>
    /// </summary>
    public override void _Notification(int what)
    {
        if (what == NotificationVisibilityChanged && IsVisibleInTree())
        {
            GodotClient.Ui.UiKit.ClaimKeyboard(this);
        }
    }
}
