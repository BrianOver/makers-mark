using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Contracts;
using GameSim.Drama;
using GameSim.Flavor;
using GameSim.Flavor.Packs;
using GameSim.Professions;
using Godot;
using GodotClient.Panels;
using GodotClient.Ui;

namespace GodotClient.Town2d;

/// <summary>
/// U1: the 2.5D Stardew-style town — same public contract <c>town3d.Town3D</c> exposes (the pivot
/// plan's "THE Town2D CONTRACT"), so <c>MainUi</c>'s U2 cutover is a single constructor-line swap.
/// Presentation-only (KTD2): every method here reads <see cref="Adapter"/>'s already-computed
/// <see cref="GameState"/> and writes ONLY render-facing node properties — no sim rule lives in
/// this file, no RNG, no wall-clock (KTD4/KTD5).
///
/// <para><b>Node graph</b> (pivot plan §"Node architecture"): this <see cref="Control"/> hosts one
/// <see cref="SubViewportContainer"/> (nearest-filtered) wrapping a fixed 640×360 <see
/// cref="SubViewport"/> (pixel-snapped) whose <see cref="World"/> holds a non-sorted <see
/// cref="Ground"/> tile layer, a <see cref="YSort"/> container (buildings + player + heroes — the
/// whole 2.5D depth illusion), an <see cref="Fx"/> layer for forge VFX, a dusk <see
/// cref="CanvasModulate"/>, and the follow <see cref="Cam"/>. Every pixel/filter/snap flag is set
/// HERE at runtime in <see cref="Build"/> — <c>project.godot</c> is deny-listed and (per the plan)
/// carries no [rendering]/[display] section for this to lean on.</para>
///
/// <para><b>Reconciliation note for U2/the orchestrator</b> — MainUi's <c>OnTownBuildingClicked</c>
/// switch (MainUi.cs:1364-1371) currently matches Town3D's CAPITALIZED <c>ClickKey</c> strings
/// ("Forge"/"Shop"/"Tavern"/"Gate"/"Bounties"). <see cref="Building2D"/> (U3) emits its single flat
/// <c>Key</c> string verbatim (confirmed by <c>Building2DInteractionTests.RaisePick_FiresPickedWithKey</c>,
/// which asserts the LOWERCASE key round-trips), and this class's <see cref="TownLayout2D"/> table
/// uses Town3D's lowercase <c>Building3D.Key</c> vocabulary ("forge"/"market"/"tavern"/"minegate"/
/// "noticeboard") for both <see cref="FindBuilding"/> and the re-emitted <see cref="BuildingClicked"/>
/// event — there is no separate capitalized click-key in the 2D town. U2 must lower-case (and
/// rename Shop/Gate/Bounties→market/minegate/noticeboard) MainUi's switch cases, not the other way
/// around — changing <see cref="TownLayout2D"/>'s keys would break <see cref="FindBuilding"/>
/// parity with Town3D's own lookup vocabulary that the plan explicitly asks this class to mirror.</para>
///
/// <para><b>HeroActor2D state</b> — unlike <c>HeroActor3D</c> (driven by <c>Town3D</c> calling
/// <c>Advance(delta)</c> every frame from <em>this</em> class), <see cref="HeroActor2D"/> owns its
/// own <c>_Process</c> and exposes a live <see cref="HeroActor2D.State"/> getter, so <see
/// cref="OnPhaseCompleted"/>'s choreography reads it directly (no shadow bookkeeping needed here)
/// — <c>WalkingOut</c>→<c>Away</c> and <c>WalkingIn</c>→<c>Wandering</c> transitions happen
/// autonomously inside <see cref="HeroActor2D"/> on arrival.</para>
/// </summary>
public partial class Town2D : Control
{
    // Nominal SubViewport size. The live size is owned by the SubViewportContainer (Stretch=true
    // with StretchShrink=2 — see Build), which sets it to window/2, so at the default 1152x648
    // window the real canvas is 576x324, close to these numbers but not equal to them. Kept as the
    // reference framing for the overview-capture math + tests.
    public const int ViewportWidth = 640;
    public const int ViewportHeight = 360;

    /// <summary>
    /// Camera zoom. 1, deliberately: the Stardew-close framing is produced by the container's
    /// <c>StretchShrink</c> (see <see cref="Build"/>), which is a TRUE low-res canvas upscaled by an
    /// integer. Magnifying with camera zoom instead renders the world at full window resolution and
    /// merely draws it big — smooth-edged sprites in a pixel-art game — and stacking the two
    /// multiplied to 4x and pushed buildings off the top of the screen. One magnification dial only.
    /// </summary>
    private const float CameraZoom = 1f;

    /// <summary>
    /// How much of the world, in PIXELS OF WIDTH, should be on screen at once. 480px is 30 tiles.
    ///
    /// <para>Was 576 (36 tiles, the history below). The owner played that on a full-size window and
    /// said "the zoom is far off so things look off". 480 is the step between the two values already
    /// tried: a 1152px window still lands on shrink 2, and a 1920px one moves from shrink 3 (40 tiles)
    /// to shrink 4 (30 tiles), so people and stations are a third larger where he actually plays.</para>
    ///
    /// <para>Was 384 (24 tiles), tuned against a single screenshot. The owner played it and said "world is
    /// a little... too zoomed in now" — which is the same complaint as the earlier "buildings are too
    /// small, world limited" seen from the other side: that fix corrected the SIZE of things and
    /// overshot into standing too close to them.</para>
    ///
    /// <para>576 rather than something between: <see cref="ShrinkFor"/> must stay an INTEGER (pixel-art
    /// textures under a Nearest filter shimmer on a fractional resample), so at a 1152px-wide window the
    /// only choices either side of 3 are 2 and 4. 576 lands on shrink 2 — the single available step
    /// outward. There is no finer dial here without giving up the crisp-pixel rule.</para>
    ///
    /// <para>This, not the shrink factor, is the real design intent. Holding it fixed is what makes the
    /// framing resolution-independent. STILL NEEDS A HUMAN EYE: nobody has looked at 36 tiles yet.</para>
    /// </summary>
    public const int TargetVisibleWorldWidth = 480;

    /// <summary>
    /// The container's live <c>StretchShrink</c> — how many screen pixels one world pixel is drawn as.
    /// <see cref="FollowPlayer"/> needs it to convert a screen-space measurement back to world space.
    ///
    /// <para><b>Was a hardcoded 3, which made the framing depend on the monitor.</b> The canvas is
    /// window-size / shrink, so a fixed shrink means a bigger window shows MORE WORLD rather than the
    /// same world larger: 24 tiles across at 1152x648, 40 at 1080p, 53 at 1440p. Everything would look
    /// progressively tinier the better your display, which is very likely why "buildings are too small,
    /// world limited" survived the first framing fix — that fix was verified at 1152x648 and nowhere
    /// else.</para>
    ///
    /// <para>Derived from the viewport now, so tiles-on-screen stays put. Kept an INTEGER because these
    /// are pixel-art textures under a Nearest filter: a fractional shrink resamples and shimmers, which
    /// is worse than being a tile or two off the ideal framing. Floored at 2 so a small window cannot
    /// end up at 1 (no upscale at all, hairline pixels).</para>
    /// </summary>
    /// Initialised from <see cref="ShrinkFor"/> at the project's default window width rather than a literal:
    /// a hardcoded default silently disagreed with <see cref="TargetVisibleWorldWidth"/> the moment that
    /// constant moved, which is the exact drift <see cref="ShrinkFor"/> exists to prevent. Only a fallback —
    /// <c>ApplyCanvasShrink</c> replaces it from the live viewport on the first resize.
    public int CanvasShrink { get; private set; } = ShrinkFor(DefaultWindowWidth);

    /// <summary>The window width the project boots at (<c>project.godot</c>'s viewport width), used only to
    /// seed <see cref="CanvasShrink"/> before the first resize reports a real one.</summary>
    private const float DefaultWindowWidth = 1152f;

    /// <summary>The integer shrink that puts <see cref="TargetVisibleWorldWidth"/> closest to on screen
    /// for a window <paramref name="screenWidth"/> px wide. Pure, so a test can check the ladder without
    /// resizing anything.</summary>
    public static int ShrinkFor(float screenWidth) =>
        Math.Max(2, (int)MathF.Round(screenWidth / TargetVisibleWorldWidth));

    /// <summary>
    /// The integer shrink used while the player is inside a room <paramref name="roomSizePx"/> world
    /// pixels in size, for a town area <paramref name="viewSize"/> logical pixels in size.
    ///
    /// <para>The owner's note on the shop was "confusing af looking inside", and the plan's rule for
    /// rooms is that each one fills the window instead of sitting as a small picture in a dark frame.
    /// Rooms are 288 to 384 world pixels wide, so at the town's own shrink (about 480 world pixels
    /// across) a room covered little more than half the window.</para>
    ///
    /// <para>The largest whole number at which the room overflows the view by no more than a tenth
    /// of its width and a quarter of its height. A small overflow is better than a frame: the part
    /// that leaves the screen first is ceiling, and the camera follows the player as it does in
    /// town. Never below the town's shrink, so walking indoors never zooms out. Pure, so a test can
    /// check the ladder.</para>
    /// </summary>
    public static int InteriorShrinkFor(Vector2 viewSize, Vector2 roomSizePx)
    {
        var town = ShrinkFor(viewSize.X);
        if (roomSizePx.X <= 0f || roomSizePx.Y <= 0f || viewSize.Y <= 0f)
        {
            return town;
        }

        var byWidth = (int)MathF.Floor(viewSize.X * InteriorWidthOverflow / roomSizePx.X);
        var byHeight = (int)MathF.Floor(viewSize.Y * InteriorHeightOverflow / roomSizePx.Y);
        return Math.Max(town, Math.Min(byWidth, byHeight));
    }

    /// <summary>How far past the view a room may reach, as a multiple of the view's own size.</summary>
    private const float InteriorWidthOverflow = 1.1f;

    /// <inheritdoc cref="InteriorWidthOverflow"/>
    private const float InteriorHeightOverflow = 1.25f;

    private const int TileSize = TownLayout2D.TileSize;

    /// <summary>How long the camera lingers on the gate when a party leaves. Long enough to read the
    /// moment, short enough that it never feels like the game took the controls away — the player can
    /// walk throughout, and the camera returns to wherever they actually got to.</summary>
    private const float MineGateFocusSeconds = 3.2f;

    /// <summary>Where a focus beat is pointing, or null when the camera belongs to the player.</summary>
    private Vector2? _focusTarget;

    /// <summary>Seconds left on the current focus beat; 0 or less means the player has the camera.
    /// Accumulated-delta, matching every other timer in this file — no engine Tween anywhere here.</summary>
    private float _focusRemaining;

    /// <summary>P2-SCREEN-22: true exactly when <see cref="Cam"/> is centred on the player, false
    /// for as long as a <see cref="FocusOn"/>/<see cref="FocusOnMineGate"/> timed borrow (a Send-Off
    /// departure pan, the Reask camera peek) has the screen showing somewhere else. <see
    /// cref="GodotClient.MainUi.UpdateInteractPrompt"/> reads this to hide the "E · {name}" chip
    /// during a focus beat — the player keeps walking and <see cref="WorldInputNode"/> keeps
    /// scanning throughout one (see <see cref="FocusOn"/>'s own doc), so a target can stay active
    /// the whole time; without this gate the chip kept floating over whatever the player was last
    /// standing next to while the visible frame showed a different part of the town entirely.</summary>
    public bool IsCameraOnPlayer => _focusRemaining <= 0f;

    public SubViewportContainer ViewportContainer { get; private set; } = null!;
    /// <summary>Named <c>WorldViewport</c> rather than <c>Viewport</c> to avoid shadowing the
    /// Godot <see cref="Godot.Viewport"/> TYPE (needed unqualified below for <see
    /// cref="Godot.Viewport.DefaultCanvasItemTextureFilter"/>) with an instance property of the
    /// same name within this class's scope.</summary>
    public SubViewport WorldViewport { get; private set; } = null!;
    public Node2D World { get; private set; } = null!;
    public TileMapLayer Ground { get; private set; } = null!;
    public Node2D YSort { get; private set; } = null!;
    public Node2D BuildingsRoot { get; private set; } = null!;
    public Node2D HeroesRoot { get; private set; } = null!;
    public Node2D TownsfolkRoot { get; private set; } = null!;
    public Node2D Fx { get; private set; } = null!;
    public CanvasModulate DuskModulate { get; private set; } = null!;
    public Camera2D Cam { get; private set; } = null!;
    public PlayerController2D Player { get; private set; } = null!;
    public WorldInput2D WorldInputNode { get; private set; } = null!;

    /// <summary>Re-emits <see cref="Building2D.Picked"/> — the click-key vocabulary (see this
    /// class's own doc for the U2 lower-case reconciliation note).</summary>
    public event Action<string>? BuildingClicked;

    /// <summary>Re-emits <see cref="HeroActor2D.Picked"/> — hero id.</summary>
    public event Action<int>? HeroClicked;

    /// <summary>P2-LONG-18: re-emits <see cref="TownsfolkNpc2D.Picked"/> for <see cref="Assessor"/>
    /// specifically — the one townsfolk NPC built with <c>clickable: true</c> (see
    /// <see cref="BuildAssessor"/>). Parameterless, same reason <see cref="TownsfolkNpc2D.Picked"/>
    /// itself is: there is exactly one Voss.</summary>
    public event Action? AssessorClicked;

    /// <summary>P2-MEMORY-22 ("the east field remembers", link 5): re-emits <see
    /// cref="Building2D.Picked"/> for <see cref="MemorialWall"/> specifically — mirrors <see
    /// cref="AssessorClicked"/>'s exact shape (parameterless; there is exactly one memorial wall)
    /// rather than folding it into <see cref="BuildingClicked"/>'s venue-key vocabulary, since this
    /// structure is not one of <see cref="TownLayout2D.Venues"/> and has no entry in
    /// <c>MainUi.OnTownBuildingClicked</c>'s switch to fall through to.</summary>
    public event Action? MemorialWallClicked;

    /// <summary>U1 (painted-interiors plan): re-emits <see cref="InteriorRoom2D.StationActivated"/>
    /// — the WHOLE <see cref="InteriorLayout2D.StationSpec"/> (U3: Action/Focus/HoverLine/FlavorLine
    /// together), mirroring how <see cref="BuildingClicked"/> re-emits <see cref="Building2D.Picked"/>
    /// for town buildings. <c>MainUi</c> subscribes this onto its own <c>OnStationActivated</c>,
    /// which routes a real verb (with its optional Focus) through the existing
    /// <c>OnInteriorHotspotActivated</c> or shows an honest flavor toast.</summary>
    public event Action<InteriorLayout2D.StationSpec>? StationActivated;

    /// <summary>Re-emits <see cref="WorldInput2D.NoTargetInteract"/> — an "interact" (E) press with no
    /// station in range, carrying the one-line honest message to show. <c>MainUi</c> subscribes this
    /// onto its own <c>ShowBellToast</c>, the same reused rejection-toast banner every other transient
    /// one-liner in that class shows (mirrors <see cref="StationActivated"/>'s flavor-toast re-emit,
    /// one level up).</summary>
    public event Action<string>? NoTargetInteract;

    /// <summary>U4 (painted-interiors plan): raised at the END of <see cref="ExitInterior"/> — the
    /// ONE method both room-exit paths (Esc, and the door <see cref="InteriorRoom2D.ExitZone"/>)
    /// already funnel through, so this fires regardless of which one the player used. Replaces the
    /// deleted <c>InteriorStage.Exited</c>'s wiring: <c>MainUi</c> subscribes this straight onto its
    /// existing <c>OnInteriorExited</c> (re-syncs the engaged latch, fires any deferred departure
    /// focus beat) — without it, entering the room engaging <see cref="MainUi"/>'s modal latch
    /// (via <see cref="InteriorActive"/>) would have nothing to disengage it again on the way out.</summary>
    public event Action? InteriorExited;

    /// <summary>U10 (world-and-interiors plan, KTD-5): raised the instant a queued survivor
    /// group's show floor (<see cref="MinDelveShowSeconds"/>) elapses and its staggered walk-in
    /// actually begins — never at the moment <see cref="ReturnSurvivors"/> first queues it. The
    /// venue id is the SAME one <see cref="ExpeditionResult.VenueId"/> carries (KTD-4's
    /// venue-true precedent), so a subscriber can name where the party is coming FROM.
    /// <c>MainUi</c> subscribes this onto the exact deferred-focus plumbing its own departure beat
    /// (<see cref="SoundTheTick"/>/<c>_pendingMineGateFocus</c>) already established, plus the
    /// narrator toast — see that subscription's own doc for why reusing rather than duplicating
    /// the modal-deferral rule is the correct move (#335).</summary>
    public event Action<string>? PartyEmerging;

    /// <summary>U1: true while the player is inside a walkable interior room (KTD-1, island
    /// placement) rather than the bare town. Gates the mine-gate departure focus beat (<see
    /// cref="FocusOnMineGate"/>) — everything else (drawer/modal engagement, the objective chip)
    /// is unaffected: the room IS the world, not an overlay (KTD-4).</summary>
    public bool InteriorActive { get; private set; }

    /// <summary>The venue key of the currently-entered room, or null outside one (test/MainUi
    /// visibility).</summary>
    public string? InteriorVenueKey { get; private set; }

    /// <summary>Width in SCREEN pixels of any drawer/panel covering the right edge of the screen —
    /// set by <c>MainUi.UpdateEngaged</c> from <c>DrawerHost.DrawerWidth</c> while <c>Drawer.IsOpen</c>,
    /// 0 otherwise. <see cref="DrawerHost"/> is a MainUi sibling of this control, not a child of it
    /// (it slides in over the SAME full-width viewport <c>Town2D</c> renders into), so this is the
    /// only way this class can know part of its own frame is covered. Read by <see
    /// cref="FollowPlayer"/>, and only while <see cref="InteriorActive"/> — mirrors the retired
    /// <c>TopObstructionPx</c> term's exact shape (a screen-space measurement handed in from outside,
    /// converted to world px via <see cref="CanvasShrink"/>), just for the room's right edge instead
    /// of the town's top edge (P2-SCREEN-21).</summary>
    public float OpenDrawerWidthPx { get; set; }

    /// <summary>Warm constant modulate for the room's interior (U1 slice-1 answer to "the room
    /// would otherwise read purple" — <see cref="DuskModulate"/> tints the WHOLE viewport, and the
    /// room/town are never on screen at once, so overriding it while <see cref="InteriorActive"/>
    /// reads identically to a per-subtree tint would without needing a second <see
    /// cref="CanvasModulate"/> — Godot supports at most one per canvas). Flagged for the owner's
    /// eye at the U1 receipt (plan Open Question 1); U2/a later pass may make this phase-aware.</summary>
    private static readonly Color InteriorWarmTint = new(1.05f, 0.92f, 0.78f);

    private readonly Dictionary<string, InteriorRoom2D> _interiorRooms = new();

    /// <summary>The adapter <see cref="Build"/> was given. Null only before <see cref="Build"/> has
    /// run.</summary>
    public SimAdapter? Adapter { get; private set; }

    /// <summary>T8-parity no-op setter (the deleted <c>Town3D</c>'s own <c>Clock</c> doc applied
    /// verbatim here — no per-frame decoration in this slice keys off clock state).</summary>
    public PhaseClock? Clock { set { } }

    private readonly Dictionary<string, Building2D> _buildingsByKey = new();
    private readonly Dictionary<int, HeroActor2D> _heroActors = new();

    /// <summary>Actors mid-rally-dwell, each with the seconds remaining until <see cref="_Process"/>
    /// fires their <see cref="HeroActor2D.MarchOutTo"/> — see <see cref="DepartWanderingHeroes"/>'s
    /// doc for why this cascade lives HERE rather than inside <see cref="HeroActor2D"/> itself.</summary>
    private readonly List<(HeroActor2D Actor, float RemainingSeconds)> _pendingMarchOut = new();

    /// <summary>How long a party dwells at the rally point before peeling off toward the gate
    /// (<c>HeroActor3D.RallyDwellSeconds</c>, ported verbatim).</summary>
    private const float RallyDwellSeconds = 1.0f;

    /// <summary>How far apart (seconds) successive party members peel off toward the gate
    /// (<c>Town3D.FileExitStaggerSeconds</c>, ported verbatim).</summary>
    private const float FileExitStaggerSeconds = 0.35f;

    /// <summary>
    /// U10 (world-and-interiors plan, KTD-5): the minimum real seconds a survivor must have stood
    /// at <see cref="HeroActor2D.HeroTownState.Away"/> before <see cref="ReturnSurvivors"/>'s
    /// queued group may begin its emergence walk-in — the show floor that stops "why did the
    /// heroes come back to the town visually?" from recurring.
    ///
    /// <para>An unstaged (target floor 1) expedition resolves and reveals
    /// <c>PendingExpeditions</c> on the SAME <c>AdvancePhase</c> tick that ends the Expedition
    /// phase (<c>ExpeditionSystem.cs:84-106</c>) — often before the party has even finished
    /// marching to the gate the PREVIOUS tick queued. Without a floor, <see
    /// cref="ReturnSurvivors"/> firing <see cref="HeroActor2D.ReturnTo"/> in that same call reads
    /// as a teleport: the departure animation had zero seconds to register. This constant is
    /// measured against <em>each actor's own</em> accumulated Away time (<see
    /// cref="_awaySeconds"/>), not against when the tick fired — a staged (Camp) return has
    /// already accumulated far more than this by the time it resolves days later, so the floor is
    /// invisible there by construction (it can only ever hold up the fast, same-day path).</para>
    ///
    /// <para>8s: long enough that the PiP dock/Mine Watch strip the party mustered into is
    /// actually readable for a beat before they reappear, short enough it never reads as the game
    /// stalling on an empty town.</para>
    /// </summary>
    public const float MinDelveShowSeconds = 8f;

    /// <summary>How long (real seconds, accumulated delta — KTD4/KTD5, no wall-clock reads) each
    /// hero id has continuously held <see cref="HeroActor2D.HeroTownState.Away"/> — what <see
    /// cref="MinDelveShowSeconds"/> is measured against. <see cref="_Process"/> accumulates this
    /// every frame for actors currently Away and drops the entry the instant an actor leaves Away
    /// (arrival home, a forced <see cref="SnapRemainingHeroesHome"/>), so a hero's NEXT expedition
    /// later in the campaign starts this clock fresh rather than inheriting today's total.</summary>
    private readonly Dictionary<int, float> _awaySeconds = new();

    /// <summary>One <see cref="ReturnSurvivors"/> batch — one per finalized <c>ExpeditionResult</c>
    /// with survivors — awaiting its emergence beat (KTD-5's show floor). Grouped per expedition
    /// (not merged into one town-wide list) so the narrator line and staggered walk-in only ever
    /// describe ONE venue at a time (KTD-4's venue-true precedent). Deliberately NOT persisted
    /// anywhere (KTD-5: "the floor only stretches presentation inside a live session, never
    /// state") — a reload rebuilds every actor fresh via <see cref="ReconcileHeroes"/>'s ordinary
    /// Wandering default (see that method's own doc), so a hold that never resolved before a
    /// reload cannot leave anyone stuck invisible; it simply never existed for the new session.</summary>
    private sealed class PendingReturn
    {
        public required List<int> HeroIds;
        public required string VenueId;
    }

    private readonly List<PendingReturn> _pendingReturns = new();

    /// <summary>Hero ids already queued in <see cref="_pendingReturns"/> — <see
    /// cref="ReturnSurvivors"/> is re-invoked at BOTH the Expedition and ExpeditionDeep phase
    /// completions (both read the same durable <c>GameState.PendingExpeditions</c>, cleared only
    /// by the Evening reveal), so without this a survivor already queued — or already walking
    /// home — would be queued a second time by the later call.</summary>
    private readonly HashSet<int> _queuedReturnHeroIds = new();

    /// <summary>Staggered emergence walk-ins actually in flight — the return-side twin of <see
    /// cref="_pendingMarchOut"/>, firing <see cref="HeroActor2D.ReturnTo"/> (not
    /// <see cref="HeroActor2D.MarchOutTo"/>) once each entry's delay elapses. A separate queue
    /// rather than reusing <see cref="_pendingMarchOut"/> because the two run in opposite
    /// directions and a departure mid-file-out overlapping a return mid-file-in is a real
    /// (if rare) scenario this file must not conflate.</summary>
    private readonly List<(HeroActor2D Actor, float RemainingSeconds, Vector2 GateAnchor)> _pendingReturnWalk = new();

    private Building2D? _forgeBuilding;
    private Sprite2D? _forgeGlowOverlay;
    private CpuParticles2D? _forgeSparks;
    private CpuParticles2D? _forgeSteam;
    private AmbientLife2D? _ambientLife;

    /// <summary>U51 ("lantern lights"): the five resolved venue window-glow anchors, captured once
    /// by <see cref="WireAmbientLife"/> — the SAME positions <see cref="AmbientLife2D.Build"/>
    /// already receives for its own sprite-glow layer. <see cref="BuildLanternLights"/> reuses this
    /// one list rather than recomputing a second, independently-drifting copy of the same per-venue
    /// anchor math.</summary>
    private List<Vector2> _venueWindowPositions = new();

    /// <summary>U51: one real <see cref="PointLight2D"/> per <see cref="TownLayout2D.Props"/> entry
    /// whose <c>SpriteId</c> is <see cref="LanternPropSpriteId"/> — built by <see
    /// cref="BuildLanternLights"/>, energy re-driven every <see cref="_Process"/> tick by <see
    /// cref="LanternLightEnergyFor"/> (test/tuning hook: <see cref="LanternLightCount"/>).</summary>
    private readonly List<PointLight2D> _lanternPointLights = new();

    /// <summary>U51: one real <see cref="PointLight2D"/> per <see cref="_venueWindowPositions"/>
    /// entry — same recipe/cadence as <see cref="_lanternPointLights"/>, anchored to a lit venue
    /// window instead of a lamppost (test/tuning hook: <see cref="VenueWindowLightCount"/>).</summary>
    private readonly List<PointLight2D> _venueWindowLights = new();

    /// <summary>U5 (world-and-interiors plan, KTD-8): the market room's customer choreography —
    /// null only if the "market" row is ever removed from <see cref="InteriorLayout2D.Rooms"/>
    /// (defensive; every shipped build has it). Mounted directly under <see cref="YSort"/> in
    /// <see cref="BuildInteriorRooms"/> (the SAME flat, non-Y-sort-enabled wrapper role
    /// <see cref="TownsfolkRoot"/> plays), fed this tick's events every <see cref="Refresh"/> —
    /// see <see cref="MarketLife2D.QueueDay"/>'s own doc for why it must be THIS tick's events
    /// only, never the whole log.</summary>
    private MarketLife2D? _marketLife;
    /// <summary>U7 (world-and-interiors plan, KTD-3): the venue key the shared workshop shell
    /// always answers to (deliberately never renamed — <c>MainUi</c> routing, quick-travel, and
    /// the tutorial's <c>StepBuilding</c> all key off this string; only the vocabulary/dressing
    /// swap by profession).</summary>
    private const string WorkshopVenueKey = "forge";

    /// <summary>
    /// PRIMARY-FIRST profession order for the workshop's vocabulary (<see cref="WorkshopVocab"/>).
    /// Captured once in <see cref="Build"/> from <c>Adapter.CurrentState.Player.SelectedProfessions</c>
    /// — a sorted SET with no chronological memory of its own (KTD2: nothing in <c>Contracts</c>
    /// tracks "which was picked first") — and then only ever APPENDED to (see <see
    /// cref="RebuildWorkshopIfStale"/>), never recomputed from scratch, so the profession a
    /// campaign actually started with stays primary for the rest of the session even after a
    /// second one is added mid-run.
    ///
    /// <para>A fresh campaign's <see cref="Build"/> call always sees exactly one selected
    /// profession (the pick <c>NewGameSelect</c> made), so this is exact in the common case. A
    /// RESUMED save that already held two professions before this <see cref="Town2D"/> instance
    /// ever existed has no historical order to recover — see <see
    /// cref="ResolveInitialWorkshopOrder"/>'s own doc for that fallback.</para>
    /// </summary>
    private IReadOnlyList<string> _workshopProfessionOrder = Array.Empty<string>();

    /// <summary>The exact profession set the currently-mounted workshop room/building dressing
    /// reflects — compared against the live sim state in <see cref="RebuildWorkshopIfStale"/> so a
    /// profession added mid-run rebuilds the room on the player's NEXT entry, per this unit's own
    /// "rooms are built once at startup" structural fix.</summary>
    private ImmutableSortedSet<string> _workshopBuiltFor = ImmutableSortedSet<string>.Empty;

    /// <summary>U35 (R26): whether the currently-mounted workshop room includes Bryn's station —
    /// mirrors <see cref="_workshopBuiltFor"/>'s own "what the last (re)build actually reflects"
    /// role, compared against <see cref="MentorVisibleToday"/> so a graduation (or her one return)
    /// that lands while the player is NOT re-entering the workshop still gets picked up the next
    /// time they do (<see cref="RebuildWorkshopIfStale"/>), or immediately via <see
    /// cref="RefreshMentorPresence"/> for the one case that predates any entry at all (a resumed,
    /// already-graduated save — <see cref="Tutorial"/> is still null when <see cref="Build"/> first
    /// mounts every room).</summary>
    private bool _workshopMentorVisible = true;

    /// <summary>U37 (§11, R25/R27): the tile the currently-mounted workshop room's Bryn station
    /// actually carries — the same "what the last (re)build reflects" cache <see
    /// cref="_workshopMentorVisible"/> keeps, compared against <see cref="MentorTileToday"/> by
    /// <see cref="RebuildWorkshopIfStale"/> so a phase change (or a loss) that lands between visits
    /// is picked up the next time the player walks back in — she moves between entries, never
    /// mid-visit, the identical timing <see cref="_workshopMentorVisible"/>'s own graduation check
    /// already lives with.</summary>
    private Vector2I _workshopMentorTile = new(12, 4);

    /// <summary>U35 (R26): the shared <see cref="TutorialFlow"/> instance — the identical
    /// "set by MainUi after construction, null-tolerant" contract <see
    /// cref="GodotClient.Panels.LegendsWall.Tutorial"/> already carries. Read only by <see
    /// cref="MentorVisibleToday"/> to decide whether Bryn's station belongs in the workshop right
    /// now. Unset (or <see cref="Adapter"/> still unbound) defaults to present — every headless
    /// caller that predates R26 and never wires either keeps today's unconditional behavior.</summary>
    public TutorialFlow? Tutorial { get; set; }

    /// <summary>The workshop's current player-facing nametag (<see cref="WorkshopVocab.NametagFor"/>
    /// over <see cref="_workshopProfessionOrder"/>) — read by <c>MainUi</c> for the drawer title and
    /// pushed into <c>TutorialFlow</c> so neither surface ever derives it independently (the
    /// vocabulary-seam risk #339 already fixed once).</summary>
    public string WorkshopNametag => WorkshopVocab.NametagFor(_workshopProfessionOrder);

    /// <summary>The workshop's current tutorial station noun ("anvil"/"cauldron"/...) — same
    /// single-source rule as <see cref="WorkshopNametag"/>.</summary>
    public string WorkshopStationNoun => WorkshopVocab.StationNounFor(_workshopProfessionOrder);

    /// <summary>U2 (tutorial-revamp plan, §11.13): the workshop's current materials-station id
    /// (the tutorial's Station-anchor target for BuyMaterial) — same single-source rule as
    /// <see cref="WorkshopNametag"/>, just returning a lookup id instead of display text.</summary>
    public string WorkshopMaterialsStationId => WorkshopVocab.MaterialsStationIdFor(_workshopProfessionOrder);

    /// <summary>U2: the workshop's current crafting-station id (Craft's own Station target).</summary>
    public string WorkshopCraftStationId => WorkshopVocab.CraftStationIdFor(_workshopProfessionOrder);

    /// <summary>U6 (world-and-interiors plan): every spawned villager, so <see cref="_Process"/>
    /// can feed each one the current <see cref="DayPhase"/> (mirrors <see
    /// cref="_ambientLife"/>'s own <c>SetPhase</c> cadence) — kept alongside <see
    /// cref="TownsfolkRoot"/> rather than re-querying its children every frame.</summary>
    private readonly List<TownsfolkNpc2D> _townsfolk = new();

    /// <summary>U-VISFIX2: each live nameplate's ORIGINAL local position (<see
    /// cref="Building2D.BuildLabel"/>'s own fixed formula), captured the first frame <see
    /// cref="DeclutterNameplates"/> sees that label. Never re-derived from the label's own current
    /// <see cref="Label.Position"/> — that position is the one thing this system itself mutates
    /// every frame, so treating it as the "base" would let last frame's stagger become this
    /// frame's new starting point and ratchet a crowded label upward forever instead of
    /// settling.</summary>
    private readonly Dictionary<Label, Vector2> _nameplateBasePositions = new();

    /// <summary>U-T3-8 (register #150): every venue's own door anchor, resolved once <see
    /// cref="BuildBuildings"/> has run — the SAME pool <see cref="BuildTownsfolk"/> already builds
    /// its errand rotation from (that local var is replaced by this field so heroes and townsfolk
    /// share one resolution, never two independently-computed copies of the same doors). Fed to
    /// every <see cref="HeroActor2D"/> via <see cref="HeroActor2D.SetErrandTargets"/> so a wandering
    /// hero has a real destination to walk to instead of the frozen-below-threshold lissajous drift
    /// alone (see that type's own class doc for the root cause).
    ///
    /// <para><b>U-T3-3 (register #163, occupancy): also carries <see
    /// cref="TownLayout2D.TownsfolkHomeTiles"/>'s four far-corner tiles</b>, alongside the five venue
    /// doors above. #545's re-lay grew the grid 40×28 → 64×44 (2.51×) without growing the cast, and
    /// every existing errand destination (the five venues) sits inside the SAME central cluster
    /// (roughly tiles X18-46, Y8-40) — a bigger room with the same handful of people still confined
    /// to a third of it reads emptier, not fuller. The four townsfolk-home corners are the one place
    /// in the whole grid already proven collision-clear at the far edges (<c>TownPlacementTests</c>'
    /// own empty exception sets already cover them) — reusing them as errand destinations, rather
    /// than placing anything new, sends BOTH castes of wandering actor out toward all four corners on
    /// the existing rotation, no new props, no relocated homes, no changed wander bands (the three
    /// things §11.14.5 explicitly rules out touching). See <see cref="BuildTownsfolk"/>'s own doc for
    /// why a townsfolk actor's OWN home is filtered out of the list it personally receives — heroes
    /// have no such collision (<see cref="TownLayout2D.HeroHomeTiles"/> is a disjoint table) and get
    /// the full nine-entry pool unfiltered.</para>
    /// </summary>
    private List<Vector2> _errandTargets = new();

    /// <summary>P2-LONG-19: the rival smith's fixed identity — MAKERS-MARK.md's own line, "the shop
    /// the town would have if your hands didn't matter." A name and a nameplate like every other
    /// townsfolk actor, but this one never rotates through <see cref="TownsfolkNpc2D.FlavorNames"/>.</summary>
    private const string RivalName = "Corren";

    /// <summary>P2-LONG-19: the rival's standing line — competent, fair, unremarkable, and that IS
    /// the point (MAKERS-MARK.md §11, quoted verbatim). Shown until the first qualifying death
    /// replaces it with the absence line (see <see cref="RefreshRivalAbsenceLine"/>): his identity,
    /// not a UI label.</summary>
    private const string RivalTagline =
        "Sells a fair sword at a fair price. Nobody has ever crossed the square to thank him for one.";

    /// <summary>P2-LONG-19: the rival's spawn index — fixed and out-of-band from every real
    /// villager index (0..<see cref="TownsfolkHomeTileCount"/>-1), so his idle wander-drift phase
    /// never coincides with a real villager's.</summary>
    private const int RivalNpcIndex = 97;

    /// <summary>P2-LONG-19: the rival smith — present once <see cref="Build"/> has run. Never part
    /// of <see cref="TownsfolkRoot"/>'s generic cosmetic pool (so <see cref="TownsfolkCount"/>'s
    /// exact-count contract for the anonymous villagers stays untouched); added directly to
    /// <see cref="YSort"/>, the same flat placement <see cref="Player"/> itself uses. Null only if
    /// the market venue was ever renamed out from under <see cref="BuildRivalSmith"/> (defensive,
    /// mirrors <see cref="WireTavernLife"/>'s own guard).</summary>
    public TownsfolkNpc2D? RivalSmith { get; private set; }

    /// <summary>P2-LONG-19: hero ids the rival has already spoken his one absence line for — the
    /// accumulated "already spoken" set <c>GameSim.Drama.RivalAbsenceQuery.PendingAbsenceLines</c>
    /// threads through every call (its own "never a counter" contract). Presentation-only state:
    /// never fed back into the sim, never affects determinism (KTD2).</summary>
    private ImmutableHashSet<int> _rivalNarratedHeroIds = ImmutableHashSet<int>.Empty;

    /// <summary>P2-LONG-19: last observed <see cref="GameState.EventLog"/> count — gates <see
    /// cref="RefreshRivalAbsenceLine"/> to re-scan the log only when something new actually landed,
    /// never on an idle frame.</summary>
    private int _rivalLastEventLogCount = -1;

    /// <summary>P2-LONG-17: the guild assessor's fixed identity — the name behind the number the
    /// Guild Assessment chip used to be (see MainUi.RefreshStatus's own doc for the chip's
    /// removal). A name and a nameplate like every other townsfolk actor, never rotated through
    /// <see cref="TownsfolkNpc2D.FlavorNames"/>.</summary>
    private const string AssessorName = "Voss";

    /// <summary>P2-LONG-17: the assessor's spawn index — fixed and out-of-band from both the
    /// generic villager pool and <see cref="RivalNpcIndex"/>, so his idle wander-drift phase never
    /// coincides with either.</summary>
    private const int AssessorNpcIndex = 96;

    /// <summary>P2-LONG-17: the guild assessor — present once <see cref="Build"/> has run. Never
    /// part of <see cref="TownsfolkRoot"/>'s generic cosmetic pool, same reasoning as <see
    /// cref="RivalSmith"/>. Null only if the noticeboard venue was ever renamed out from under
    /// <see cref="BuildAssessor"/> (defensive, mirrors <see cref="BuildRivalSmith"/>'s own
    /// guard).</summary>
    public TownsfolkNpc2D? Assessor { get; private set; }

    /// <summary>P2-LONG-17: the last <see cref="GuildAssessmentState"/> reading the assessor's
    /// caption was set from — unlike the rival's once-per-death absence line, the Guild
    /// Assessment's own heartbeat moves every Morning, so this gates <see
    /// cref="RefreshAssessorLine"/> to only re-set the caption Text when the recorded numbers
    /// actually changed, never on an idle frame.</summary>
    private (int DaysUntilAssessment, int DuesGold, int MissedAssessments) _assessorLastSeen = (-1, -1, -1);

    /// <summary>P2-MEMORY-22 ("the east field remembers", link 5): the standing memorial in the
    /// town's open east field — present once <see cref="Build"/> has run. Test/inspection surface
    /// (mirrors <see cref="Assessor"/>): a live campaign always has one, this is only ever null
    /// before <see cref="Build"/> runs.</summary>
    public Building2D? MemorialWall { get; private set; }

    /// <summary>P2-MEMORY-22: one lantern <see cref="Sprite2D"/> per fallen hero currently mounted
    /// on <see cref="MemorialWall"/> — rebuilt whole by <see cref="RefreshMemorialWallLanterns"/>
    /// whenever the sim's own fallen-hero count changes. Test/inspection surface via <see
    /// cref="MemorialLanternCount"/>.</summary>
    private readonly List<Sprite2D> _memorialLanterns = new();

    /// <summary>P2-MEMORY-22: how many lanterns <see cref="MemorialWall"/> currently carries — the
    /// sim's own <see cref="DramaState.Memorials"/> count as of the last <see
    /// cref="RefreshMemorialWallLanterns"/> call (LAW 4: shown, never derived or estimated).</summary>
    public int MemorialLanternCount => _memorialLanterns.Count;

    /// <summary>P2-MEMORY-22: the fallen-hero count <see cref="_memorialLanterns"/> was last built
    /// against — -1 (never a real count) forces <see cref="BuildMemorialWall"/>'s own initial call
    /// to build even a zero-lantern row, same "force the first paint" idiom as <see
    /// cref="_assessorLastSeen"/>'s sentinel tuple above.</summary>
    private int _memorialLanternsBuiltFor = -1;

    /// <summary>U6: patron seating inside the tavern room — null only if the tavern has no
    /// <see cref="InteriorLayout2D"/> row (defensive; every real build has one) or its "Patron
    /// Table" stations were renamed out from under <see cref="WireTavernLife"/>.</summary>
    private TavernLife2D? _tavernLife;

    /// <summary>Gap #4 fix ("day/night is a lie"): eases <see cref="DuskModulate"/>'s tint toward
    /// whatever <see cref="Adapter"/>'s current <see cref="DayPhase"/> calls for, every frame (see
    /// <see cref="_Process"/>) — seeded in <see cref="Build"/> at the campaign's actual starting
    /// phase tint so there is no snap-then-ease on the very first frame.</summary>
    private DayPhaseTint? _dayTint;

    private const float ForgeGlowMaxAlpha = 0.85f;

    private static GradientTexture2D? _glowTextureCache;

    /// <summary>
    /// Builds the whole town: ground tiles, buildings (from <see cref="TownLayout2D"/>), the
    /// player (spawned at the forge's door), heroes (<see cref="ReconcileHeroes"/>), and forge FX
    /// hookup. Mirrors <c>Town3D.Build</c>'s one-shot-per-instance contract.
    /// </summary>
    public void Build(SimAdapter adapter)
    {
        Adapter = adapter;
        TownInput.RegisterActions();

        // U7 (world-and-interiors plan): capture the workshop's primary-first profession order
        // ONCE, before BuildBuildings/BuildInteriorRooms read it (see _workshopProfessionOrder's
        // own doc for why this must never be recomputed from scratch later).
        var startingProfessions = adapter.CurrentState.Player.SelectedProfessions;
        _workshopProfessionOrder = ResolveInitialWorkshopOrder(startingProfessions);
        _workshopBuiltFor = startingProfessions;
        // U35 (R26): Tutorial is not wired yet at this point (MainUi constructs it after Town.Build
        // — see Tutorial's own doc), so this reads the null-tolerant default (present). A resumed,
        // already-graduated save is corrected by MainUi's own RefreshMentorPresence() call right
        // after it wires Tutorial in.
        _workshopMentorVisible = MentorVisibleToday();
        // U37 (§11, R25/R27): seeded from the CURRENT phase so a resumed save that loads mid-raid
        // (or on a loss evening) mounts her at the correct tile on the very first build, not just
        // after the next phase completion picks it up.
        _workshopMentorTile = MentorTileToday();

        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        ViewportContainer = new SubViewportContainer
        {
            Name = "ViewportContainer",
            Stretch = true,
            // The load-bearing half of Stretch. Stretch=true means the CONTAINER owns the child
            // viewport's size — it overwrites WorldViewport.Size with (container size /
            // StretchShrink) every layout pass. StretchShrink defaults to 1, so the world was being
            // rendered at the full window resolution and then drawn 1:1: the entire "render a
            // 640x360 pixel-art canvas and upscale it" plan was silently dead, and every number
            // downstream of it (camera zoom, the Limit rect, TownLayout2D's "width deliberately
            // equals the 640px viewport so no horizontal pan is needed") had been reasoned against
            // a canvas that does not exist at runtime. That is why the town sat in the corner of a
            // sea of grass at half the intended magnification.
            //
            // 3 gives a 384x216 canvas upscaled 3x into a 1152x648 window: a real low-res canvas,
            // integer-upscaled, crisp under Nearest, showing 24x13.5 tiles of town. Tuned against a
            // screenshot — 2 (576x324) framed the town too wide to read as a place you stand in,
            // and combining 2 with the camera's old 2x zoom pushed in so far that buildings ran off
            // the top of the screen. This is the ONLY magnification dial now: CameraZoom is 1.
            StretchShrink = CanvasShrink, // recomputed for the real window size just below
            TextureFilter = TextureFilterEnum.Nearest,
        };
        ViewportContainer.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(ViewportContainer);

        WorldViewport = new SubViewport
        {
            Name = "Viewport",
            Size = new Vector2I(ViewportWidth, ViewportHeight),
            // false is the idiomatic value for a container-wrapped SubViewport: let the parent
            // SubViewportContainer translate a click into viewport space and forward it, which is
            // what PhysicsObjectPicking below needs to pick anything.
            //
            // CORRECTION (2026-07-30). This comment used to declare the false "load-bearing" and
            // blame HandleInputLocally=true for the 2026-07-29 playtest finding that no building
            // could be clicked. That causal story is NOT TRUE, and it was never tested — it was
            // reasoned from the docs and then written down as fact. RealClickReachesBuildingTests
            // now pushes a real click at a real screen position through this whole chain, and it
            // passes with this flag set EITHER way. So whatever actually broke clicking that day,
            // it was not this line.
            //
            // Left as false regardless (it is correct for this node layout), but the claim is gone.
            // The guarantee now comes from a test that can fail, not from a confident comment —
            // which is the same lesson as Building2D.RaisePick(): the old coverage entered buildings
            // through a seam that skipped viewport input entirely, so it proved the routing worked
            // while the only path a player has was dead.
            HandleInputLocally = false,
            PhysicsObjectPicking = true,
            Snap2DTransformsToPixel = true,
            Snap2DVerticesToPixel = true,
            CanvasItemDefaultTextureFilter = Viewport.DefaultCanvasItemTextureFilter.Nearest,
        };
        ViewportContainer.AddChild(WorldViewport);
        ApplyCanvasShrink();
        Resized += ApplyCanvasShrink; // a resized window must re-derive, or the framing drifts again

        World = new Node2D { Name = "World" };
        WorldViewport.AddChild(World);

        Ground = BuildGround();
        World.AddChild(Ground);

        YSort = new Node2D { Name = "YSort", YSortEnabled = true };
        World.AddChild(YSort);

        BuildingsRoot = new Node2D { Name = "Buildings" };
        YSort.AddChild(BuildingsRoot);
        BuildBuildings();

        // U-T3-8: every venue's own door anchor, in TownLayout2D.Venues' fixed array order (a
        // stable, deterministic sequence — a Dictionary's enumeration order is an implementation
        // detail, this array's is not) — the pool an errand's id-seeded rotation picks from. Resolved
        // once, right after the buildings that own these doors exist, and shared by BuildTownsfolk
        // (below) and ReconcileHeroes (which needs it live for any hero recruited mid-campaign).
        //
        // U-T3-3: appends the four townsfolk-home corners (see _errandTargets' own doc for why) —
        // still resolved once, still deterministic, still in a fixed array order (TownsfolkHomeTiles
        // itself, not a Dictionary).
        _errandTargets = TownLayout2D.Venues
            .Select(v => _buildingsByKey[v.Key].DoorAnchorGlobal)
            .Concat(TownLayout2D.TownsfolkHomeTiles.Select(TownLayout2D.TileToWorld))
            .ToList();

        BuildProps();
        BuildInteriorRooms(); // U1: island rooms exist off-frame from the start, same as the town

        Player = new PlayerController2D { Name = "Player" };
        YSort.AddChild(Player);
        var forgeDoor = FindBuilding("forge").DoorAnchorGlobal;
        Player.SpawnAt(forgeDoor);

        HeroesRoot = new Node2D { Name = "Heroes" };
        YSort.AddChild(HeroesRoot);

        TownsfolkRoot = new Node2D { Name = "Townsfolk" };
        YSort.AddChild(TownsfolkRoot);
        BuildTownsfolk();
        BuildRivalSmith(); // P2-LONG-19: the counterfactual made visible — outside BuildTownsfolk's
                           // generic cosmetic pool so TownsfolkCount's exact-count contract holds
        BuildAssessor(); // P2-LONG-17: the Guild Assessment's own face — same "outside the generic
                          // pool" reasoning as the rival smith above, same reason
        BuildMemorialWall(); // P2-MEMORY-22: the east field's own standing memorial — link 5
        WireTavernLife(); // U6: needs BuildInteriorRooms' tavern row + stations, already built above

        Fx = new Node2D { Name = "Fx" };
        World.AddChild(Fx);

        // Gap #4 fix: seed the modulate (and the eased driver) at the CURRENT phase's own tint —
        // a campaign resumed mid-Evening starts already purple-dusk, not snapping from some
        // unrelated default.
        var startingTint = DayPhaseTint.TintFor(adapter.CurrentState.Phase);
        DuskModulate = new CanvasModulate { Name = "DuskModulate", Color = startingTint };
        World.AddChild(DuskModulate);
        _dayTint = new DayPhaseTint(startingTint);

        // Whatever the camera does not cover (an interior room is smaller than the window at
        // integer zoom) shows the clear colour. The engine default is mid-grey, which read as an
        // unfinished void around every room; the theme's own void colour reads as shadow.
        RenderingServer.SetDefaultClearColor(GodotClient.Ui.GameTheme.VoidColor);
        Cam = new Camera2D
        {
            Name = "Cam",
            Zoom = new Vector2(CameraZoom, CameraZoom), // INTEGER zoom only — never fractional (pixel shimmer)
            PositionSmoothingEnabled = true,
            PositionSmoothingSpeed = 8f,
            LimitLeft = 0,
            LimitTop = 0,
            LimitRight = TownLayout2D.GridWidth * TileSize,
            LimitBottom = TownLayout2D.GridHeight * TileSize,
        };
        World.AddChild(Cam);
        Cam.MakeCurrent();
        Cam.GlobalPosition = forgeDoor;
        Cam.ResetSmoothing();

        WorldInputNode = new WorldInput2D { Name = "WorldInput2D" };
        World.AddChild(WorldInputNode);
        WorldInputNode.Configure(Player, _buildingsByKey.Values.ToList());
        WorldInputNode.NoTargetInteract += msg => NoTargetInteract?.Invoke(msg);

        WireForgeFx();
        WireAmbientLife();
        BuildLanternLights();

        // T8-parity: populate Heroes from the adapter's initial state now; Refresh() re-runs this
        // every tick once MainUi wires it up (U2).
        Bind(adapter);
        RefreshTavernLife(); // U6: seat present heroes immediately — don't wait for the first tick's Refresh()
    }

    /// <summary>T8-parity drop-in for the old <c>Bind(SimAdapter)</c> call site (see
    /// <c>Town3D.Bind</c>'s own doc — <see cref="Build"/> already assigned <see cref="Adapter"/>
    /// and reconciled once, so this is a harmless re-assignment either way).</summary>
    public void Bind(SimAdapter adapter)
    {
        Adapter = adapter;
        ReconcileHeroes();
    }

    /// <summary>T8-parity drop-in for <c>Refresh()</c> — called every tick the world is visible.
    /// U5: also feeds <see cref="_marketLife"/> this tick's events — the SAME
    /// <c>Adapter.CurrentState</c>/<c>Adapter.LastEvents</c> pair <c>MainUi</c> already hands
    /// <c>Watch</c>/<c>Pip</c> every tick (see <c>MainUi.RefreshAll</c>), so a shop event can never
    /// disagree between what the HUD reports and what the market room stages. Harmless on every
    /// non-shop tick — <see cref="MarketLife2D.QueueDay"/> just stages nothing when the batch has
    /// no matching event. U6: also reseats tavern patrons off the same reconciled hero states (see
    /// <see cref="RefreshTavernLife"/> — hero presence only changes on a tick, not every render
    /// frame).</summary>
    public void Refresh()
    {
        ReconcileHeroes();
        if (Adapter is not null)
        {
            _marketLife?.QueueDay(Adapter.CurrentState, Adapter.LastEvents);
        }

        RefreshTavernLife();
    }

    /// <summary>Gates BOTH proximity/interact (<see cref="WorldInputNode"/>) and the player's own
    /// WASD/seek (<see cref="PlayerController2D.SetInputEnabled"/>) — <see
    /// cref="PlayerController2D"/> deliberately adds the latter beyond Town3D's own
    /// <c>SetWorldInputEnabled</c> (which never gated <c>PlayerController</c> movement), per its own
    /// doc comment ("matching the 3D town's veil-guard convention" — this is the 2D town actually
    /// keeping that promise).</summary>
    public void SetWorldInputEnabled(bool enabled)
    {
        WorldInputNode.Enabled = enabled;
        Player.SetInputEnabled(enabled);
    }

    /// <summary>Brightens a dedicated glow overlay near the forge (NEVER the building's own <see
    /// cref="Building2D.Sprite"/> modulate — that's <see cref="Building2D.SetHighlighted"/>'s
    /// property alone; fighting over the same <see cref="CanvasItem.Modulate"/> would be the exact
    /// "two states, one property" bug <c>Town3D</c>'s own forge-station doc warns against) in step
    /// with the live Smelt heat gauge (0-1000 permille). No-op if the station was never wired.</summary>
    public void ForgeGlow(int heatPermille)
    {
        if (_forgeGlowOverlay is null)
        {
            return;
        }

        var t = Mathf.Clamp(heatPermille / 1000f, 0f, 1f);
        var color = _forgeGlowOverlay.Modulate;
        color.A = Mathf.Lerp(0f, ForgeGlowMaxAlpha, t);
        _forgeGlowOverlay.Modulate = color;
    }

    /// <summary>Resets the glow overlay to fully transparent — called the instant the Smelt stage
    /// ends/cancels so a half-finished smelt never leaves the forge stuck glowing.</summary>
    public void ForgeGlowReset()
    {
        if (_forgeGlowOverlay is null)
        {
            return;
        }

        var color = _forgeGlowOverlay.Modulate;
        color.A = 0f;
        _forgeGlowOverlay.Modulate = color;
    }

    /// <summary>A one-shot spark burst at the forge — the on-beat forge-hit cue.</summary>
    public void ForgeSparkBurst()
    {
        if (_forgeSparks is null)
        {
            return;
        }

        _forgeSparks.Restart();
        _forgeSparks.Emitting = true;
    }

    /// <summary>A one-shot steam plume at the forge — the quench-lock cue.</summary>
    public void ForgeSteamPlume()
    {
        if (_forgeSteam is null)
        {
            return;
        }

        _forgeSteam.Restart();
        _forgeSteam.Emitting = true;
    }

    /// <summary>Look up a placed venue by <see cref="Building2D.Key"/> (e.g. "forge") — throws if
    /// <see cref="Build"/> hasn't run or the key is unknown (every real caller expects the full
    /// layout to already exist, mirrors <c>Town3D.FindBuilding</c>).</summary>
    public Building2D FindBuilding(string key) =>
        _buildingsByKey.TryGetValue(key, out var building)
            ? building
            : throw new InvalidOperationException($"No building named '{key}' in Town2D.");

    /// <summary>Look up a built interior room by venue key (test/inspection surface, mirrors <see
    /// cref="FindBuilding"/>'s own contract) — throws if <see cref="Build"/> hasn't run or the
    /// venue has no <see cref="InteriorLayout2D"/> row.</summary>
    public InteriorRoom2D FindInteriorRoom(string venueKey) =>
        _interiorRooms.TryGetValue(venueKey, out var room)
            ? room
            : throw new InvalidOperationException($"No interior room for venue '{venueKey}' in Town2D.");

    /// <summary>U2 (tutorial-revamp plan, §11.13): look up a mounted station inside <paramref
    /// name="venueKey"/>'s interior room by its own stable <see
    /// cref="InteriorLayout2D.StationSpec.Id"/> — the Station-anchor twin of <see
    /// cref="FindBuilding"/>/<see cref="FindInteriorRoom"/> (same throw-on-unknown contract: every
    /// real caller, including <see cref="TutorialOverlay"/>, expects the room and its stations to
    /// already exist). A station IS a <see cref="Building2D"/> (<see cref="InteriorRoom2D.Stations"/>),
    /// so the SAME <see cref="Building2D.SetTutorialPulsing"/>/<see cref="Building2D.TickTutorialPulse"/>
    /// mechanism the Building anchor already uses works here unchanged.</summary>
    public Building2D FindStation(string venueKey, string stationId) =>
        FindInteriorRoom(venueKey).Stations.FirstOrDefault(s => s.Key == stationId)
        ?? throw new InvalidOperationException($"No station '{stationId}' in venue '{venueKey}' room.");

    /// <summary>
    /// U15 (§11.14.14): the visible world canvas's own rect, in SCREEN space (the same coordinate
    /// system <see cref="Control.GetGlobalRect"/> reports for any other control in this game's ONE
    /// top-level viewport — <see cref="GodotClient.Ui.TutorialOverlay"/> lives there too). This is
    /// <see cref="ViewportContainer"/>'s own global rect: <c>Stretch=true</c> (see <see
    /// cref="Build"/>) means the container draws <see cref="WorldViewport"/>'s rendered image to
    /// fill exactly this rect, so it IS "what part of the screen shows the world" regardless of
    /// where this whole control sits inside <c>MainUi</c>'s layout (below the header, above the
    /// ticker).
    /// </summary>
    public Rect2 ViewportScreenRect => ViewportContainer.GetGlobalRect();

    /// <summary>
    /// U15: projects a WORLD position (e.g. <see cref="Building2D.GlobalPosition"/>) to SCREEN
    /// space — <see cref="TutorialOverlay"/>'s off-camera marker needs this to decide "is the
    /// anchor's target on screen right now, and if not, which way is it".
    ///
    /// <para>Two links, both already proven elsewhere in this codebase (<see
    /// cref="RealClickReachesBuildingTests"/> drives the SAME chain in reverse, screen→world, to
    /// prove clicking works): <see cref="WorldViewport"/>'s own <see
    /// cref="Viewport.GetCanvasTransform"/> — which bakes in wherever <see cref="Cam"/> currently
    /// sits/is zoomed — maps world space to the SubViewport's OWN internal pixel space; multiplying
    /// by <see cref="CanvasShrink"/> undoes the container's <c>StretchShrink</c> downscale back up to
    /// real screen pixels; adding <see cref="ViewportScreenRect"/>'s own top-left accounts for
    /// wherever the container itself sits inside the outer window (never (0,0) in the real game —
    /// the header claims a row above it).</para>
    /// </summary>
    public Vector2 WorldToScreen(Vector2 worldPos) =>
        ViewportScreenRect.Position + (WorldViewport.GetCanvasTransform() * worldPos) * CanvasShrink;

    /// <summary>
    /// U15 (§11.14.14): while <paramref name="live"/> (a Building/Station-kind tutorial anchor is
    /// the currently active one — see <see cref="TutorialOverlay.RefreshAnchor"/>'s call site),
    /// dampens every OTHER station's ambient <see cref="Building2D.Tell"/> glow (see <see
    /// cref="Building2D.SetTellDamped"/>) so it never competes with the anchor's own pulse in the
    /// SAME warm-gold hue family — three such languages already coexist in this town (<see
    /// cref="Building2D"/>'s own class doc), and hue alone was never enough to tell them apart.
    /// <paramref name="except"/> (the pulsing station itself, when the anchor names one) is left
    /// undamped; passing <paramref name="live"/> false restores every station's Tell to its
    /// ordinary brightness regardless of <paramref name="except"/>.
    ///
    /// <para>Iterates every room's stations, not just whichever one is currently entered — rooms
    /// are cheap to touch even off-frame (KTD-1's own "islands exist off-camera from the start"),
    /// and this keeps the state correct the instant the player walks into a DIFFERENT room than
    /// whichever one was live when the anchor last changed, with no extra bookkeeping needed here.
    /// </para>
    /// </summary>
    public void SetWorldAnchorTellDamping(bool live, Building2D? except)
    {
        foreach (var room in _interiorRooms.Values)
        {
            foreach (var station in room.Stations)
            {
                station.SetTellDamped(live && !ReferenceEquals(station, except));
            }
        }
    }

    /// <summary>U6: test/inspection surface for the tavern's patron seating — null only if <see
    /// cref="WireTavernLife"/> found no tavern row/table stations (never expected on a real
    /// build).</summary>
    public TavernLife2D? TavernLife => _tavernLife;

    /// <summary>U6: test/inspection surface for the live villager list <see cref="_Process"/>
    /// feeds phase updates to (mirrors <see cref="FirstHeroActor"/>'s shape).</summary>
    public IReadOnlyList<TownsfolkNpc2D> Townsfolk => _townsfolk;

    /// <summary>U-T3-8: test/inspection surface for the live hero-actor list <see cref="_Process"/>
    /// feeds phase updates to — mirrors <see cref="Townsfolk"/>'s exact shape, so a wiring test can
    /// drive every hero's own errand walk directly (see <c>TownLifeTests</c>' townsfolk precedent)
    /// without an engine-tick cascade.</summary>
    public IReadOnlyList<HeroActor2D> HeroActors => _heroActors.Values.OrderBy(a => a.HeroIdValue).ToList();

    /// <summary>U-T3-3: test/inspection surface for the shared errand-destination pool (see
    /// <see cref="_errandTargets"/>'s own doc) — lets a test prove the pool's real membership
    /// (five venue doors + four townsfolk-home corners) without reconstructing it by hand.</summary>
    public IReadOnlyList<Vector2> ErrandTargets => _errandTargets;

    /// <summary>
    /// U1 (KTD-1, island placement): teleports the player into <paramref name="venueKey"/>'s
    /// walkable interior room and clamps the camera to it — no town hide/show, no reparenting, no
    /// new SubViewport; the town keeps existing off-frame exactly as it does off-camera today.
    /// No-op if already inside a room, or if <paramref name="venueKey"/> has no <see
    /// cref="InteriorLayout2D"/> row (<c>MainUi.OnTownBuildingClicked</c> checks that table before
    /// calling this, so the second case is defensive only, mirroring <see cref="FindBuilding"/>'s
    /// throw-on-unknown-key contract would be too strict here — a stale/legacy building key with no
    /// room row must fall through to the drawer, not throw).
    /// </summary>
    public void EnterInterior(string venueKey)
    {
        if (InteriorActive)
        {
            return;
        }

        // U7 (world-and-interiors plan): a profession picked mid-run rebuilds the workshop room on
        // the player's NEXT entry (rooms are built once at startup — see RebuildWorkshopIfStale's
        // own doc) — checked before the room lookup below so a stale dictionary entry is never
        // teleported into.
        if (venueKey == WorkshopVenueKey)
        {
            RebuildWorkshopIfStale();
        }

        if (!_interiorRooms.TryGetValue(venueKey, out var room))
        {
            return;
        }

        InteriorActive = true;
        InteriorVenueKey = venueKey;

        Player.SpawnAt(room.DoorAnchorGlobal);
        ApplyCanvasShrink(); // the room's own shrink, so it fills the window (InteriorShrinkFor)

        Cam.LimitLeft = (int)room.RoomRect.Position.X;
        Cam.LimitTop = (int)room.RoomRect.Position.Y;
        Cam.LimitRight = (int)(room.RoomRect.Position.X + room.RoomRect.Size.X);
        Cam.LimitBottom = (int)(room.RoomRect.Position.Y + room.RoomRect.Size.Y);
        Cam.GlobalPosition = room.DoorAnchorGlobal;
        Cam.ResetSmoothing(); // avoid a long glide-in from wherever the camera sat in town (mirrors Build()'s own post-snap ResetSmoothing)

        WorldInputNode.Configure(Player, room.Stations, labelsOnlyWhenNear: true); // re-point interact/highlight scanning at the room's stations
    }

    /// <summary>
    /// Reverses <see cref="EnterInterior"/>: teleports the player back to <see
    /// cref="InteriorVenueKey"/>'s building door anchor, unclamps the camera to the town's own
    /// bounds, and re-points <see cref="WorldInputNode"/> at the town's buildings. No-op outside a
    /// room (double-Esc / walking back over the exit zone twice is safe).
    /// </summary>
    public void ExitInterior()
    {
        if (!InteriorActive)
        {
            return;
        }

        var doorAnchor = FindBuilding(InteriorVenueKey!).DoorAnchorGlobal;
        InteriorActive = false;
        InteriorVenueKey = null;

        Player.SpawnAt(doorAnchor);
        ApplyCanvasShrink(); // back to the town's shrink

        Cam.LimitLeft = 0;
        Cam.LimitTop = 0;
        Cam.LimitRight = TownLayout2D.GridWidth * TileSize;
        Cam.LimitBottom = TownLayout2D.GridHeight * TileSize;
        Cam.GlobalPosition = doorAnchor;
        Cam.ResetSmoothing();

        WorldInputNode.Configure(Player, _buildingsByKey.Values.ToList());
        InteriorExited?.Invoke();
    }

    /// <summary>Live hero-actor count (test/inspection surface).</summary>
    public int HeroActorCount() => _heroActors.Count;

    /// <summary>Live cosmetic-villager count (test/inspection surface) — mirrors <see
    /// cref="HeroActorCount"/>'s shape for <see cref="TownsfolkNpc2D"/>.</summary>
    public int TownsfolkCount() => TownsfolkRoot.GetChildCount();

    /// <summary>Test/inspection surface: the market room's live customer choreography, or null
    /// before <see cref="Build"/> has run (mirrors <see cref="FindInteriorRoom"/>'s own
    /// null-before-Build contract).</summary>
    public MarketLife2D? MarketLife => _marketLife;

    /// <summary>The lowest-HeroId live actor (test/inspection surface) — deterministic even though
    /// dictionary enumeration order is an implementation detail. Throws if <see
    /// cref="ReconcileHeroes"/> has never produced any actor.</summary>
    public HeroActor2D FirstHeroActor() => _heroActors.Values.OrderBy(a => a.HeroIdValue).First();

    /// <summary>The live actor for a specific hero id (test/inspection surface), or null if that
    /// hero has no actor (never alive-and-present, or freed on death/roster removal) — the
    /// by-id twin of <see cref="FindBuilding"/> for heroes rather than venues.</summary>
    public HeroActor2D? FindHeroActor(int heroId) => _heroActors.GetValueOrDefault(heroId);

    /// <summary>U10 test/inspection surface: true while any survivor group is still waiting on the
    /// KTD-5 show floor (queued in <see cref="_pendingReturns"/>, not yet handed to <see
    /// cref="_pendingReturnWalk"/>) — i.e. <see cref="ReturnSurvivors"/> has run but nobody in the
    /// batch has begun their emergence walk-in yet.</summary>
    public bool AnyReturnPending => _pendingReturns.Count > 0;

    /// <summary>
    /// U1 (plan 2026-08-03-001, KTD-A): true while the Morning-end departure choreography is still
    /// mid-cascade — <see cref="DepartWanderingHeroes"/> has scheduled a dwell-then-file-peel-off
    /// timer in <see cref="_pendingMarchOut"/> for at least one actor that has not yet reached its
    /// own <see cref="HeroActor2D.MarchOutTo"/> call (see <see cref="TickPendingMarchOut"/>). This is
    /// <see cref="GodotClient.RaidConductor"/>'s SendOff completion condition — the departure show it
    /// waits on before performing the stage-1 tick.
    /// </summary>
    public bool AnyDeparturePending => _pendingMarchOut.Count > 0;

    /// <summary>U10 test/inspection surface: real seconds <paramref name="heroId"/> has
    /// continuously held <see cref="HeroActor2D.HeroTownState.Away"/>, or 0 if they are not
    /// currently Away — what <see cref="MinDelveShowSeconds"/> is measured against.</summary>
    public float AwaySecondsFor(int heroId) => _awaySeconds.GetValueOrDefault(heroId);

    /// <summary>
    /// Reconciles <see cref="HeroesRoot"/> against <c>Adapter.CurrentState.Heroes</c> — adds a
    /// <see cref="HeroActor2D"/> for every ALIVE hero without one yet, and removes the actor for
    /// any hero now dead or gone from the roster (mirrors <c>Town3D.ReconcileHeroes</c>, minus the
    /// memorial-plot rebuild — no memorial landmark in this slice, see the pivot plan's scope
    /// boundaries).
    /// </summary>
    public void ReconcileHeroes()
    {
        if (Adapter is null)
        {
            return;
        }

        var state = Adapter.CurrentState;

        foreach (var hero in state.Heroes.Values.Where(h => h.Alive))
        {
            if (_heroActors.ContainsKey(hero.Id.Value))
            {
                continue;
            }

            var actor = new HeroActor2D();
            var color = ClassColors.RoleColor(hero.ClassId);
            var sprite = TownAssets2D.ForHero(hero.ClassId, hero.Id.Value);
            actor.Init(hero.Id.Value, hero.ClassId, color, sprite, HomeFor(hero.Id.Value, state.Phase), hero.Name);
            // P2-PEOPLE-23: seed the mark glyph at spawn (same gate _Process refreshes every frame
            // below) so a freshly-reconciled actor never shows one stale frame of "no mark" for a
            // hero who was already wearing one the moment they entered the square.
            actor.SetWearsPlayerMark(HeroChips.WearsPlayerMark(hero, state));
            // U-T3-8: same venue-door pool townsfolk errand toward (see _errandTargets' own doc) —
            // gives a wandering hero a real destination instead of the frozen-below-threshold
            // lissajous drift alone.
            actor.SetErrandTargets(_errandTargets);
            actor.Picked += id => HeroClicked?.Invoke(id);
            HeroesRoot.AddChild(actor);
            _heroActors[hero.Id.Value] = actor;
        }

        // Permadeath (R7) / roster-absent: free the actor for anyone no longer alive-and-present.
        foreach (var heroId in _heroActors.Keys
                     .Where(id => !state.Heroes.TryGetValue(id, out var hero) || !hero.Alive)
                     .ToList())
        {
            var actor = _heroActors[heroId];
            _heroActors.Remove(heroId);
            HeroesRoot.RemoveChild(actor);
            _nameplateBasePositions.Remove(actor.Nameplate); // U-VISFIX2: don't hold a dead hero's label forever
            PanelGraveyard.Bury(actor); // detached => parentless => nothing else would ever free it
        }
    }

    /// <summary>
    /// U-VISFIX2 (owner GPU capture of the town: two townsfolk standing near each other rendered
    /// overlapping nameplates as unreadable mush, e.g. "Tor Kael" — two separate names stamped on
    /// top of one another). Every frame, gathers every mobile nameplate owner currently in the
    /// scene — heroes, the generic townsfolk pool, AND the named Rival Smith/Assessor (both are
    /// <see cref="TownsfolkNpc2D"/> too, and either can end up standing beside a plain villager
    /// exactly like the reported cluster) — and hands their live positions/label geometry to <see
    /// cref="Building2D.ResolveNameplateStagger"/>, which nudges any colliding pair into separate
    /// rows. This never moves an actor: only each <see cref="Label"/>'s own local offset changes,
    /// so the fix stays a render concern rather than a placement one (this class's own "show only
    /// what the sim decided" precedent — the wander drift/errand rotation already decided where
    /// everyone stands).
    /// </summary>
    private void DeclutterNameplates()
    {
        var owners = new List<(Vector2 GlobalPosition, Label Label)>(_heroActors.Count + _townsfolk.Count + 2);

        foreach (var actor in _heroActors.Values)
        {
            owners.Add((actor.GlobalPosition, actor.Nameplate));
        }

        foreach (var npc in _townsfolk)
        {
            owners.Add((npc.GlobalPosition, npc.Nameplate));
        }

        if (RivalSmith is not null)
        {
            owners.Add((RivalSmith.GlobalPosition, RivalSmith.Nameplate));
        }

        if (Assessor is not null)
        {
            owners.Add((Assessor.GlobalPosition, Assessor.Nameplate));
        }

        var entries = new (Vector2 GlobalPosition, Vector2 LabelLocalPosition, Vector2 LabelSize)[owners.Count];
        for (var i = 0; i < owners.Count; i++)
        {
            var label = owners[i].Label;
            if (!_nameplateBasePositions.TryGetValue(label, out var basePosition))
            {
                basePosition = label.Position;
                _nameplateBasePositions[label] = basePosition;
            }

            entries[i] = (owners[i].GlobalPosition, basePosition, label.Size);
        }

        var offsets = Building2D.ResolveNameplateStagger(entries);
        for (var i = 0; i < owners.Count; i++)
        {
            owners[i].Label.Position = entries[i].LabelLocalPosition + new Vector2(0f, offsets[i]);
        }
    }

    /// <summary>
    /// Phase-transition choreography (mirrors <c>Town3D.OnPhaseCompleted</c>): Morning done → every
    /// wandering actor rallies then marches out the gate. Expedition/ExpeditionDeep done →
    /// survivors of any FINALIZED run walk home. Evening done → every remaining non-wandering
    /// actor whose hero is confirmed alive snaps home for the new day. Camp/unknown → no-op.
    /// </summary>
    /// <summary>
    /// Test/inspection surface: how many times the phase choreography has actually run.
    ///
    /// <para>Every immediate action used to reach this method (<c>MainUi</c> called it on the shared
    /// <c>StateChanged</c> event without checking whether a phase had completed), so Stock in Morning
    /// re-marched the party out and any action mid-raid re-walked them home. Nothing observed the
    /// difference, so nothing could pin it. This counter is what
    /// <c>ImmediateActionsDoNotReplayThePhaseTests</c> watches.</para>
    /// </summary>
    public int PhaseChoreographyRuns { get; private set; }

    public void OnPhaseCompleted(DayPhase completedPhase)
    {
        if (Adapter is null)
        {
            return;
        }

        PhaseChoreographyRuns++;

        switch (completedPhase)
        {
            case DayPhase.Morning:
                DepartWanderingHeroes();
                break;
            case DayPhase.Expedition:
            case DayPhase.ExpeditionDeep:
                ReturnSurvivors();
                break;
            case DayPhase.Evening:
                SnapRemainingHeroesHome();
                break;
            case DayPhase.Camp:
            default:
                break;
        }
    }

    /// <summary>
    /// Mirrors <c>Town3D.DepartWanderingHeroes</c>: every wandering actor walks to a spread rally
    /// spot near the gate. <see cref="HeroActor2D"/> has no internal dwell/file-stagger timer (its
    /// own class doc: "the fileDelay cascade moved out of this type"), so THIS method schedules
    /// each hero's follow-up <see cref="HeroActor2D.MarchOutTo"/> into <see cref="_pendingMarchOut"/>
    /// — <see cref="_Process"/> fires it once <see cref="RallyDwellSeconds"/> plus that hero's file
    /// position has elapsed, reproducing <c>HeroActor3D.BeginDeparture</c>'s
    /// dwell-then-peel-off-in-file cascade one level up.
    /// </summary>
    private void DepartWanderingHeroes()
    {
        var departing = _heroActors.Values
            .Where(a => a.State == HeroActor2D.HeroTownState.Wandering)
            .OrderBy(a => a.HeroIdValue)
            .ToList();

        for (var i = 0; i < departing.Count; i++)
        {
            var actor = departing[i];
            actor.RallyTo(RallySpotFor(i, departing.Count));
            _pendingMarchOut.Add((actor, RallyDwellSeconds + i * FileExitStaggerSeconds));
        }
    }

    /// <summary>Ticks <see cref="_pendingMarchOut"/>'s dwell timers (see <see
    /// cref="DepartWanderingHeroes"/>'s doc) — off the sim path, pure accumulated delta (KTD4/KTD5).
    /// Guards against firing <see cref="HeroActor2D.MarchOutTo"/> on an actor <see
    /// cref="ReconcileHeroes"/> already freed (e.g. the hero died the same tick it was mustering).
    /// Also advances <see cref="_dayTint"/> (gap #4) every frame regardless of <see
    /// cref="_pendingMarchOut"/>'s state — the sky must keep answering "what time is it" whether or
    /// not a party happens to be departing this tick.</summary>
    public override void _Process(double delta)
    {
        if (_focusRemaining > 0f)
        {
            _focusRemaining -= (float)delta;
            if (_focusRemaining <= 0f)
            {
                _focusTarget = null;
            }
        }

        FollowPlayer();

        if (Adapter is not null && _dayTint is not null)
        {
            // U1: the eased driver keeps advancing even while inside a room (so exiting resumes
            // exactly where dusk should be, no jump) — only the RENDERED color is overridden to a
            // warm constant while InteriorActive. See InteriorWarmTint's own doc for why a global
            // override reads correctly here despite DuskModulate covering the whole viewport.
            var eased = _dayTint.Advance(delta, Adapter.CurrentState.Phase);
            DuskModulate.Color = InteriorActive ? InteriorWarmTint : eased;

            // U11: lamp/window glow reads the CURRENT phase directly (no easing — a hard phase
            // change flips the lamps, only the sky color drifts) every tick, same cadence as the
            // tint driver above.
            _ambientLife?.SetPhase(Adapter.CurrentState.Phase);

            // U51: the real lantern/window PointLight2D pools hard-flip with phase the same way —
            // a pure function of phase alone (LanternLightEnergyFor), no easing, no per-frame RNG.
            var lanternEnergy = LanternLightEnergyFor(Adapter.CurrentState.Phase);
            foreach (var light in _lanternPointLights)
            {
                light.Energy = lanternEnergy;
            }

            foreach (var light in _venueWindowLights)
            {
                light.Energy = lanternEnergy;
            }

            // U6: townsfolk gate NEW errands off the same phase (see TownsfolkNpc2D.IsErrandHours)
            // — a handful of nodes, cheap regardless of the per-frame cadence.
            foreach (var npc in _townsfolk)
            {
                npc.SetPhase(Adapter.CurrentState.Phase);
            }

            // U-T3-8: heroes gate NEW errands off the same phase, same reasoning (see
            // HeroActor2D.IsErrandHours) — a Wandering hero mid-errand still finishes it regardless.
            foreach (var actor in _heroActors.Values)
            {
                actor.SetPhase(Adapter.CurrentState.Phase);
            }

            // P2-PEOPLE-23 ("your mark on the walker"): refreshed every frame, same cheap per-actor
            // cadence as the phase gate just above, so a hero who re-equips mid-day (forge counter,
            // commission hand-off) shows the mark change immediately rather than waiting on the next
            // ReconcileHeroes (which never re-runs for a hero who already has a live actor). Reads
            // the SAME HeroChips.WearsPlayerMark gate the vigil's own Gear chip reads — link1's one
            // axiom, one reader.
            foreach (var actor in _heroActors.Values)
            {
                if (Adapter.CurrentState.Heroes.TryGetValue(actor.HeroIdValue, out var hero))
                {
                    actor.SetWearsPlayerMark(HeroChips.WearsPlayerMark(hero, Adapter.CurrentState));
                }
            }

            // P2-LONG-19: the rival's one spoken line, checked the same cheap per-frame way.
            RefreshRivalAbsenceLine(Adapter.CurrentState);

            // P2-LONG-17: the assessor's own line, same cheap per-frame check.
            RefreshAssessorLine(Adapter.CurrentState);

            // P2-MEMORY-22: the wall's own lantern row, same cheap per-frame gate — rebuilds only
            // when the sim's own fallen-hero count actually changed since the last tick.
            RefreshMemorialWallLanterns(Adapter.CurrentState);
        }

        // U10 (KTD-5): accumulate/reset each actor's Away timer every frame, regardless of
        // whether anything is currently queued for return — so a group that queues LATER already
        // carries an accurate elapsed total instead of starting the show floor's clock from zero
        // at enqueue time (see MinDelveShowSeconds' own doc for why that distinction is the fix).
        TickAwayTimers(delta);

        TickPendingMarchOut(delta);
        TickPendingReturns(delta);
        TickPendingReturnWalk(delta);

        DeclutterNameplates();
    }

    /// <summary>U10 (KTD-5): every frame, every actor currently <see
    /// cref="HeroActor2D.HeroTownState.Away"/> accrues one more tick of <see cref="_awaySeconds"/>;
    /// everyone else's entry is dropped so a hero's NEXT expedition starts the clock fresh rather
    /// than inheriting today's total (see the field's own doc).</summary>
    private void TickAwayTimers(double delta)
    {
        foreach (var actor in _heroActors.Values)
        {
            if (actor.State == HeroActor2D.HeroTownState.Away)
            {
                _awaySeconds[actor.HeroIdValue] = _awaySeconds.GetValueOrDefault(actor.HeroIdValue) + (float)delta;
            }
            else
            {
                _awaySeconds.Remove(actor.HeroIdValue);
            }
        }
    }

    private void TickPendingMarchOut(double delta)
    {
        if (_pendingMarchOut.Count == 0)
        {
            return;
        }

        var mineDoor = FindBuilding("minegate").DoorAnchorGlobal;
        for (var i = _pendingMarchOut.Count - 1; i >= 0; i--)
        {
            var (actor, remaining) = _pendingMarchOut[i];
            remaining -= (float)delta;
            if (remaining > 0f)
            {
                _pendingMarchOut[i] = (actor, remaining);
                continue;
            }

            _pendingMarchOut.RemoveAt(i);
            if (_heroActors.ContainsValue(actor))
            {
                actor.MarchOutTo(mineDoor);
            }
        }
    }

    /// <summary>
    /// U10 (KTD-5): the show-floor check — moves a queued group from <see
    /// cref="_pendingReturns"/> into <see cref="_pendingReturnWalk"/> (and fires <see
    /// cref="PartyEmerging"/>) the instant EVERY surviving member has cleared <see
    /// cref="MinDelveShowSeconds"/> of accumulated Away time (<see cref="_awaySeconds"/>).
    ///
    /// <para>Condition (a) from KTD-5 ("the phase vocabulary has left Quest") needs no runtime
    /// check here: <see cref="ReturnSurvivors"/> is only ever called from <see
    /// cref="OnPhaseCompleted"/> for the Expedition/ExpeditionDeep case, and by the time that
    /// fires <c>Adapter.CurrentState.Phase</c> has already advanced past whichever of those it
    /// was — true by construction of the ONE call site, not something this method re-derives.</para>
    ///
    /// <para>A group with nobody left to bring home (every member died or was otherwise freed
    /// before their own floor elapsed) is simply dropped — nothing to animate, and <see
    /// cref="SnapRemainingHeroesHome"/> already owns the safety net for anyone who genuinely
    /// cannot resolve here.</para>
    /// </summary>
    private void TickPendingReturns(double delta)
    {
        if (_pendingReturns.Count == 0)
        {
            return;
        }

        var mineDoor = FindBuilding("minegate").DoorAnchorGlobal;
        for (var i = _pendingReturns.Count - 1; i >= 0; i--)
        {
            var pending = _pendingReturns[i];
            var actors = pending.HeroIds
                .Select(id => _heroActors.TryGetValue(id, out var a) ? a : null)
                .Where(a => a is not null)
                .Select(a => a!)
                .ToList();

            if (actors.Count == 0)
            {
                _pendingReturns.RemoveAt(i);
                foreach (var id in pending.HeroIds)
                {
                    _queuedReturnHeroIds.Remove(id);
                }

                continue;
            }

            if (actors.Any(a => !_awaySeconds.TryGetValue(a.HeroIdValue, out var t) || t < MinDelveShowSeconds))
            {
                continue; // at least one survivor hasn't cleared the show floor yet
            }

            _pendingReturns.RemoveAt(i);
            foreach (var id in pending.HeroIds)
            {
                _queuedReturnHeroIds.Remove(id);
            }

            for (var h = 0; h < actors.Count; h++)
            {
                _pendingReturnWalk.Add((actors[h], h * FileExitStaggerSeconds, mineDoor));
            }

            PartyEmerging?.Invoke(pending.VenueId);
        }
    }

    /// <summary>U10: fires each queued survivor's <see cref="HeroActor2D.ReturnTo"/> — FROM the
    /// gate door anchor (KTD-5), staggered by <see cref="FileExitStaggerSeconds"/> exactly like
    /// <see cref="TickPendingMarchOut"/> staggers the opposite direction.</summary>
    private void TickPendingReturnWalk(double delta)
    {
        if (_pendingReturnWalk.Count == 0)
        {
            return;
        }

        for (var i = _pendingReturnWalk.Count - 1; i >= 0; i--)
        {
            var (actor, remaining, gateAnchor) = _pendingReturnWalk[i];
            remaining -= (float)delta;
            if (remaining > 0f)
            {
                _pendingReturnWalk[i] = (actor, remaining, gateAnchor);
                continue;
            }

            _pendingReturnWalk.RemoveAt(i);
            if (_heroActors.ContainsValue(actor))
            {
                actor.ReturnTo(gateAnchor);
            }
        }
    }

    /// <summary>
    /// Keeps the camera on the player, every frame.
    ///
    /// <para>THE CAMERA NEVER FOLLOWED. <see cref="Build"/> set <c>Cam.GlobalPosition = forgeDoor</c>
    /// once and nothing ever moved it again, so walking away from the forge walked the player
    /// straight off the edge of a frozen view — in a top-down game whose only control is WASD, that
    /// is the whole game broken. It looked survivable in screenshots because the spawn point is in
    /// frame; it is only wrong once you MOVE, which no automated check ever did (the playtest tools
    /// teleport via <see cref="PlayerController2D.SpawnAt"/> and read sim state, they never watch the
    /// view). <see cref="CameraFollowTests"/> now drives real movement and asserts the camera
    /// tracked it.</para>
    ///
    /// <para>Assigning <see cref="Node2D.GlobalPosition"/> is the follow: the camera's own
    /// <see cref="Camera2D.PositionSmoothingEnabled"/> (set in <see cref="Build"/>) eases the drawn
    /// position toward it, and its <c>Limit*</c> rect clamps the view to the town, so this stays a
    /// one-line target assignment rather than hand-rolled lerp + clamp. Null-guarded for the window
    /// between <see cref="Node._Process"/> starting and <see cref="Build"/> having run.</para>
    /// </summary>
    /// <summary>Re-derives <see cref="CanvasShrink"/> from the current viewport width and pushes it to
    /// the container. Safe to call repeatedly — assigning the same value is a no-op, so wiring this to
    /// <see cref="Control.Resized"/> costs nothing while the window is still.</summary>
    private void ApplyCanvasShrink()
    {
        if (ViewportContainer is null)
        {
            return;
        }

        // The control's own width, not the OS window's: the town is full-rect inside MainUi, so these
        // agree in the real game, and in a test that mounts it small the framing still follows the box
        // it was actually given.
        var view = Size.X > 1f ? Size : GetViewportRect().Size;
        var shrink = InteriorActive && InteriorVenueKey is { } venue && _interiorRooms.TryGetValue(venue, out var room)
            ? InteriorShrinkFor(view, room.RoomRect.Size)
            : ShrinkFor(view.X);
        if (shrink == CanvasShrink && ViewportContainer.StretchShrink == shrink)
        {
            return;
        }

        CanvasShrink = shrink;
        ViewportContainer.StretchShrink = shrink;
    }

    private void FollowPlayer()
    {
        if (Cam is null || Player is null)
        {
            return;
        }

        // U2 (shell-and-audio plan, KTD-C): used to lift the camera target by half of
        // MainUi's opaque HUD header height, because the header painted OVER the top of this
        // full-rect viewport and hid whatever the player stood under. The header no longer
        // overlaps the world at all — MainUi.BuildUi now mounts this control in LAYOUT FLOW
        // below the header, so every pixel Town2D reports is already on-screen. Centering on
        // the player centers them in the visible strip because the visible strip is now the
        // whole viewport; no compensation term is needed, or correct, here.
        //
        // A focus beat borrows the camera for a moment — see FocusOn. The player keeps walking
        // underneath; the camera simply looks elsewhere and then glides back, since Camera2D's own
        // position smoothing eases both directions for free.
        var anchor = _focusRemaining > 0f && _focusTarget is { } focus ? focus : Player.GlobalPosition;

        // Inside a room with a drawer open, look to the right of the player by half the drawer's
        // width, so the player stands in the middle of the part of the room the drawer leaves
        // uncovered. ApplyDrawerBiasedRoomClamp lets the view travel that far past the right wall.
        // Not during a focus beat: that asked for an exact point.
        var followingPlayer = !(_focusRemaining > 0f && _focusTarget is not null);
        var drawerWorldWidth = InteriorActive && followingPlayer ? OpenDrawerWidthPx / CanvasShrink : 0f;
        anchor.X += drawerWorldWidth / 2f;
        Cam.GlobalPosition = anchor;

        ApplyDrawerBiasedRoomClamp();

        // A drawer opening or closing moves the view at once: easing there would leave the player
        // under the drawer for the first moments of every panel.
        if (!Mathf.IsEqualApprox(drawerWorldWidth, _lastDrawerWorldWidth))
        {
            _lastDrawerWorldWidth = drawerWorldWidth;
            Cam.ResetSmoothing();
        }
    }

    /// <summary>
    /// P2-SCREEN-21: every room in <see cref="InteriorLayout2D"/> today (288-384px wide) is
    /// NARROWER than the default visible viewport (576px, <see cref="TargetVisibleWorldWidth"/>).
    /// Camera2D's own Limit clamp checks <c>LimitLeft</c> then <c>LimitRight</c> in that order, so
    /// whenever the room is narrower than the viewport the second check always wins: the view sits
    /// pinned flush against <see cref="Camera2D.LimitRight"/> — and stays pinned there, at exactly
    /// <c>LimitRight - TargetVisibleWorldWidth</c>, REGARDLESS of <c>LimitLeft</c> or the player's
    /// actual position — the moment the first (already-corrected) position still overflows the
    /// second check, which it always does here (measured against the <c>ForgeAnvil</c> capture: a
    /// room 384px wide inside a 576px viewport leaves exactly 192px of void, and it all lands on
    /// the LEFT). <see cref="DrawerHost"/> covers that same flush-right edge, so the room's own
    /// right-hand stations — and the player, spawned at every room's horizontal centre (every
    /// <c>RoomSpec.DoorTile</c> is centred) — end up under it the moment one opens.
    ///
    /// <para><b>This unit shipped pulling <see cref="Camera2D.LimitRight"/> INWARD, which is
    /// backwards.</b> Since the resolved view is <c>LimitRight - TargetVisibleWorldWidth</c>
    /// unconditionally in this regime, shrinking <c>LimitRight</c> only slides the whole window
    /// further LEFT — moving every fixed world point, including the player, further RIGHT on
    /// screen, deeper under the drawer. And the ceiling that shrink was capped at
    /// (<c>LimitRight &lt;= trueRight</c>) is also the value that already produces the worst case:
    /// bias = 0 is the best any shrink-only value can do, and it still fails by a wide margin. No
    /// value of that approach could have worked.</para>
    ///
    /// <para>The fix goes the other way: it widens <see cref="Camera2D.LimitRight"/> PAST the
    /// room's own true right edge — far enough that <c>LimitRight - LimitLeft</c> reaches <see
    /// cref="TargetVisibleWorldWidth"/>, which flips which check dominates. Every registered room's
    /// spawn point sits within <c>TargetVisibleWorldWidth / 2</c> of <c>LimitLeft</c> (door tiles
    /// are centred, and no registered room is even half <see cref="TargetVisibleWorldWidth"/>
    /// wide), so once the LEFT check is the one left standing, the view pins flush LEFT instead —
    /// clear across the room from the drawer, for every registered room, regardless of its own
    /// width. The extra void this reveals past the room's real right wall renders as plain
    /// background, the same as the void this bug already showed on the left; a station standing
    /// right at that wall can still end up under the drawer while it's open — an accepted
    /// trade-off, since a room this narrow cannot show 100% of itself clear of a 600px drawer.</para>
    /// </summary>
    private void ApplyDrawerBiasedRoomClamp()
    {
        if (!InteriorActive || InteriorVenueKey is null)
        {
            return;
        }

        var trueRight = FindInteriorRoom(InteriorVenueKey).RoomRect.End.X;
        if (OpenDrawerWidthPx <= 0f)
        {
            Cam.LimitRight = (int)trueRight;
            return;
        }

        // Far enough for the room's right wall to reach the drawer's left edge, and at least far
        // enough that the limits span a whole view (a room narrower than the view would otherwise
        // stay pinned against its right wall, under the drawer). Capped so an oversized drawer width
        // cannot push the clamp out without bound.
        var drawerWorldWidth = OpenDrawerWidthPx / CanvasShrink;
        var wanted = Mathf.Max(trueRight + drawerWorldWidth, Cam.LimitLeft + TargetVisibleWorldWidth);
        Cam.LimitRight = (int)Mathf.Clamp(wanted, trueRight, trueRight + TargetVisibleWorldWidth);
    }

    /// <summary>The drawer bias <see cref="FollowPlayer"/> last applied, in world pixels, so it can
    /// tell the frame a drawer opens or closes.</summary>
    private float _lastDrawerWorldWidth;

    /// <summary>
    /// Points the camera at <paramref name="worldTarget"/> for <paramref name="seconds"/>, then hands it
    /// back to the player.
    ///
    /// <para><b>Why:</b> the HUD promises "watch them go" when a party marches for the Mine, and you
    /// could not — the camera stays glued to the player, the gate is at the far north edge of the town,
    /// and the rally marker is off screen the moment it appears. Brian's playtest: "after sending off the
    /// party, the little floor thing is off the screen — where are the visuals to follow their
    /// adventure??" The departure is the most cinematic thing that happens in a day and nobody had ever
    /// seen it.</para>
    ///
    /// <para>Deliberately a TIMED BORROW rather than a mode: no state to get stuck in, no way to leave
    /// the player uncontrollable, and a second call simply retargets. Input is untouched throughout —
    /// walking away during the beat is allowed, and the camera returning to wherever the player actually
    /// got to is the correct behaviour rather than a snap-back.</para>
    /// </summary>
    public void FocusOn(Vector2 worldTarget, float seconds)
    {
        if (seconds <= 0f)
        {
            return;
        }

        _focusTarget = worldTarget;
        _focusRemaining = seconds;
    }

    /// <summary>Convenience for the commonest focus beat: look at the mine gate as a party departs.
    /// U1: suppressed while <see cref="InteriorActive"/> — the camera is clamped to the room rect,
    /// and a departure pan would fight that clamp and rip the player's view out of the room mid-day.
    /// Simply dropped, not deferred (contrast <c>MainUi</c>'s modal-owns-the-screen pending-beat
    /// path): a beat that would have fired while the player happened to be inside the forge is an
    /// acceptable, deliberately cheap simplification for this slice.</summary>
    public void FocusOnMineGate(float seconds = MineGateFocusSeconds)
    {
        if (InteriorActive)
        {
            return;
        }

        if (_buildingsByKey.TryGetValue("minegate", out var gate))
        {
            // U-T3-4b (R14.8): look at the BUILDING, not at its doorstep. The sprite draws upward
            // from its feet line, so centring the camera on DoorAnchorGlobal puts the whole gate
            // ABOVE the centre of the visible strip — fine while the gate was 48px tall, and the
            // return of the PT8 finding ("mine is off the screen at the top") the moment it grew to
            // 121px. Lifting the target by half the sprite's height centres the building itself,
            // and does so as a function of the art rather than a tuned constant, so the next size
            // change cannot quietly reopen the same bug.
            var lift = gate.Sprite.Texture is { } tex ? tex.GetHeight() * 0.5f : 0f;
            FocusOn(gate.DoorAnchorGlobal - new Godot.Vector2(0f, lift), seconds);
        }
    }

    /// <summary>
    /// U10 (world-and-interiors plan, KTD-5): no longer snaps a survivor home on the spot. This
    /// only QUEUES the group into <see cref="_pendingReturns"/> — <see cref="TickPendingReturns"/>
    /// (run every frame from <see cref="_Process"/>) is what actually fires <see
    /// cref="HeroActor2D.ReturnTo"/>, once the show floor clears. Queuing rather than acting here
    /// is the fix for "why did the heroes come back to the town visually?": this method is called
    /// from <see cref="OnPhaseCompleted"/> for BOTH the Expedition and ExpeditionDeep completions,
    /// and for an unstaged (target floor 1) run the FIRST of those calls can land on the very same
    /// tick a departing actor is still mid-march — snapping <see cref="HeroActor2D.ReturnTo"/> then
    /// would have shown a hero who never even finished leaving suddenly walking back in.
    ///
    /// <para>Grouped per <c>ExpeditionResult</c> (one <see cref="PendingReturn"/> per venue, not one
    /// town-wide bag) and de-duplicated via <see cref="_queuedReturnHeroIds"/> — <c>PendingExpeditions</c>
    /// is durable sim state (cleared only by the Evening reveal), so the SAME finalized result is read
    /// again by the ExpeditionDeep-completion call for an unstaged run, and would otherwise be
    /// queued twice.</para>
    /// </summary>
    private void ReturnSurvivors()
    {
        foreach (var expedition in Adapter!.CurrentState.PendingExpeditions)
        {
            var ids = expedition.Survivors
                .Select(id => id.Value)
                .Where(id => !_queuedReturnHeroIds.Contains(id) &&
                             _heroActors.TryGetValue(id, out var actor) &&
                             actor.State != HeroActor2D.HeroTownState.Wandering)
                .ToList();

            if (ids.Count == 0)
            {
                continue;
            }

            _pendingReturns.Add(new PendingReturn { HeroIds = ids, VenueId = expedition.VenueId });
            foreach (var id in ids)
            {
                _queuedReturnHeroIds.Add(id);
            }
        }
    }

    /// <summary>
    /// U10 addendum: also clears every piece of the show-floor's live-session bookkeeping
    /// (<see cref="_pendingReturns"/>/<see cref="_pendingReturnWalk"/>/<see
    /// cref="_queuedReturnHeroIds"/>/<see cref="_awaySeconds"/>). This is the edge-case safety
    /// valve KTD-5 names explicitly: if a hold somehow has not resolved by the moment the NEW day
    /// begins (every actor below is about to be forced to <c>Wandering</c> regardless), leaving
    /// stale entries around would have <see cref="TickPendingReturns"/> keep checking a group
    /// against actors that are already home — at best a no-op, at worst a confusing second
    /// walk-in animation replayed over an actor that never left <c>Wandering</c>. Clearing here
    /// keeps this method's existing role as the unconditional fallback honest.
    /// </summary>
    private void SnapRemainingHeroesHome()
    {
        var heroes = Adapter!.CurrentState.Heroes;
        foreach (var actor in _heroActors.Values.Where(a =>
                     a.State != HeroActor2D.HeroTownState.Wandering &&
                     heroes.TryGetValue(a.HeroIdValue, out var hero) && hero.Alive))
        {
            actor.SetState(HeroActor2D.HeroTownState.Wandering);
        }

        _pendingReturns.Clear();
        _pendingReturnWalk.Clear();
        _queuedReturnHeroIds.Clear();
        _awaySeconds.Clear();
    }

    /// <summary>Deterministic wander-band home per hero id (no RNG, KTD2/KTD4) — a 2D twin of
    /// <c>Town3D.HomeFor</c>.
    ///
    /// <para>U-T3-1: the starting six's own tile used to live verbatim in <see
    /// cref="TownLayout2D.HeroHomeTiles"/> (the same six numbers this formula always produced for
    /// ids 1..6). <b>U50 ("the cast stops scattering"):</b> that per-id COORDINATE is replaced by a
    /// per-id, per-PHASE gathering spot (<see cref="TownLayout2D.SpotAnchorFor"/>) — <see
    /// cref="TownLayout2D.HeroHomeTiles"/> itself is untouched (still the bound this method checks,
    /// and still what <c>TownPlacementTests</c> pins for anything still reading it) but no longer
    /// what a hero actually spawns at. Any id past 6 (a recruit outliving the starting cast — ids
    /// are never reused after a death, see <c>RecruitSystem</c>) still falls through to the
    /// ORIGINAL phase-independent formula below: a fixed 6-slot table has no entry to give it, and
    /// the formula's own period (its X term repeats every 28 ids, not 6) means the spot table cannot
    /// stand in for it either.</para>
    /// </summary>
    private static Vector2 HomeFor(int heroValue, DayPhase phase) =>
        heroValue >= 1 && heroValue <= TownLayout2D.HeroHomeTiles.Length
            ? TownLayout2D.SpotAnchorFor(heroValue, phase)
            : TownLayout2D.TileToWorld(new Vector2I(6 + heroValue * 3 % 28, 10 + heroValue * 2 % 6));

    /// <summary>Party-file rally slot near the town square, spread along X (mirrors
    /// <c>Town3D.RallySpotFor</c>).</summary>
    private static Vector2 RallySpotFor(int index, int count) =>
        TownLayout2D.TileToWorld(TownLayout2D.RallyTile) +
        new Vector2((index - (count - 1) / 2f) * TownLayout2D.RallySpacingPx, 0f);

    private void BuildBuildings()
    {
        foreach (var venue in TownLayout2D.Venues)
        {
            var building = new Building2D();
            var sprite = TownAssets2D.ForVenue(venue.SpriteId);
            // U7 (world-and-interiors plan, KTD-3): the workshop's nametag follows the profession
            // (WorkshopNametag) instead of TownLayout2D's static default; every other venue is
            // unaffected (TownLayout2D.Venues's own doc: the static "Forge" entry stays the
            // fallback any GameState-free reader still sees).
            var nametag = venue.Key == WorkshopVenueKey ? WorkshopNametag : venue.Nametag;
            building.Configure(venue.Key, nametag, sprite, TownLayout2D.TileToWorld(venue.Tile));
            building.Picked += key => BuildingClicked?.Invoke(key);
            BuildingsRoot.AddChild(building);
            _buildingsByKey[venue.Key] = building;

            if (venue.Key == WorkshopVenueKey)
            {
                MountWorkshopSignboard(building);
            }
        }
    }

    private Sprite2D? _workshopSignboard;

    /// <summary>U7 (world-and-interiors plan): the exterior signboard overlay — a small sprite
    /// hung above the nametag, swapped per profession (<c>town2d-sign-{professionId}</c>, pinned
    /// for U8's art). The cheap, honest exterior answer KTD-3 asks for THIS unit (full
    /// per-profession exterior art is an owner-gated follow-up, plan Open Question 3).</summary>
    private void MountWorkshopSignboard(Building2D building)
    {
        var texture = TownAssets2D.ForProp(WorkshopVocab.SignboardSpriteIdFor(_workshopProfessionOrder));

        if (_workshopSignboard is not null)
        {
            _workshopSignboard.QueueFree();
        }

        var buildingSize = building.Sprite.Texture?.GetSize() ?? new Vector2(64f, 80f);
        _workshopSignboard = new Sprite2D
        {
            Name = "WorkshopSignboard",
            Texture = texture,
            Centered = true,
            // Hangs clear above the nametag (which itself sits at -size.Y - 10, see
            // Building2D.BuildLabel) — cosmetic overlay only, no collision of its own.
            Position = new Vector2(0f, -buildingSize.Y - 26f),
        };
        building.AddChild(_workshopSignboard);
    }

    /// <summary>Re-renders the workshop building's nametag + signboard for the CURRENT <see
    /// cref="_workshopProfessionOrder"/> — called by <see cref="RebuildWorkshopIfStale"/> whenever
    /// a profession changes mid-run.</summary>
    private void UpdateWorkshopBuildingDressing()
    {
        if (!_buildingsByKey.TryGetValue(WorkshopVenueKey, out var building))
        {
            return;
        }

        building.NameLabel.Text = WorkshopNametag;
        MountWorkshopSignboard(building);
    }

    /// <summary>Fallback footprint for a prop whose resolved texture reports a zero/negative size
    /// (mirrors <see cref="Building2D"/>'s own <c>FallbackSize</c> guard) — small enough to stay
    /// unobtrusive if it's ever hit.</summary>
    private static readonly Vector2 PropFallbackSize = new(16f, 16f);

    /// <summary>Sprite id gap #2 ("trees never move") keys off — every prop with this id gets a
    /// <see cref="SwayingTreeSprite2D"/> instead of a bare <see cref="Sprite2D"/>.</summary>
    private const string TreePropSpriteId = "town2d-prop-tree";

    /// <summary>U51 ("lantern lights"): every <see cref="TownLayout2D.Props"/> entry with this id
    /// gets a real <see cref="PointLight2D"/> in <see cref="BuildLanternLights"/> — kept as one
    /// constant so that method and <see cref="WireAmbientLife"/>'s own (pre-existing) lantern-glow
    /// filter can never drift apart on the literal.</summary>
    private const string LanternPropSpriteId = "town2d-prop-lantern";

    /// <summary>
    /// Instantiates every <see cref="TownLayout2D.Props"/> entry (well, lanterns, trees, crates) —
    /// called once from <see cref="Build"/>, right after <see cref="BuildBuildings"/> so <see
    /// cref="YSort"/> already exists. Each prop is positioned via the SAME feet-origin convention
    /// <see cref="Building2D.Configure"/> uses for buildings (<see cref="Sprite2D.Offset"/>
    /// shifted up by half the sprite's height so its BOTTOM edge lands on <see
    /// cref="TownLayout2D.TileToWorld"/>'s tile-center position) — required for <see
    /// cref="YSort"/>'s <c>YSortEnabled</c> parent to sort heroes/the player correctly in front of
    /// or behind a tall prop like a tree or the well, exactly as it already does for buildings.
    /// Y-sorted props mount under <see cref="YSort"/>; a flat (non-Y-sorted) prop would mount under
    /// <see cref="Ground"/> instead, but <see cref="TownLayout2D.Props"/> has none of those yet.
    ///
    /// <para>Gap #2 fix ("trees never move"): every <see cref="TreePropSpriteId"/> entry is a <see
    /// cref="SwayingTreeSprite2D"/> rather than a bare <see cref="Sprite2D"/> — a per-instance
    /// index seeds its <see cref="TreeSway"/> phase so a grove doesn't sway in lockstep (mirrors
    /// <see cref="AmbientLife2D"/>'s per-lamppost flicker-phase idiom). Every other prop is
    /// unaffected — a bare <see cref="Sprite2D"/>, exactly as before.</para>
    /// </summary>
    private void BuildProps()
    {
        var treeIndex = 0;
        var placementIndex = 0;
        foreach (var prop in TownLayout2D.Props)
        {
            // §11.10 U9 (KTD-F): varied by PLACEMENT, not by sprite id. Twelve of these entries
            // share the id "town2d-prop-tree", so keying the pick on the id would resolve all
            // twelve to one variant and leave the tree line exactly as identical as it was.
            var sprite = TownAssets2D.ForProp(prop.SpriteId, placementIndex);
            placementIndex++;
            var size = sprite?.GetSize() ?? PropFallbackSize;
            if (size.X <= 0f || size.Y <= 0f)
            {
                size = PropFallbackSize;
            }

            Sprite2D node;
            if (prop.SpriteId == TreePropSpriteId)
            {
                var swaying = new SwayingTreeSprite2D();
                swaying.Init(treeIndex * 0.9f); // same per-instance phase spread AmbientLife2D's lamp flicker uses
                treeIndex++;
                node = swaying;
            }
            else
            {
                node = new Sprite2D();
            }

            node.Name = $"Prop_{prop.SpriteId}_{prop.Tile.X}_{prop.Tile.Y}";
            node.Texture = sprite;
            node.Centered = true;
            node.Offset = new Vector2(0f, -size.Y / 2f); // bottom edge lands on the tile's center (feet-origin)
            node.Position = TownLayout2D.TileToWorld(prop.Tile);

            if (prop.YSorted)
            {
                YSort.AddChild(node);
            }
            else
            {
                Ground.AddChild(node);
            }
        }
    }

    /// <summary>
    /// U1 (painted-interiors plan): instantiates every <see cref="InteriorLayout2D.Rooms"/> entry —
    /// called once from <see cref="Build"/>, right after <see cref="BuildProps"/> so <see
    /// cref="YSort"/> already exists. Each room's shell/walls/exit-zone mount under the room's own
    /// node (built off-frame at its island offset — KTD-1); each room's STATIONS mount as direct
    /// children of <see cref="YSort"/> itself (see <see cref="InteriorRoom2D"/>'s own class doc for
    /// why: they must share the town's flat Y-sort scope with the player, not a nested one).
    /// </summary>
    private void BuildInteriorRooms()
    {
        foreach (var spec in InteriorLayout2D.Rooms.Values)
        {
            // U7 (world-and-interiors plan, KTD-3): the workshop's ACTUAL room is composed from
            // the current profession selection, never the static "forge" table row directly (that
            // row stays the blacksmith-only default other readers rely on — see
            // InteriorLayout2D's own doc on its "forge" entry).
            var effectiveSpec = spec.VenueKey == WorkshopVenueKey
                ? InteriorLayout2D.WorkshopRoomFor(_workshopProfessionOrder, _workshopMentorVisible)
                : spec;
            MountInteriorRoom(effectiveSpec);
        }
    }

    /// <summary>Builds and mounts one interior room from <paramref name="spec"/> — factored out of
    /// <see cref="BuildInteriorRooms"/> (U7) so <see cref="RebuildWorkshopRoom"/> can remount just
    /// the workshop without repeating the wiring (shell/walls/exit-zone via <see
    /// cref="InteriorRoom2D.Build"/>, stations onto the flat <see cref="YSort"/> scope, the
    /// exit-zone's <c>BodyEntered</c> → <see cref="ExitInterior"/>, and the room's own
    /// <c>StationActivated</c> re-emit).</summary>
    private void MountInteriorRoom(InteriorLayout2D.RoomSpec spec)
    {
        var room = new InteriorRoom2D();
        World.AddChild(room);
        room.Build(spec);
        room.StationActivated += stationSpec => StationActivated?.Invoke(stationSpec);

        foreach (var station in room.Stations)
        {
            YSort.AddChild(station);
        }

        room.ExitZone.BodyEntered += body =>
        {
            if (body == Player && InteriorActive && InteriorVenueKey == spec.VenueKey)
            {
                ExitInterior();
            }
        };

        _interiorRooms[spec.VenueKey] = room;

        // U5 (world-and-interiors plan, KTD-8): the market room additionally gets its customer
        // choreography — a plain (non-Y-sort-enabled) wrapper under YSort, mirroring TownsfolkRoot's
        // own precedent, so each customer Y-sorts individually against the player rather than as one
        // blob (see MarketLife2D's own class doc).
        if (spec.VenueKey == "market")
        {
            _marketLife = new MarketLife2D();
            YSort.AddChild(_marketLife);
            _marketLife.Build(room);
        }
    }

    /// <summary>
    /// U7 (world-and-interiors plan): the unit's one structural change — rooms are built ONCE at
    /// startup (<see cref="BuildInteriorRooms"/>), so a profession added mid-run (<c>MainUi
    /// .OnSecondProfessionPicked</c>) needs its own remount path. Tears down the currently-mounted
    /// workshop room (stations + the room node itself) and rebuilds it from <see
    /// cref="_workshopProfessionOrder"/> via the SAME <see cref="MountInteriorRoom"/> the initial
    /// build uses, then re-renders the building's nametag/signboard to match.
    /// </summary>
    private void RebuildWorkshopRoom()
    {
        if (_interiorRooms.TryGetValue(WorkshopVenueKey, out var old))
        {
            foreach (var station in old.Stations)
            {
                YSort.RemoveChild(station);
                PanelGraveyard.Bury(station);
            }

            World.RemoveChild(old);
            PanelGraveyard.Bury(old);
        }

        // U35 (R26): recomputed fresh (never the stale cache) — this is the one place that commits
        // whichever answer MentorVisibleToday() gives right now, whatever triggered the rebuild.
        _workshopMentorVisible = MentorVisibleToday();
        // U37 (§11, R25/R27): same "commit fresh, never the stale cache" rule for her tile.
        _workshopMentorTile = MentorTileToday();
        MountInteriorRoom(Adapter is null
            ? InteriorLayout2D.WorkshopRoomFor(_workshopProfessionOrder, _workshopMentorVisible)
            : InteriorLayout2D.WorkshopRoomFor(_workshopProfessionOrder, Adapter.CurrentState, _workshopMentorVisible));
        UpdateWorkshopBuildingDressing();
    }

    /// <summary>
    /// U35 (R26): whether Bryn's station belongs in the workshop right now, per <see
    /// cref="TutorialFlow.MentorPresent"/> — null-tolerant on both halves (<see cref="Tutorial"/>
    /// unset, or <see cref="Adapter"/> not yet bound at the very start of <see cref="Build"/>) so
    /// every call site predating R26, and every headless test that wires neither, keeps today's
    /// unconditional-present default.
    /// </summary>
    private bool MentorVisibleToday() =>
        Tutorial is null || Adapter is null || Tutorial.MentorPresent(Adapter.CurrentState);

    /// <summary>
    /// U37 (§11, R25/R27): where Bryn's station belongs RIGHT NOW, per <see
    /// cref="MentorVoice.TileFor"/> — null-tolerant on <see cref="Adapter"/> (not yet bound at the
    /// very start of <see cref="Build"/>) so it falls back to whatever <see
    /// cref="_workshopMentorTile"/> already holds rather than reading a state that does not exist
    /// yet, mirroring <see cref="MentorVisibleToday"/>'s own null-tolerant shape.
    /// </summary>
    private Vector2I MentorTileToday() =>
        Adapter is null ? _workshopMentorTile : MentorVoice.TileFor(Adapter.CurrentState);

    /// <summary>
    /// U35 (R26): re-evaluates <see cref="MentorVisibleToday"/> against the currently-mounted
    /// room's own <see cref="_workshopMentorVisible"/> and rebuilds if it has changed — for the one
    /// case that cannot wait for <see cref="RebuildWorkshopIfStale"/>'s own "checked at the next
    /// entry" timing: <see cref="Tutorial"/> is still null when <see cref="Build"/> first mounts
    /// every room (<c>MainUi</c> constructs it afterward), so a RESUMED save that already graduated
    /// would otherwise show her standing in a workshop she has already left until the player
    /// happens to walk back out and in again. <c>MainUi</c> calls this once, right after wiring <see
    /// cref="Tutorial"/> in.
    /// </summary>
    public void RefreshMentorPresence()
    {
        if (MentorVisibleToday() != _workshopMentorVisible || MentorTileToday() != _workshopMentorTile)
        {
            RebuildWorkshopRoom();
        }
    }

    /// <summary>
    /// Checked at the top of <see cref="EnterInterior"/> for the workshop venue only: if a
    /// profession has been confirmed by the sim since the room was last built/rebuilt (<see
    /// cref="_workshopBuiltFor"/>), OR Bryn's own presence has changed (U35, R26 — a graduation or
    /// her one return, <see cref="_workshopMentorVisible"/>), extend <see
    /// cref="_workshopProfessionOrder"/> (never dropping the existing primary — new ids are only
    /// ever APPENDED) and rebuild the room in place before the player walks in. A no-op the
    /// overwhelming majority of calls (nothing changed since the last entry), so this never adds a
    /// per-entry cost beyond one set-equality check plus one cheap bool compare.
    /// </summary>
    private void RebuildWorkshopIfStale()
    {
        var current = Adapter!.CurrentState.Player.SelectedProfessions;
        if (current.SetEquals(_workshopBuiltFor) && MentorVisibleToday() == _workshopMentorVisible
            && MentorTileToday() == _workshopMentorTile)
        {
            return;
        }

        var order = _workshopProfessionOrder.Where(current.Contains).ToList();
        foreach (var id in current)
        {
            if (!order.Contains(id))
            {
                order.Add(id);
            }
        }

        _workshopProfessionOrder = order.Count > 0 ? order : current.ToArray();
        _workshopBuiltFor = current;
        RebuildWorkshopRoom();
    }

    /// <summary>
    /// The workshop's PRIMARY-first profession order at boot (see <see
    /// cref="_workshopProfessionOrder"/>'s own doc). A fresh campaign's <see cref="Build"/> always
    /// sees exactly one selected profession, which is trivially exact. A RESUMED save that already
    /// held two before this instance existed has no historical "which was picked first" to recover
    /// (KTD2: <c>Contracts</c> stores an unordered set) — this falls back to keeping blacksmith
    /// primary if present (the long-standing pre-U7 default, least likely to surprise a returning
    /// player), else the set's own alphabetical order. Cosmetic-only approximation, named here
    /// rather than silently guessed.
    /// </summary>
    private static IReadOnlyList<string> ResolveInitialWorkshopOrder(ImmutableSortedSet<string> selected)
    {
        if (selected.Count <= 1)
        {
            return selected.ToArray();
        }

        return selected.Contains(ProfessionRegistry.BlacksmithId)
            ? new[] { ProfessionRegistry.BlacksmithId }.Concat(selected.Where(p => p != ProfessionRegistry.BlacksmithId)).ToArray()
            : selected.ToArray();
    }

    /// <summary>Test/inspection surface: how many cosmetic villagers <see cref="BuildTownsfolk"/>
    /// spawns (mirrors <see cref="TownLayout2D.TownsfolkHomeTiles"/>'s length without exposing the
    /// underlying table's own consumers).
    ///
    /// <para>U-T3-1: the table itself moved to <see cref="TownLayout2D.TownsfolkHomeTiles"/> (it
    /// used to be a private array right here, where no test could reach it) — this delegates rather
    /// than duplicating the length.</para>
    /// </summary>
    public static int TownsfolkHomeTileCount => TownLayout2D.TownsfolkHomeTiles.Length;

    /// <summary>
    /// Spawns a small bounded set of purely cosmetic wandering villagers (<see
    /// cref="TownsfolkNpc2D"/>) into <see cref="TownsfolkRoot"/> — called once from <see
    /// cref="Build"/>, right after <see cref="HeroesRoot"/> exists. These are NOT heroes: never
    /// added to <see cref="_heroActors"/>, never reconciled against sim state, never clickable —
    /// pure ambience (KTD2). Art/tint resolution lives on <see cref="TownsfolkNpc2D"/> itself (see
    /// its class doc) so this method is just the deterministic placement loop.
    /// </summary>
    private void BuildTownsfolk()
    {
        // U6 ("townsfolk are not heroes" fix): resolve the dedicated civilian bodies' base/step/
        // walk2/walk4 textures and hand villagers one set each, alternating build by index —
        // null-tolerant per body if any frame is ever absent.
        //
        // 2026-08-14 (variation pools): the resolve is keyed by the villager's SPAWN INDEX, not
        // just their build, so `broad` villager #0 and `broad` villager #2 draw different
        // committed bodies (TownsfolkNpc2D.BodyIdFor picks among the -v pool). Two builds shared
        // across every home is what made the plaza read as two people cloned. Cached per resolved
        // body id so N villagers landing on the same variant still load each texture once.
        var bodies = new Dictionary<string, (Texture2D Base, Texture2D? Step, Texture2D? Walk2, Texture2D? Walk4)>();

        (Texture2D Base, Texture2D? Step, Texture2D? Walk2, Texture2D? Walk4) BodyFor(string bodyId)
        {
            if (bodies.TryGetValue(bodyId, out var hit)) return hit;

            var built = (
                Base: IconRegistry.Art(bodyId) ?? TownsfolkNpc2D.ResolveSprite(TownsfolkNpc2D.CivilianIds[0]),
                Step: IconRegistry.Art($"{bodyId}_step"),
                Walk2: IconRegistry.Art($"{bodyId}_walk2"),
                Walk4: IconRegistry.Art($"{bodyId}_walk4"));
            bodies[bodyId] = built;
            return built;
        }

        // U6/U-T3-8: the venue-door pool now lives on _errandTargets (resolved once in Build,
        // shared with heroes) rather than a second copy recomputed here.
        _townsfolk.Clear();
        for (var i = 0; i < TownLayout2D.TownsfolkHomeTiles.Length; i++)
        {
            var civilianId = TownsfolkNpc2D.CivilianIds[i % TownsfolkNpc2D.CivilianIds.Length];
            var body = BodyFor(TownsfolkNpc2D.BodyIdFor(civilianId, i));
            var npc = new TownsfolkNpc2D();
            var home = TownLayout2D.TileToWorld(TownLayout2D.TownsfolkHomeTiles[i]);
            npc.Init(
                i,
                body.Base,
                // The civilian bodies bake their own garment colour (gen_town_sprites.py's
                // TOWNSFOLK CIVILIANS section) — a runtime tint here would wash it out, the same
                // fix U3 made for HeroActor2D's Modulate.
                Colors.White,
                home,
                body.Step,
                body.Walk2,
                body.Walk4,
                TownsfolkNpc2D.FlavorNames[i % TownsfolkNpc2D.FlavorNames.Length]);
            // U-T3-3: _errandTargets now includes all four townsfolk-home corners (see its own
            // doc) — a villager's OWN home is filtered out of the list IT receives, or "erranding"
            // there would arrive in the same tick it left (zero distance) and read as a phantom
            // trip rather than a real one. Heroes have no such collision (HeroHomeTiles is a
            // disjoint table) and get the shared list unfiltered — see ReconcileHeroes.
            npc.SetErrandTargets(_errandTargets.Where(t => t != home).ToList());
            TownsfolkRoot.AddChild(npc);
            _townsfolk.Add(npc);
        }
    }

    /// <summary>
    /// P2-LONG-19: spawns the rival smith — "the shop the town would have if your hands didn't
    /// matter" (MAKERS-MARK.md §11). A named, PERMANENT <see cref="TownsfolkNpc2D"/> standing
    /// outside the market he actually competes with (<see cref="TownLayout2D.Venues"/>'s "market"
    /// door anchor — the same proven-safe point heroes and townsfolk already walk to on errands),
    /// never part of <see cref="TownsfolkRoot"/>'s generic cosmetic pool (see <see
    /// cref="RivalSmith"/>'s own doc for why) — reuses the SAME extension point every plain
    /// villager already has (<see cref="TownsfolkNpc2D.Init"/>'s trailing <c>caption</c> param)
    /// rather than a second NPC mechanism.
    ///
    /// <para>Reuses the same civilian body art every anonymous villager already wears — no
    /// dedicated rival sprite exists in this checkout, and inventing a placeholder asset mechanism
    /// for one is out of scope (a real sprite is a visual-tuning-pass item, same as every other
    /// blind-tuned render in this codebase). What marks him out is his fixed name and his two
    /// lines: the standing tagline set here, and the absence line <see
    /// cref="RefreshRivalAbsenceLine"/> speaks once per qualifying death.</para>
    /// </summary>
    private void BuildRivalSmith()
    {
        if (!_buildingsByKey.TryGetValue("market", out var market))
        {
            return; // defensive: never expected on a real build (mirrors WireTavernLife's own guard)
        }

        var civilianId = TownsfolkNpc2D.CivilianIds[0];
        var body = TownsfolkNpc2D.ResolveSprite(civilianId);

        RivalSmith = new TownsfolkNpc2D();
        RivalSmith.Init(
            RivalNpcIndex,
            body,
            Colors.White,
            market.DoorAnchorGlobal,
            TownsfolkNpc2D.ResolveStepSprite(civilianId),
            TownsfolkNpc2D.ResolveWalk2Sprite(civilianId),
            TownsfolkNpc2D.ResolveWalk4Sprite(civilianId),
            RivalName,
            RivalTagline);
        // No SetErrandTargets call: he never leaves his post — the pre-U6 "stay home" default
        // every villager had before errands existed, deliberately kept for this one.
        YSort.AddChild(RivalSmith);
    }

    /// <summary>
    /// P2-LONG-19: checks for newly-recorded deaths in unmarked gear (<see
    /// cref="RivalAbsenceQuery.PendingAbsenceLines"/>) and, if any landed since the last check,
    /// replaces the rival's caption with his one line about the first of them — never a second
    /// line for a hero already spoken for (<see cref="_rivalNarratedHeroIds"/> is the belt;
    /// permadeath, R7, means there is only ever one death per hero, which is the suspenders).
    /// Gated on <see cref="GameState.EventLog"/>'s own count so an idle frame with no new events
    /// costs one integer comparison, never a log scan.
    /// </summary>
    private void RefreshRivalAbsenceLine(GameState state)
    {
        if (RivalSmith is null || state.EventLog.Count == _rivalLastEventLogCount)
        {
            return;
        }

        _rivalLastEventLogCount = state.EventLog.Count;
        var pending = RivalAbsenceQuery.PendingAbsenceLines(state, _rivalNarratedHeroIds);
        if (pending.IsEmpty)
        {
            return;
        }

        var death = pending[0];
        var heroName = state.Heroes.TryGetValue(death.Hero.Value, out var fallen)
            ? fallen.Name
            : $"Hero #{death.Hero.Value}";
        var line = FlavorEngine.Render(
            RivalPack.Pack,
            RivalPack.Absence,
            FlavorEngine.Slots(("hero", heroName)),
            state.Rng.Inc, // campaign identity, same convention as every other pack caller (KTD3)
            unchecked((ulong)death.Id.Value)); // the stamped HeroDied event id, per LedgerPack's own convention

        RivalSmith.SetCaption(line);
        _rivalNarratedHeroIds = _rivalNarratedHeroIds.Union(pending.Select(d => d.Hero.Value));
    }

    /// <summary>
    /// P2-LONG-17 ("Rent demoted; the assessor gets a face"): the Guild Assessment's own number
    /// used to be a permanent HUD chip (<c>AssessmentChip</c>, removed — see
    /// <c>MainUi.RefreshStatus</c>'s own doc); now it is a named, PERMANENT <see
    /// cref="TownsfolkNpc2D"/> standing at the noticeboard (<see cref="TownLayout2D.Venues"/>'s
    /// "noticeboard" door anchor — bureaucratic business belongs at the board, and the rival
    /// already claimed the market door) — reuses the SAME extension point <see
    /// cref="BuildRivalSmith"/> established (<see cref="TownsfolkNpc2D.Init"/>'s trailing
    /// <c>caption</c> param) rather than a second NPC mechanism, per this unit's own instruction to
    /// match an existing face-giving path.
    ///
    /// <para>Reuses the same civilian body art every anonymous villager wears, the OTHER build
    /// (<see cref="TownsfolkNpc2D.CivilianIds"/>[1], "slight") from the rival's, so the two named
    /// townsfolk read as different people at a glance — no dedicated assessor sprite exists in
    /// this checkout, same disclosed gap <see cref="BuildRivalSmith"/>'s own doc names for the
    /// rival.</para>
    /// </summary>
    private void BuildAssessor()
    {
        if (!_buildingsByKey.TryGetValue("noticeboard", out var noticeboard))
        {
            return; // defensive: never expected on a real build (mirrors BuildRivalSmith's own guard)
        }

        var civilianId = TownsfolkNpc2D.CivilianIds[1];
        var body = TownsfolkNpc2D.ResolveSprite(civilianId);

        // Seeded from the LIVE campaign's own Assessment reading (Adapter is set at the top of
        // Build, before this runs) rather than GuildAssessmentState.Initial — a resumed save's
        // assessor must never open with a fresh-campaign lie on his lips for the one frame before
        // the next RefreshAssessorLine tick.
        var assessment = Adapter!.CurrentState.Assessment;

        Assessor = new TownsfolkNpc2D();
        Assessor.Init(
            AssessorNpcIndex,
            body,
            Colors.White,
            noticeboard.DoorAnchorGlobal,
            TownsfolkNpc2D.ResolveStepSprite(civilianId),
            TownsfolkNpc2D.ResolveWalk2Sprite(civilianId),
            TownsfolkNpc2D.ResolveWalk4Sprite(civilianId),
            AssessorName,
            AssessorLine(assessment),
            clickable: true); // P2-LONG-18: the one townsfolk NPC the player can click — the pledge
        // No SetErrandTargets call: he never leaves his post at the board, same "stay home"
        // default the rival smith keeps.
        _assessorLastSeen = (assessment.DaysUntilAssessment, assessment.DuesGold, assessment.MissedAssessments);
        Assessor.Picked += () => AssessorClicked?.Invoke();
        YSort.AddChild(Assessor);
    }

    /// <summary>P2-LONG-17: the assessor's own line, read straight off <see
    /// cref="GuildAssessmentState"/>'s recorded fields — never a formula this method invents, and
    /// never the raw permille/day-count a player can't parse on sight. Escalates in the same voice
    /// a townsperson would actually use, the same register <see cref="RivalTagline"/> and its
    /// absence line already established for the rival.</summary>
    private static string AssessorLine(GuildAssessmentState assessment) =>
        assessment.MissedAssessments > 0
            ? $"\"{assessment.DuesGold}g overdue now, and {assessment.MissedAssessments} miss(es) on the books. The guild does not forget, smith.\""
            : $"\"{assessment.DuesGold}g due in {assessment.DaysUntilAssessment} day(s). See that it's ready.\"";

    /// <summary>
    /// P2-LONG-17: keeps the assessor's caption current with the sim's own Guild Assessment
    /// heartbeat. Unlike <see cref="RefreshRivalAbsenceLine"/> (an edge-triggered, once-per-death
    /// line), this number moves on its own cadence every Morning regardless of any single event
    /// firing, so the gate here is "did the recorded reading itself change" rather than an event-
    /// log count — still one cheap tuple comparison on an idle frame, never a Text write.
    /// </summary>
    private void RefreshAssessorLine(GameState state)
    {
        if (Assessor is null)
        {
            return;
        }

        var seen = (state.Assessment.DaysUntilAssessment, state.Assessment.DuesGold, state.Assessment.MissedAssessments);
        if (seen == _assessorLastSeen)
        {
            return;
        }

        _assessorLastSeen = seen;
        Assessor.SetCaption(AssessorLine(state.Assessment));
    }

    /// <summary>
    /// P2-MEMORY-22 ("the east field remembers", link 5): a standing memorial in the town's open
    /// east field — the plan's own finding was that this whole third of the map was bare grass
    /// with no outdoor memory at all. Built as a standalone <see cref="Building2D"/> (real art
    /// ladder, proximity/E-interact, click-pick — the SAME mechanism every venue and <see
    /// cref="Assessor"/> already use) rather than a <see cref="TownLayout2D.Venues"/> row, since it
    /// has no interior and no drawer panel — routing its <see cref="Building2D.Picked"/> through
    /// the generic <see cref="BuildingClicked"/> re-emit would fall through <c>MainUi
    /// .OnTownBuildingClicked</c>'s unrecognized-key default straight into a dead "Town" click
    /// (CLAUDE.md law 3). <see cref="MemorialWallClicked"/> is its own dedicated event instead,
    /// mirroring <see cref="AssessorClicked"/>'s exact shape.
    ///
    /// <para>"E · Legends" opens the SAME <see cref="GodotClient.Panels.LegendsWall"/> the tavern's
    /// "storywall" interior station already opens — <see cref="MainUi"/> wires <see
    /// cref="MemorialWallClicked"/> straight to <c>Legends.ShowWall(Adapter.CurrentState)</c>,
    /// never a second book.</para>
    /// </summary>
    private void BuildMemorialWall()
    {
        var sprite = TownAssets2D.ForVenue(TownLayout2D.MemorialWallSpriteId);
        MemorialWall = new Building2D();
        // nametag "Legends" (not "Memorial Wall"): WorldInput2D's default prompt is
        // "E · {NameLabel.Text}", and this structure's one real verb IS opening Legends — the
        // plan's own wording for the interaction.
        MemorialWall.Configure(
            "memorial-wall", "Legends", sprite, TownLayout2D.TileToWorld(TownLayout2D.MemorialWallTile));
        MemorialWall.Picked += _ => MemorialWallClicked?.Invoke();
        YSort.AddChild(MemorialWall);

        // Filed under its own key in the SAME dictionary the five venues share (never a second
        // interact mechanism): WorldInputNode.Configure's later call (Build/Refresh, both already
        // walk _buildingsByKey.Values) proximity-scans and E-interacts this exactly like a venue,
        // even though it never routes through TownLayout2D.Venues or BuildingClicked.
        _buildingsByKey[TownLayout2D.MemorialWallSpriteId] = MemorialWall;

        RefreshMemorialWallLanterns(Adapter!.CurrentState, force: true);
    }

    /// <summary>
    /// P2-MEMORY-22: rebuilds <see cref="MemorialWall"/>'s lantern row iff the sim's own fallen-hero
    /// count (<see cref="DramaState.Memorials"/> — the SAME list <see
    /// cref="GodotClient.Panels.LegendsWall"/> renders, LAW 4: show only what the sim decided,
    /// never a second count) has changed since the last check — same cheap per-tick gate idiom as
    /// <see cref="RefreshAssessorLine"/> just above. A campaign with zero deaths still gets the
    /// wall itself (<see cref="BuildMemorialWall"/> always builds it); this only ever changes how
    /// many lanterns sit on it, including down to zero for a fresh campaign — an empty memorial is
    /// honest, never hidden.
    /// </summary>
    private void RefreshMemorialWallLanterns(GameState state, bool force = false)
    {
        if (MemorialWall is null)
        {
            return;
        }

        var count = state.Drama.Memorials.Count;
        if (!force && count == _memorialLanternsBuiltFor)
        {
            return;
        }

        _memorialLanternsBuiltFor = count;

        foreach (var lantern in _memorialLanterns)
        {
            lantern.QueueFree();
        }

        _memorialLanterns.Clear();

        if (count == 0)
        {
            return;
        }

        var lanternTexture = TownAssets2D.ForProp(TownLayout2D.MemorialLanternSpriteId);
        var wallHeight = MemorialWall.Sprite.Texture?.GetSize().Y ?? 32f;
        var startX = -(count - 1) * TownLayout2D.MemorialLanternSpacingPx / 2f;

        for (var i = 0; i < count; i++)
        {
            var lantern = new Sprite2D
            {
                Name = $"MemorialLantern_{i}",
                Texture = lanternTexture,
                Centered = true,
                // Mounted at the wall's own vertical centroid (mirrors Building2D.BuildTell's
                // "-size.Y/2" anchor), spread horizontally around the wall's center.
                Position = new Vector2(startX + i * TownLayout2D.MemorialLanternSpacingPx, -wallHeight * 0.5f),
            };
            MemorialWall.AddChild(lantern);
            _memorialLanterns.Add(lantern);
        }
    }

    /// <summary>U6: mounts <see cref="TavernLife2D"/> at the tavern room's own "Patron Table"
    /// station positions (<c>InteriorLayout2D</c>'s <c>"table-a"</c>/<c>"table-b"</c> rows, U1-
    /// pinned as seating anchors) — a plain wrapper directly under <see cref="YSort"/> (mirrors
    /// <see cref="HeroesRoot"/>/<see cref="TownsfolkRoot"/>'s own "flat Y-sort scope" precedent,
    /// see <see cref="InteriorRoom2D"/>'s class doc for why a nested Y-sort container would sort
    /// as one blob instead). Called once from <see cref="Build"/>, after <see
    /// cref="BuildInteriorRooms"/> so the tavern's stations already exist with resolved positions.
    /// No-op (leaves <see cref="_tavernLife"/> null) if the tavern row or its table stations are
    /// ever renamed out from under this — defensive, never expected on a real build.</summary>
    private void WireTavernLife()
    {
        if (!_interiorRooms.TryGetValue("tavern", out var tavernRoom))
        {
            return;
        }

        var seatAnchors = tavernRoom.Stations
            .Where(s => s.Key is "table-a" or "table-b")
            .Select(s => s.Position)
            .ToList();

        if (seatAnchors.Count == 0)
        {
            return;
        }

        _tavernLife = new TavernLife2D { Name = "TavernLife2D" };
        YSort.AddChild(_tavernLife);
        _tavernLife.Build(seatAnchors);
    }

    /// <summary>U6: assigns present (<see cref="HeroActor2D.HeroTownState.Wandering"/>) heroes to
    /// tavern seats — called from <see cref="Refresh"/> (once per sim tick, not once per render
    /// frame: hero presence only ever changes on a tick, see <see cref="TavernLife2D"/>'s own class
    /// doc). A hero mid-rally/march/away is excluded by the state filter alone — the guard against
    /// the same hero reading as both wandering the square and seated in the tavern.</summary>
    private void RefreshTavernLife()
    {
        if (_tavernLife is null || Adapter is null)
        {
            return;
        }

        var present = _heroActors.Values
            .Where(a => a.State == HeroActor2D.HeroTownState.Wandering)
            .OrderBy(a => a.HeroIdValue)
            .Select(a => (a.HeroIdValue, a.ClassId, MoodPermilleFor(a.HeroIdValue)))
            .ToList();

        _tavernLife.Refresh(present);
    }

    /// <summary>Reads the live sim <c>MoodPermille</c> for a hero id — the same field
    /// <c>TavernPanel</c>/<c>CounterPanel</c> already read; 0 (neutral) if the hero has somehow
    /// left the roster the same tick its actor is still being torn down.</summary>
    private int MoodPermilleFor(int heroId) =>
        Adapter!.CurrentState.Heroes.TryGetValue(heroId, out var hero) ? hero.MoodPermille : 0;

    /// <summary>Locates the forge building and wires a glow overlay + spark/steam particles near
    /// its door — called once at the tail of <see cref="Build"/>, after <see cref="BuildBuildings"/>
    /// has configured every <see cref="Building2D"/> (mirrors <c>Town3D.WireForgeStationVfx</c>'s
    /// "after Configure, not inside" ordering).</summary>
    private void WireForgeFx()
    {
        _forgeBuilding = FindBuilding("forge");
        var pos = _forgeBuilding.GlobalPosition + new Vector2(0f, -24f);

        _forgeGlowOverlay = new Sprite2D
        {
            Name = "ForgeGlow",
            Texture = GlowTexture(),
            Position = pos,
            Modulate = new Color(1f, 0.6f, 0.2f, 0f),
            ZIndex = 5,
        };
        Fx.AddChild(_forgeGlowOverlay);

        _forgeSparks = BuildParticles("ForgeSparks", pos, new Color(1f, 0.8f, 0.3f), amount: 14, lifetime: 0.35);
        Fx.AddChild(_forgeSparks);

        _forgeSteam = BuildParticles("QuenchSteam", pos, new Color(0.9f, 0.9f, 0.95f, 0.5f), amount: 8, lifetime: 0.7);
        Fx.AddChild(_forgeSteam);
    }

    /// <summary>Builds the cozy ambient-life layer (<see cref="AmbientLife2D"/>: chimney smoke,
    /// dusk fireflies, flickering lamp glow) — mounted under <see cref="World"/> as the LAST child
    /// added (after <see cref="Fx"/>, <see cref="DuskModulate"/>, <see cref="Cam"/>), so painter's-
    /// order draws it ABOVE the Y-sorted buildings/heroes/player and above the forge FX, without
    /// ever joining <see cref="YSort"/> itself — nothing here participates in, or needs, Y-sorting.
    /// <see cref="DuskModulate"/>'s tint applies to the whole canvas regardless of sibling order, so
    /// mounting after it does not exempt this layer from the dusk mood. Called once at the tail of
    /// <see cref="Build"/>, after <see cref="WireForgeFx"/> so <see cref="_forgeBuilding"/> is
    /// already resolved.</summary>
    private void WireAmbientLife()
    {
        _ambientLife = new AmbientLife2D { Name = "AmbientLife2D" };
        World.AddChild(_ambientLife);

        var tavernBuilding = FindBuilding("tavern");
        var forgeChimneyPos = _forgeBuilding!.GlobalPosition + new Vector2(18f, -70f);
        var tavernChimneyPos = tavernBuilding.GlobalPosition + new Vector2(14f, -58f);
        var townRect = new Rect2(0f, 0f, TownLayout2D.GridWidth * TileSize, TownLayout2D.GridHeight * TileSize);
        var lanternPositions = TownLayout2D.Props
            .Where(prop => prop.SpriteId == LanternPropSpriteId)
            .Select(prop => TownLayout2D.TileToWorld(prop.Tile))
            .ToList();

        // Gap #1 fix ("Market, Mine-gate and Noticeboard buildings are completely dead"): position
        // each venue's ambient cue off that BUILDING's own resolved sprite height (not a hardcoded
        // placeholder number) so it stays proportionate whether real generated art or the flat-color
        // fallback is what actually loaded.
        var marketBuilding = FindBuilding("market");
        var marketHeight = (float)(marketBuilding.Sprite.Texture?.GetHeight() ?? 64);
        var marketAwningPos = marketBuilding.GlobalPosition + new Vector2(0f, -marketHeight * 0.75f); // eave/door lintel

        var mineBuilding = FindBuilding("minegate");
        var mineHeight = (float)(mineBuilding.Sprite.Texture?.GetHeight() ?? 48);
        var mineDustPos = mineBuilding.GlobalPosition + new Vector2(0f, -mineHeight * 0.3f); // the dark mouth, near ground level

        var noticeboardBuilding = FindBuilding("noticeboard");
        var noticeboardHeight = (float)(noticeboardBuilding.Sprite.Texture?.GetHeight() ?? 48);
        var noticeboardPaperPos = noticeboardBuilding.GlobalPosition + new Vector2(0f, -noticeboardHeight * 0.6f); // the board's face

        // U11 ("lamps glow at a fixed alpha all day, no window light, no darkness"): one warm
        // glow anchor per venue, hand-placed against that building's OWN resolved sprite size
        // (same "fraction of the real PNG, never a hardcoded pixel number" idiom as the gap #1
        // cues above) — a window pane for the forge/market/tavern facades, and a torch/lantern
        // stand-in for the mine gate's windowless cave mouth and the noticeboard's own small
        // hanging lamp.
        var windowGlowPositions = new List<Vector2>
        {
            WindowAnchor(_forgeBuilding, -0.22f, -0.60f, 72f, 81f),
            WindowAnchor(marketBuilding, -0.21f, -0.65f, 132f, 124f),
            WindowAnchor(tavernBuilding, -0.28f, -0.62f, 84f, 88f),
            WindowAnchor(mineBuilding, 0f, -0.45f, 48f, 48f),
            WindowAnchor(noticeboardBuilding, -0.30f, -0.55f, 44f, 50f),
        };

        _ambientLife.Build(
            forgeChimneyPos,
            tavernChimneyPos,
            townRect,
            lanternPositions,
            marketAwningPos,
            mineDustPos,
            noticeboardPaperPos,
            windowGlowPositions);

        // Seed the correct phase immediately (mirrors DayPhaseTint's constructor-seeding
        // discipline: never start wrong for even one frame) — _Process re-drives this every tick.
        _ambientLife.SetPhase(Adapter!.CurrentState.Phase);

        // U51: BuildLanternLights (called right after this method returns) reuses these exact five
        // anchors for the real PointLight2D layer — captured here so it never recomputes its own,
        // independently-drifting copy of the same per-venue math.
        _venueWindowPositions = windowGlowPositions;
    }

    /// <summary>Warm lamp-light color for both the lantern and venue-window <see
    /// cref="PointLight2D"/>s — the same amber family <see cref="AmbientLife2D"/>'s own lamp/window
    /// glow sprites already use (<c>new Color(1f, 0.78f, 0.4f, ...)</c> / <c>(1f, 0.72f, 0.38f,
    /// ...)</c>), so the real light and the pre-existing glow sprite at the same post read as one
    /// warm source, not two different colors layered on top of each other.</summary>
    private static readonly Color LanternLightColor = new(1f, 0.76f, 0.4f);

    /// <summary>Lantern-post light footprint, as a fraction of <see cref="LanternLightTexture"/>'s
    /// 512px width — a small, tile-scale pool (<see cref="TileSize"/> is 16px) rather than
    /// MineWatch's own screen-filling combat-strip torch, which is tuned for a much narrower
    /// 1024×260 viewport. ~51px effective diameter: about three tiles across.</summary>
    private const float LanternLightTextureScale = 0.10f;

    /// <summary>Venue-window light footprint — slightly wider than a lantern's so it reads as
    /// spilling from a whole window/facade rather than a single point flame. ~72px effective
    /// diameter: about 4.5 tiles across.</summary>
    private const float WindowLightTextureScale = 0.14f;

    /// <summary>Energy floor/mid/ceiling <see cref="LanternLightEnergyFor"/> switches on — mirrors
    /// <see cref="AmbientLife2D.LampAlphaFor"/>'s own three-band shape (Morning nearly snuffed,
    /// Expedition a faint daytime pilot, Evening/Camp/ExpeditionDeep one shared strong night band)
    /// so the real light and the pre-existing glow sprite brighten in lockstep, just scaled to
    /// <see cref="Light2D.Energy"/>'s own range instead of a sprite's 0-1 alpha.</summary>
    private const float LanternEnergyMorning = 0.15f;

    private const float LanternEnergyExpedition = 0.45f;
    private const float LanternEnergyNight = 1.15f; // Evening/Camp/ExpeditionDeep shared band, same grouping as LampAlphaFor

    private static GradientTexture2D? _lanternLightTextureCache;

    /// <summary>U51: the single source of truth <see cref="BuildLanternLights"/> and every <see
    /// cref="_Process"/> tick read for every lantern/window <see cref="PointLight2D"/>'s <see
    /// cref="Light2D.Energy"/> — a pure function of <see cref="DayPhase"/> alone (no wall-clock, no
    /// RNG, KTD4/KTD5): two lights built for the same phase always carry the identical energy, and
    /// calling this twice for the same phase always returns the same value. Public so
    /// <c>PhaseLightTests</c> can pin it with no live scene tree at all — the same contract <see
    /// cref="AmbientLife2D.LampAlphaFor"/> already gives its own tests.</summary>
    public static float LanternLightEnergyFor(DayPhase phase) => phase switch
    {
        DayPhase.Morning => LanternEnergyMorning,
        DayPhase.Expedition => LanternEnergyExpedition,
        DayPhase.Evening or DayPhase.Camp or DayPhase.ExpeditionDeep => LanternEnergyNight,
        _ => LanternEnergyNight,
    };

    /// <summary>
    /// U51 ("lantern lights"): mounts one real <see cref="PointLight2D"/> per <see
    /// cref="TownLayout2D.Props"/> lantern entry and one per <see cref="_venueWindowPositions"/>
    /// entry — MineWatch's own <c>_torch</c>/<c>_campfireLight</c> recipe over <see
    /// cref="LanternLightTexture"/> (that class's <c>BuildLightGradient</c>, reused verbatim), the
    /// only other <see cref="PointLight2D"/> recipe anywhere in <c>godot/scripts</c>.
    ///
    /// <para><see cref="DuskModulate"/> is UNTOUCHED by this method — Godot allows at most one <see
    /// cref="CanvasModulate"/> per canvas, so the flat dusk tint stays exactly as it was; these
    /// lights only carve real, locally-brighter pools out of it, which is the whole point ("pools
    /// of warm light in a cool wash", not a second flat filter layered on the first).</para>
    ///
    /// <para>Iterates <see cref="TownLayout2D.Props"/> itself (never a hand-counted "four") so a
    /// fifth lantern placed later is covered the day it lands. Called once at the tail of <see
    /// cref="Build"/>, right after <see cref="WireAmbientLife"/> so <see
    /// cref="_venueWindowPositions"/> is already resolved.</para>
    /// </summary>
    private void BuildLanternLights()
    {
        var group = new Node2D { Name = "LanternLights" };
        World.AddChild(group);

        var startingEnergy = LanternLightEnergyFor(Adapter!.CurrentState.Phase);

        _lanternPointLights.Clear();
        foreach (var prop in TownLayout2D.Props.Where(p => p.SpriteId == LanternPropSpriteId))
        {
            // Near the post's own lamp head — same offset AmbientLife2D's own lamp-glow sprite uses.
            var pos = TownLayout2D.TileToWorld(prop.Tile) + new Vector2(0f, -14f);
            var light = MakeLanternLight($"LanternLight_{prop.Tile.X}_{prop.Tile.Y}", pos, LanternLightTextureScale, startingEnergy);
            group.AddChild(light);
            _lanternPointLights.Add(light);
        }

        _venueWindowLights.Clear();
        for (var i = 0; i < _venueWindowPositions.Count; i++)
        {
            var light = MakeLanternLight($"WindowLight_{i}", _venueWindowPositions[i], WindowLightTextureScale, startingEnergy);
            group.AddChild(light);
            _venueWindowLights.Add(light);
        }
    }

    private static PointLight2D MakeLanternLight(string name, Vector2 pos, float textureScale, float energy) => new()
    {
        Name = name,
        Color = LanternLightColor,
        Texture = LanternLightTexture(),
        TextureScale = textureScale,
        Position = pos,
        Energy = energy,
    };

    /// <summary>MineWatch's own light-gradient recipe (<c>MineWatch.BuildLightGradient</c>: white
    /// core → 0.45 alpha at 0.55 → transparent edge, radial fill), duplicated rather than shared —
    /// same cross-class reason as <see cref="AmbientLife2D.LampGlowTexture"/>'s own copy of this
    /// file's <see cref="GlowTexture"/> ("this file owns its own presentation asset"). MineWatch is
    /// the only other file in <c>godot/scripts</c> that builds a real <see cref="PointLight2D"/> at
    /// all — this is that SAME recipe, not a second one invented for the town.</summary>
    private static GradientTexture2D LanternLightTexture() => _lanternLightTextureCache ??= new GradientTexture2D
    {
        Gradient = new Gradient
        {
            Colors = [new Color(1, 1, 1, 1), new Color(1, 1, 1, 0.45f), new Color(1, 1, 1, 0)],
            Offsets = [0f, 0.55f, 1f],
        },
        Width = 512,
        Height = 512,
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(1f, 0.5f),
    };

    /// <summary>Test/inspection surface (U51): live lantern-post <see cref="PointLight2D"/> count —
    /// mirrors <see cref="TownLayout2D.Props"/>'s own lantern-entry count (see <see
    /// cref="BuildLanternLights"/>).</summary>
    public int LanternLightCount() => _lanternPointLights.Count;

    /// <summary>Test/inspection surface (U51): live venue-window <see cref="PointLight2D"/> count —
    /// mirrors <see cref="_venueWindowPositions"/>'s count (see <see
    /// cref="BuildLanternLights"/>).</summary>
    public int VenueWindowLightCount() => _venueWindowLights.Count;

    /// <summary>U11: a hand-placed window/light-source glow anchor for <see
    /// cref="WireAmbientLife"/> — <paramref name="xFrac"/>/<paramref name="yFrac"/> are fractions
    /// of that building's OWN resolved sprite size (negative Y is up, matching every other offset
    /// in this file), falling back to <paramref name="fallbackWidth"/>/<paramref
    /// name="fallbackHeight"/> (the venue's real committed PNG dimensions) if the texture somehow
    /// failed to resolve.</summary>
    private static Vector2 WindowAnchor(Building2D building, float xFrac, float yFrac, float fallbackWidth, float fallbackHeight)
    {
        var width = (float)(building.Sprite.Texture?.GetWidth() ?? fallbackWidth);
        var height = (float)(building.Sprite.Texture?.GetHeight() ?? fallbackHeight);
        return building.GlobalPosition + new Vector2(xFrac * width, yFrac * height);
    }

    private static CpuParticles2D BuildParticles(string name, Vector2 position, Color color, int amount, double lifetime) => new()
    {
        Name = name,
        Position = position,
        Emitting = false,
        OneShot = true,
        Amount = amount,
        Lifetime = lifetime,
        Explosiveness = 1f,
        Direction = new Vector2(0, -1),
        Spread = 45f,
        Gravity = new Vector2(0, 60f),
        InitialVelocityMin = 20f,
        InitialVelocityMax = 45f,
        ScaleAmountMin = 1.2f,
        ScaleAmountMax = 2.2f,
        Color = color,
    };

    /// <summary>Small radial white→transparent falloff (same recipe as <c>MineWatch.BuildLightGradient</c>,
    /// scaled down for a hand-pixel-sized glow) — cached process-wide, tinted at draw time via <see
    /// cref="Sprite2D.Modulate"/>.</summary>
    private static GradientTexture2D GlowTexture() => _glowTextureCache ??= new GradientTexture2D
    {
        Gradient = new Gradient
        {
            Colors = [new Color(1, 1, 1, 1), new Color(1, 1, 1, 0.4f), new Color(1, 1, 1, 0)],
            Offsets = [0f, 0.5f, 1f],
        },
        Width = 48,
        Height = 48,
        Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f),
        FillTo = new Vector2(1f, 0.5f),
    };

    /// <summary>
    /// Paints the whole grid with grass, then paints every tile inside <see
    /// cref="TownLayout2D.PathRects"/> with cobble — the plaza/road/spur network reading as one
    /// continuous cozy-village street, purely for legibility (decoration only — <see
    /// cref="Building2D"/> carries its own blocking <c>Footprint</c>, so nothing here needs
    /// collision).
    ///
    /// <para>When the real pixel-art ground atlas (<c>town2d-ground-atlas</c>: grass base + two
    /// detail variants + textured cobble) is present, grass is broken up with a deterministic
    /// scatter of the two detail tiles (a stable spatial hash, never RNG — keeps the field identical
    /// every run and headless-test-safe) and grass cells that border the cobble network bias toward
    /// the blade variant so the plaza/road edge dithers into the grass instead of reading as a hard
    /// rectangle seam. When the atlas is missing, everything degrades to the original 2-tile
    /// flat-color build (single grass coord, single cobble coord) — identical to the pre-art slice,
    /// so no import dependency can break the town rendering.</para>
    /// </summary>
    private static TileMapLayer BuildGround()
    {
        var (tileSet, rich) = BuildTileSet();
        var layer = new TileMapLayer { Name = "Ground", TileSet = tileSet };

        var cobble = rich ? RichCobbleCoord : FlatCobbleCoord;
        var cobbleCells = new HashSet<Vector2I>();
        foreach (var rect in TownLayout2D.PathRects)
        {
            for (var y = rect.Position.Y; y < rect.Position.Y + rect.Size.Y; y++)
            {
                for (var x = rect.Position.X; x < rect.Position.X + rect.Size.X; x++)
                {
                    cobbleCells.Add(new Vector2I(x, y));
                }
            }
        }

        for (var y = 0; y < TownLayout2D.GridHeight; y++)
        {
            for (var x = 0; x < TownLayout2D.GridWidth; x++)
            {
                var cell = new Vector2I(x, y);
                if (cobbleCells.Contains(cell))
                {
                    layer.SetCell(cell, 0, cobble);
                }
                else
                {
                    layer.SetCell(cell, 0, rich ? GrassVariantFor(x, y, cobbleCells) : GrassBaseCoord);
                }
            }
        }

        return layer;
    }

    /// <summary>Deterministic grass-tile pick (stable spatial hash, no RNG): grass cells touching the
    /// cobble network bias hard toward the blade variant (edge dither), open field gets a sparse
    /// scatter of both detail variants over the base. Pure — same grid every run.</summary>
    private static Vector2I GrassVariantFor(int x, int y, HashSet<Vector2I> cobbleCells)
    {
        var bordersCobble =
            cobbleCells.Contains(new Vector2I(x - 1, y)) || cobbleCells.Contains(new Vector2I(x + 1, y)) ||
            cobbleCells.Contains(new Vector2I(x, y - 1)) || cobbleCells.Contains(new Vector2I(x, y + 1));

        var h = unchecked((x * 73856093) ^ (y * 19349663));
        var bucket = ((h % 100) + 100) % 100; // 0..99, sign-safe

        if (bordersCobble)
        {
            // A path's edge is worn, not flowering: blades and pebbles only. Clover deliberately never
            // appears here — a flower growing in the middle of a footpath reads as a mistake.
            return bucket < 45 ? GrassBladeCoord : bucket < 62 ? GrassPebbleCoord : GrassBaseCoord;
        }

        // Open field. Detail stays sparse on purpose: at 3x upscale a busy ground fights the buildings
        // and the characters for attention, and this is the surface the eye should rest on.
        return bucket switch
        {
            < 14 => GrassBladeCoord,
            < 22 => GrassFleckCoord,
            < 29 => GrassCloverCoord,
            < 33 => GrassPebbleCoord,
            _ => GrassBaseCoord,
        };
    }

    // Rich atlas layout (town2d-ground-atlas.png, 96x16):
    //   base | blades | flecks | cobble | clover | pebbles
    // Tiles 4 and 5 are generated by art/pipeline/gen-ground-tiles.py, which samples its greens from
    // tiles 0-1 so the palette cannot drift.
    private static readonly Vector2I GrassBaseCoord = new(0, 0);
    private static readonly Vector2I GrassBladeCoord = new(1, 0);
    private static readonly Vector2I GrassFleckCoord = new(2, 0);
    private static readonly Vector2I RichCobbleCoord = new(3, 0);
    private static readonly Vector2I GrassCloverCoord = new(4, 0);
    private static readonly Vector2I GrassPebbleCoord = new(5, 0);

    /// <summary>Tiles in the atlas beyond the original four. Kept as a count rather than a hardcoded
    /// width so a future tile only has to be created below and given a bucket in
    /// <see cref="GrassVariantFor"/>.</summary>
    private const int ExtraGroundTiles = 2;

    // Flat-fallback atlas layout (2 tiles): grass | cobble. GrassBaseCoord (0,0) doubles as the flat
    // grass coord; the flat cobble sits at (1,0).
    private static readonly Vector2I FlatCobbleCoord = new(1, 0);

    private static readonly Color GrassColor = new(0.30f, 0.45f, 0.22f);
    private static readonly Color CobbleColor = new(0.42f, 0.40f, 0.38f);

    /// <summary>
    /// Prefers the imported pixel-art ground atlas (<c>town2d-ground-atlas</c>, 4×1 tiles of 16px);
    /// falls back to the original 2-tile flat-color image built in code when the art is missing so
    /// the town always renders (headless tests, unimported checkouts). Returns the tile set plus
    /// whether the rich atlas was used, so <see cref="BuildGround"/> knows which coord vocabulary and
    /// scatter path to use.
    /// </summary>
    private static (TileSet TileSet, bool Rich) BuildTileSet()
    {
        var art = GodotClient.IconRegistry.Art("town2d-ground-atlas");
        if (art is not null && art.GetWidth() >= TileSize * 4 && art.GetHeight() >= TileSize)
        {
            var richAtlas = new TileSetAtlasSource { Texture = art, TextureRegionSize = new Vector2I(TileSize, TileSize) };
            richAtlas.CreateTile(GrassBaseCoord);
            richAtlas.CreateTile(GrassBladeCoord);
            richAtlas.CreateTile(GrassFleckCoord);
            richAtlas.CreateTile(RichCobbleCoord);
            if (art.GetWidth() >= TileSize * (4 + ExtraGroundTiles))
            {
                // Guarded so an older 4-tile atlas still loads: creating a tile outside the texture's
                // bounds is an error, and the fallback for missing art is meant to be graceful.
                richAtlas.CreateTile(GrassCloverCoord);
                richAtlas.CreateTile(GrassPebbleCoord);
            }

            var richSet = new TileSet { TileSize = new Vector2I(TileSize, TileSize) };
            richSet.AddSource(richAtlas, 0);
            return (richSet, true);
        }

        var image = Image.CreateEmpty(TileSize * 2, TileSize, false, Image.Format.Rgba8);
        image.FillRect(new Rect2I(0, 0, TileSize, TileSize), GrassColor);
        image.FillRect(new Rect2I(TileSize, 0, TileSize, TileSize), CobbleColor);
        var texture = ImageTexture.CreateFromImage(image);

        var atlas = new TileSetAtlasSource { Texture = texture, TextureRegionSize = new Vector2I(TileSize, TileSize) };
        atlas.CreateTile(GrassBaseCoord);
        atlas.CreateTile(FlatCobbleCoord);

        var tileSet = new TileSet { TileSize = new Vector2I(TileSize, TileSize) };
        tileSet.AddSource(atlas, 0);
        return (tileSet, false);
    }
}
