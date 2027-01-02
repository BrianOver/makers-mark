using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace GodotClient.Ui;

/// <summary>
/// U-T2 Wave C (§11.14.4, Act II): a reusable "Bryn speaks a first-touch lesson" banner — the SAME
/// no-timer, non-gating toast contract <c>Panels.ForgePanel</c>'s own private mentor banner
/// established in Wave B, lifted into a standalone class so a SECOND caller (Wave C's two
/// dilemma lessons, "pricing as a decision" and "hold-or-sell") does not paste a second copy.
/// Owns no <see cref="Ui.TutorialFlow"/> reference itself (KTD2-adjacent: this is presentation
/// only) — a caller drives it entirely through <see cref="ShowFirstTouch"/>, which already carries
/// the <see cref="TutorialFlow.ConsumeFirstTouch"/> result.
///
/// <para><b>ForgePanel keeps its own Wave-B-era private copy for now</b> — de-duplicating it onto
/// this shared class is a follow-up, not a Wave C blocker (Wave B's own PR was in flight when this
/// was written; touching it again here would be scope creep on a unit that does not need it).</para>
///
/// <para><b>No timer, ever (law).</b> This banner carries NO countdown of its own — it stays up
/// until the player presses "Got it," however long that takes. The root and its inner containers
/// stay <see cref="Control.MouseFilterEnum.Ignore"/> (never blocks a click meant for whatever is
/// underneath); only the dismiss button itself accepts input — a toast, never a gating modal.</para>
///
/// <para><b>U14 (§11.14.14): the queue survives a quit.</b> This class was runtime-only until this
/// unit — <see cref="_pending"/>, the current line, its rank and its anchor all lived in memory
/// alone, so a player who quit with beats still queued lost them permanently (<see
/// cref="TutorialFlow.ConsumeFirstTouch"/> had already marked their ids fired, and that engine never
/// re-fires an id). <see cref="SnapshotForPersistence"/>/<see cref="RestoreFromPersistence"/> are the
/// fix — see their own docs — with <see cref="QueueChanged"/> as the hook <c>MainUi</c> uses to keep
/// <see cref="TutorialFlow"/>'s save file current every time this banner's own state actually
/// changes.</para>
/// </summary>
/// <summary>
/// U-T9-0 (§11.14.13): how much a line's moment is worth, so a loud night drops the right one.
///
/// <para>Measured over twelve seeds and ten days of <c>BaselinePlayer</c>: <b>day 4 lands four
/// course voices on eight of twelve seeds and five on the other four</b> — Act II, the first
/// attribution beat, the first fulfilled commission, the warrant ending at dawn, and on a third of
/// seeds the first hero death too. The banner's backlog caps at four. Before this rank existed the
/// queue dropped whatever arrived LAST, which on that night is most likely the proof — the one
/// sentence the whole course exists to deliver.</para>
///
/// <para>Two values, deliberately. A finer scale invites arguing about the middle; the only
/// distinction that has ever mattered here is "a tool explained itself" versus "the game just did
/// the thing it is about".</para>
/// </summary>
public enum MentorVoiceRank
{
    /// <summary>A tool, surface or mechanic explaining itself once — the first-touch tier. Valuable,
    /// re-readable in the Lessons book forever, and the right thing to lose on a crowded night.</summary>
    Lesson = 0,

    /// <summary>A beat on the sentence itself: the proof fired, a promise was kept, somebody died.
    /// These are the course, not its footnotes, and they outrank a tool tip for the screen.</summary>
    Act = 1,
}

public partial class MentorBanner : PanelContainer
{
    private Label _label = null!;
    private VBoxContainer? _body;

    /// <summary>U10 (§11.14.14): raised whenever <see cref="Show"/> or <see cref="Dismiss"/> changes
    /// what is actually on screen — a new line taking over, the queue draining into the next one, or
    /// the banner closing outright. <c>MainUi</c> hooks this exactly like <see
    /// cref="Panels.ForgePanel.MentorSpotlightChanged"/> (the one other place a mentor voice's own
    /// anchor could change independently of the tutorial's own tick), so <see
    /// cref="TutorialAnchorArbiter"/>'s next resolve — and therefore the overlay's own pulse — never
    /// lags a frame behind whatever this banner just started, or stopped, speaking. NOT raised by
    /// <see cref="Enqueue"/> alone: queuing a beat behind the current one changes nothing the player
    /// can see yet.</summary>
    public event Action? Changed;

    /// <summary>
    /// U14 (§11.14.14, the quit-with-lines-queued fix): raised whenever ANYTHING <see
    /// cref="SnapshotForPersistence"/> would read differently — every mutation of <see
    /// cref="_pending"/> or of the currently-shown line, which in practice means every <see
    /// cref="Show"/> and every <see cref="Dismiss"/> call, including the branch of <see
    /// cref="Show"/> that only enqueues (unlike <see cref="Changed"/>, which deliberately skips that
    /// branch because nothing ON SCREEN moved). <c>MainUi</c> hooks this to re-persist the snapshot
    /// immediately, the same "changed, so save now" discipline every other flag on <see
    /// cref="TutorialFlow"/> already follows — this is the other half of that discipline, for the ONE
    /// piece of "what the player is mid-lesson on" that used to live only in this class's own runtime
    /// fields.</summary>
    public event Action? QueueChanged;

    /// <summary>
    /// P2-ONBOARD-02 (§11.15): fixed footprint (px) of the docked box the banner card rests inside
    /// — sized generously against the longest lesson line this class had carried at the time (wrapped
    /// at <see cref="CardBodyWidth"/>, plus the Dismiss button) so <see cref="CenterContainer"/> never
    /// has to center a card bigger than its own box (the exact overflow <see cref="CardBodyWidth"/>'s
    /// own doc already fixed once, at the window level — this is the same guard one level down, at
    /// the dock's own box).
    ///
    /// <para><b>Corrected, measured (P2-ONBOARD-06, §11.15).</b> This doc used to claim that a card
    /// taller than the box "degrades... it overflows UPWARD, away from the drawer and the docket
    /// both, never sideways" — an assumption, never verified against a rendered frame.
    /// <see cref="CenterContainer"/> in fact centers a taller child SYMMETRICALLY: it overflows both
    /// the box's top AND bottom edges by half the excess each. Beat 0 (<c>TutorialFlow.FirstMorningBeatText</c>,
    /// five paragraphs — by far the longest line this class has ever carried) measured this directly:
    /// at the old 260px, its bottom half overflowed straight into <see cref="Ui.CompanionDock"/>'s
    /// own reserved footprint below AND clipped against the window's own bottom edge, with the
    /// Dismiss button rendered entirely off-screen. Raised alongside a wider <see
    /// cref="CardBodyWidth"/> (that field's own doc) — height alone could not clear beat 0 without
    /// pushing the box's own top past the header bar at this program's floor window size
    /// (1152×648), so some of the fix trades width for fewer, shorter lines instead. <see
    /// cref="PositionDock"/>'s own resting-position math (box center moves UP as this grows, box
    /// bottom edge unchanged) is what makes a taller box the correct direction, not a coincidence —
    /// re-measured against a rendered frame after the change, not assumed from the math alone.</para>
    /// </summary>
    private const float DockWidth = 640f;

    private const float DockHeight = 500f;

    /// <summary>Gap (px) kept between the docked box's resting edge and the window edge it sits
    /// against — the same order of magnitude <see cref="Ui.CompanionDock"/>'s own <c>Margin</c> uses
    /// for its bottom-left chip, so the two docked HUD elements read as one visual family.</summary>
    private const float DockMargin = 16f;

    /// <summary>Fixed card body width — see the "MentorBannerBody" node built in <see cref="Build"/>
    /// below (the WholeGameSweepTests overflow fix); pulled out to a named constant now that
    /// <see cref="DockWidth"/> needs to stay wider than it.
    ///
    /// <para>Widened alongside <see cref="DockHeight"/> (P2-ONBOARD-06, §11.15): beat 0's own five
    /// paragraphs measured taller than even the raised <see cref="DockHeight"/> could clear at the
    /// old 440px wrap width, so this trades some of that extra height back for width — fewer, longer
    /// lines — rather than growing <see cref="DockHeight"/> alone toward the header bar above. At
    /// this program's floor window size (1152×648) the docked box rests at <see cref="DockMargin"/>..
    /// <c>DockMargin+DockWidth</c> = 16..656px, which is NOT clear of an open drawer (it starts at
    /// 552px) — <see cref="PositionDock"/> narrows both this and the box while one is open.</para>
    /// </summary>
    private const float CardBodyWidth = 600f;

    /// <summary>The narrowest the docked box is allowed to get beside an open drawer. Below this a
    /// lesson wraps into a column too tall for <see cref="DockHeight"/>; a window that small is
    /// under this program's own floor, and overlapping the drawer there is the lesser fault.</summary>
    private const float MinDockWidth = 360f;

    /// <summary>Inside a room, how far left of the window's centre line the card's right edge
    /// stops, so the smith standing in the doorway (bottom centre) is never under it.</summary>
    private const float RoomDoorClearance = 64f;

    /// <summary>Keeps the card off the screen without closing it: the line, its queue and
    /// <see cref="CanvasItem.Visible"/> are untouched, and the card is back the moment this clears.
    /// MainUi sets it while a minigame is on screen. A step finished mid-craft used to drop its
    /// lesson beside the anvil, on top of the lesson that teaches the craft.</summary>
    public bool HeldBack
    {
        get => !_dock.Visible;
        set => _dock.Visible = !value;
    }

    /// <summary>The docked box's current right edge in this control's own space — what a test (or a
    /// caller laying something out beside it) reads instead of re-deriving the width rule.</summary>
    public float DockRightEdge => _dock.OffsetRight;

    /// <summary>The shortest the docked box may be squeezed to when its top is clamped to the
    /// window — room for the portrait, a few lines and the Dismiss button.</summary>
    private const float MinDockHeight = 240f;

    /// <summary>The docked box's current top and bottom edges in this control's own space
    /// (y grows downward from the window's top).</summary>
    public float DockTopEdge => _dock.OffsetTop + Size.Y;

    /// <summary>The box's left edge in this control's space: <see cref="DockMargin"/> at rest, or
    /// just right of an objective card the lesson could not fit under (see <see cref="PositionDock"/>).</summary>
    public float DockLeftEdge { get; private set; } = DockMargin;

    /// <inheritdoc cref="DockTopEdge"/>
    public float DockBottomEdge => _dock.OffsetBottom + Size.Y;

    /// <summary>Extra clearance (px) kept between the docked box and whatever live rect it was moved
    /// to avoid — enough that the pulsing outline's own glow never touches the card.</summary>
    private const float AvoidGap = 24f;

    /// <summary>
    /// U36 (§11, R27): her portrait's edge length (px) — deliberately <c>TavernPanel</c>'s
    /// compact-card precedent (<c>PatronPortraitSize</c>/<c>LedgerModal.CardPortraitSize</c>, both
    /// 56px), not the full <see cref="UiKit.PortraitSize"/> (96px) every hero roster card uses.
    /// Two reasons, not one: the plan's own approach line asks for "a small portrait," and
    /// <see cref="DockHeight"/>/<see cref="CardBodyWidth"/> were already tuned to their present
    /// values against beat 0 — the five-paragraph cold-open line, the tallest text this card has
    /// ever carried — measured against a rendered frame with NO portrait above it (that constant's
    /// own doc). Adding height back on top of an already-maximal case is exactly the overflow this
    /// class's own history (P2-ONBOARD-02/06) twice had to fix after the fact; the smaller size
    /// costs little legibility at a glance and does not reopen it. A human visual pass once her real
    /// portrait lands is still owed, same as every other blind-tuned render in this project.
    /// </summary>
    private const float MentorPortraitSize = 56f;

    /// <summary>The fixed-size box the card centers inside — see <see cref="PositionDock"/>.</summary>
    private CenterContainer _dock = null!;

    /// <summary>Build the banner chrome once, hidden. Idempotent-guarded like every other
    /// code-built node on this project.</summary>
    public void Build()
    {
        if (_label is not null)
        {
            return;
        }

        Name = "MentorBanner";
        Visible = false;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        // This class IS a PanelContainer, so dropping the wood override alone is not enough — it
        // would simply fall back to the theme's own panel style, which is opaque too. Measured by
        // capturing a frame with a lesson up: the world was still a flat sheet. An explicit empty box
        // is the only thing that makes a FullRect PanelContainer draw nothing.
        AddThemeStyleboxOverride("panel", new StyleBoxEmpty());

        // P2-ONBOARD-02 (§11.15): a plain (non-Container) Control between this class's own
        // PanelContainer root and the docked box below — root, being a Container, forces ANY direct
        // Container child (a CenterContainer included) to fill its whole content rect regardless of
        // that child's own anchors/offsets. _stage exists purely to opt the box below OUT of that
        // forced fill, the identical "plain Control breaks the Container chain" technique
        // Ui.HeroesPanel's own manually-positioned split uses for the same reason.
        var stage = new Control { Name = "MentorBannerStage", MouseFilter = MouseFilterEnum.Ignore };
        stage.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(stage);

        // U16 (§11.14.14, "Bryn's banner covering nearly every first-opened panel"): this used to be
        // a FullRect CenterContainer, dead center of the whole screen — exactly where every panel's
        // own first-opened content also renders. P2-ONBOARD-02 docks it instead: a fixed
        // DockWidth x DockHeight box anchored to the one region nothing else on this screen claims
        // (see PositionDock's own doc for the full argument, including the P2-SCREEN-10 footprint
        // check that argument depends on). CenterContainer still does the actual centering WITHIN
        // that box, so a short line sits centered in a mostly-empty invisible box (MouseFilter.Ignore
        // on every layer above the card itself, so the empty space is never a dead-click trap) and a
        // long one grows toward the box's own edges exactly as it always did against the screen.
        _dock = new CenterContainer { Name = "MentorBannerDock", MouseFilter = MouseFilterEnum.Ignore };
        _dock.SetAnchorsPreset(LayoutPreset.BottomLeft);
        PositionDock(avoidPointerTarget: null); // resting position until the first live tick moves it
        stage.AddChild(_dock);

        // U-T9-12 (§11.14.13): the wood frame belongs on the CARD, not on this FullRect root.
        //
        // It used to be an override on the root itself, and `ui-frame-wood.png` is fully opaque at its
        // centre — measured (42, 36, 54, 255) — so every single lesson Bryn has ever spoken covered
        // the whole screen with a solid sheet until the player pressed "Got it". The docket lesson,
        // the pricing lesson, hold-or-sell, read-only-surfaces, quick-travel, the craft lessons — and
        // worst of all the PROOF, where the line explaining "that flash" hid the flash it was
        // explaining. A teacher who blanks the thing she is pointing at is not teaching.
        //
        // The root stays FullRect (the docked box still needs a full-window stage to anchor against)
        // and stays MouseFilter.Ignore, which was always the intent and is only now honest: a
        // transparent root means the controls a click passes through to are controls the player can
        // actually see.
        var card = UiKit.Card("MentorBannerCard");
        card.AddThemeStyleboxOverride("panel", GameTheme.PanelStyleWood());
        _dock.AddChild(card);

        // U-T2 Wave D fix (WholeGameSweepTests): an unconstrained Label under a CenterContainer
        // sizes to its own UNWRAPPED natural width before AutowrapMode ever gets a width to wrap
        // against — on the smallest content window (1152x648, the sweep's own floor) a full-
        // sentence lesson pushed the card far wider than the window, and CenterContainer happily
        // centers a child larger than itself, overflowing both edges and (via the resulting
        // mis-sized VBoxContainer) shoving the Dismiss button below the visible window entirely —
        // a dead click on the one control that gets the player OUT of the lesson. Same fixed-width
        // idiom CommissionBoard/RaidForecastBoard already use for their own modal cards.
        var body = new VBoxContainer { Name = "MentorBannerBody", CustomMinimumSize = new Vector2(CardBodyWidth, 0) };
        _body = body;
        card.AddChild(body);

        // U36 (§11, R27, "her lines arrive with a face"): a small portrait above her words, the
        // exact same null-tolerant mechanism every hero portrait card already uses
        // (UiKit.PortraitFrame -> ArtRect) — never a second resolution ladder invented just for
        // her. Requested at MentorPortraitSize (56px, see that constant's own doc for why not the
        // full UiKit.PortraitSize) — the literal size this control lays out at (CustomMinimumSize,
        // no TextureRect scale beyond the box itself) and the exact size
        // GameArt.Specs.Town.MentorSpecs declares for "mentor-bryn": art ships at draw size, never
        // a runtime Scale knob (the #471/#487 defect shape). Her portrait is committed art; if it
        // ever fails to resolve, ArtRect's existing WarnOnceOnArtMiss fires once and a loud
        // captioned placeholder renders in its place — never a silent gap.
        var portrait = UiKit.PortraitFrame(MentorVoice.PortraitId, MentorPortraitSize);
        portrait.Name = "MentorBannerPortrait";
        portrait.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        body.AddChild(portrait);

        _label = AddLabel(body, string.Empty);
        _label.Name = "MentorBannerText";
        _label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _label.CustomMinimumSize = new Vector2(CardBodyWidth, 0);

        var dismiss = AddButton(body, "MentorBannerDismiss", "Got it", Dismiss);
        dismiss.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
    }

    /// <summary>
    /// P2-ONBOARD-02 (§11.15): repositions <see cref="_dock"/>'s fixed box every tick <c>MainUi</c>
    /// calls this — cheap (a handful of float comparisons), and idempotent when nothing has moved.
    ///
    /// <para><b>Why bottom-left is the resting position, verified rather than assumed.</b> The
    /// drawer (<see cref="DrawerHost"/>) is right-anchored <see cref="DrawerHost.DrawerWidth"/>px
    /// wide, and every full-rect modal this class already draws above (<c>MainUi.BuildUi</c>'s
    /// comment, preserved above) is a <see cref="SurfaceRegion.FullScreenModal"/> sibling — so
    /// bottom-left is clear of the modals. It is NOT clear of an open drawer on a window narrower
    /// than 1256px, which is why <paramref name="drawerOpen"/> narrows the box. The one other surface that could have made that false
    /// is <see cref="Ui.CompanionDock"/>, which P2-SCREEN-10 already flagged: its own
    /// <see cref="SurfaceArbiter"/> claim is <see cref="SurfaceRegion.HudDock"/> with
    /// <c>OwnsScreen: false</c>, but that claim answers "does it own the SCREEN," not "does it own
    /// bottom-left PIXELS" — and it demonstrably does (its chip sits flush in that corner, and its
    /// card grows upward from it when expanded). <paramref name="reserveAboveBottom"/> is
    /// <c>MainUi</c> handing over that dock's own LIVE <see cref="Ui.CompanionDock.ReservedFootprintHeight"/>
    /// (read off its real <see cref="Ui.CompanionDock.IsExpanded"/> state, never a hand-assumed
    /// constant) — the box's resting bottom edge sits that far above the window's own bottom edge,
    /// so the two docked elements stack rather than collide, in either of the docket's two states.</para>
    ///
    /// <para><b>The pointer's own live target rect never gets a static answer</b> — a HUD anchor can
    /// be anywhere the tutorial or a lesson-rank voice currently points, including bottom-left
    /// itself (a tray button, the docket's own toggle). <paramref name="avoidPointerTarget"/> is
    /// <c>TutorialOverlay.PulsingTargetRect()</c>, and whenever it would <see cref="Rect2.Intersects"/>
    /// the box's resting position, the box is pushed straight UP, clear of that rect's own top edge
    /// plus <see cref="AvoidGap"/> — never sideways, since sideways is exactly where the drawer and
    /// the docket both already live. <see langword="null"/> (nothing is pulsing right now, or the
    /// current anchor is not a screen-space one) leaves the box at its resting position.</para>
    /// </summary>
    public void PositionDock(Rect2? avoidPointerTarget, float reserveAboveBottom = 0f, bool drawerOpen = false, Rect2? keepClearBelow = null, bool inRoom = false, Rect2? keepLeftOf = null)
    {
        var bottomY = Size.Y - DockMargin - reserveAboveBottom;
        var topY = bottomY - DockHeight;

        // The drawer is DrawerHost.DrawerWidth (600px) wide and right-anchored, so at this
        // program's floor window (1152px) it starts at x=552 — and this box rests at 16..656. The
        // "clear of the drawer by construction" claim this class carried was arithmetic nobody ran:
        // every lesson that fired with a drawer open covered its left 104px, the recipe icons and
        // the first tab included (seen on a rendered ForgeAnvil frame, 2027-01-01). While a drawer
        // is open the box and the card's wrap width both narrow to the space actually left of it,
        // trading width for a few more lines; on a window wide enough for both, nothing changes.
        var dockWidth = drawerOpen
            ? Mathf.Clamp(Size.X - DrawerHost.DrawerWidth - (2f * DockMargin), MinDockWidth, DockWidth)
            : DockWidth;

        // Seen in the running game, 2027-01-02: inside a room the centred card sat on the station
        // row — the first forge lesson ("walk up to a station and press E") covered the shelf, the
        // furnace, the bellows, the anvil and the smith. A room's stations stand in a band across the
        // middle of the view and the door is at the bottom centre, so in a room the card keeps to
        // the left of the door and rests on the box's bottom edge (see the end of this method).
        if (inRoom)
        {
            dockWidth = Mathf.Clamp((Size.X / 2f) - RoomDoorClearance - DockMargin, MinDockWidth, dockWidth);
        }

        // Seen in the running game, 2027-01-02, night 1: "Look at that line," said the lesson, from
        // on top of the line. When the caller names a card the lesson is about (the night ledger's),
        // the box stays in the free column to its left and rests on its bottom edge.
        var besideACard = keepLeftOf is { } beside
            && beside.Position.X - AvoidGap - DockMargin >= MinDockWidth;
        if (besideACard)
        {
            dockWidth = Mathf.Min(dockWidth, keepLeftOf!.Value.Position.X - AvoidGap - DockMargin);
        }

        var bodyWidth = dockWidth - (DockWidth - CardBodyWidth);
        // Build() calls this once for the resting position BEFORE the card body exists, so the
        // body is null on that first call and is sized by its own constructor instead.
        if (_body is not null && !Mathf.IsEqualApprox(_body.CustomMinimumSize.X, bodyWidth))
        {
            _body.CustomMinimumSize = new Vector2(bodyWidth, 0);
            _label.CustomMinimumSize = new Vector2(bodyWidth, 0);
        }

        if (avoidPointerTarget is { } rect && !besideACard)
        {
            var resting = new Rect2(DockMargin, topY, dockWidth, DockHeight);
            if (rect.Intersects(resting))
            {
                bottomY = Mathf.Min(bottomY, rect.Position.Y - AvoidGap);
                topY = bottomY - DockHeight;
            }
        }

        // The box is a fixed 500px tall and hangs from its bottom edge, so anything that lifts that
        // edge lifts the top with it — and nothing stopped the top leaving the window. With the
        // docket expanded the reserve is 316px: on the 648px floor window the box spanned
        // y=-184..316, its centre at y=66, and CenterContainer centres the card on that — so any
        // card taller than ~130px (portrait, text and button always are) was drawn off the top of
        // the screen. The avoid-target push did the same for a target in the left column. Clamp the
        // top to the window and let the box be shorter; if that leaves less than MinDockHeight, the
        // bottom edge gives way instead, because a lesson the player cannot read is the worse fault.
        if (topY < DockMargin)
        {
            topY = DockMargin;
            bottomY = Mathf.Max(bottomY, topY + MinDockHeight);
        }

        // Real-click playtest, 2027-01-01: on first forge entry the lesson sat over the objective
        // card's More / Again / Skip buttons — with a drawer open, MainUi parks that card in the SAME
        // top-left column this box lives in, and the centred card reached up into it (probe: 3 of 9
        // buttons unreachable, the pointer landing on MentorBannerBody). keepClearBelow is that card's
        // live rect: when it shares this box's columns, the box's top stops AvoidGap below it. Only
        // when the card still fits there — a lesson squeezed too short to read is the worse fault,
        // the same priority the window clamp above already takes.
        //
        // Live replay of the same first forge entry (no drawer open) showed that was not enough:
        // that lesson is taller than the space under the card, so the box kept its full height and
        // still covered the buttons. When it will not fit below, the box moves to the right of the
        // card instead, at full width, if the window has that room left of any open drawer and the
        // pointer's target is not there. Otherwise it stays where it was.
        var left = DockMargin;
        if (keepClearBelow is { } hud
            && hud.Position.X < DockMargin + dockWidth && DockMargin < hud.End.X
            && hud.Position.Y < bottomY && topY < hud.End.Y)
        {
            var ceiling = hud.End.Y + AvoidGap;
            var cardHeight = _dock.GetChildCount() > 0 && _dock.GetChild(0) is Control card
                ? card.GetCombinedMinimumSize().Y
                : 0f;
            var roomRight = Size.X - DockMargin - (drawerOpen ? DrawerHost.DrawerWidth : 0f) - (hud.End.X + AvoidGap);
            if (bottomY - ceiling >= Mathf.Max(cardHeight, 1f))
            {
                topY = ceiling;
            }
            else if (roomRight >= dockWidth
                && !(avoidPointerTarget is { } target
                     && target.Intersects(new Rect2(hud.End.X + AvoidGap, topY, dockWidth, bottomY - topY))))
            {
                // Never onto the thing the pointer is showing the player: that is worse than the card.
                left = hud.End.X + AvoidGap;
            }
        }

        // In a room the card rests on the bottom edge of the box instead of its centre: the box
        // shrinks to the card's own height, so the centring container has nowhere else to put it.
        if ((inRoom || besideACard) && _dock.GetChildCount() > 0 && _dock.GetChild(0) is Control roomCard)
        {
            topY = Mathf.Max(topY, bottomY - roomCard.GetCombinedMinimumSize().Y);
        }

        DockLeftEdge = left;
        _dock.OffsetLeft = left;
        _dock.OffsetRight = left + dockWidth;
        _dock.OffsetTop = topY - Size.Y;
        _dock.OffsetBottom = bottomY - Size.Y;
    }

    /// <summary>
    /// U10 (§11.14.14): the anchor a queued or currently-shown line carries alongside its text and
    /// rank — <see langword="null"/> means the beat deliberately declares no pointer (a plain text
    /// lesson, same as every call site before this unit). Cleared to <see langword="null"/> exactly
    /// when <see cref="Visible"/> goes false (see <see cref="Dismiss"/>), so a caller never has to
    /// separately check <see cref="Visible"/> before reading it — mirrors <see
    /// cref="Panels.ForgePanel.MentorSpotlight"/>'s own "non-null implies the banner backing it is up"
    /// contract, the one other place a mentor voice already pointed at something.
    /// </summary>
    public TutorialAnchor? CurrentAnchor { get; private set; }

    /// <summary>
    /// P2-ONBOARD-01 (§11.15): the <see cref="MentorVoiceRank"/> of whichever line is currently on
    /// screen — read alongside <see cref="CurrentAnchor"/> by <see
    /// cref="TutorialAnchorArbiter.Resolve"/> so a lesson-rank voice's own anchor never contends for
    /// the pulse (U46's rule, now structural rather than a caller's discipline to remember). Mirrors
    /// <see cref="_currentRank"/> exactly; exposed here because that field predates this unit and had
    /// no external reader until now. Stale (whatever rank last applied) while <see cref="Visible"/> is
    /// false — harmless, since every caller of this property first reads <see cref="CurrentAnchor"/>
    /// and finds it null, the same "no separate Visible check needed" contract that property's own doc
    /// already establishes.
    /// </summary>
    public MentorVoiceRank CurrentRank => _currentRank;

    /// <summary>
    /// Shows <paramref name="fired"/> (already-wrapped in Bryn's own voice, already-gated through
    /// <see cref="TutorialFlow.ConsumeFirstTouch"/> by the caller) — or does nothing when
    /// <paramref name="fired"/> is <see langword="null"/> (the lesson did not fire this call, per
    /// that engine's own once-ever contract).
    ///
    /// <para><b>The busy-guard used to DROP the second lesson, and this doc used to claim it
    /// "waits for a later call once the banner is free again". That was false, and the correction is
    /// the reason this method now holds a queue.</b> <see cref="TutorialFlow.ConsumeFirstTouch"/>
    /// marks an id fired and persists that BEFORE handing the copy here, so there is no later call:
    /// the id never fires again. What actually happened was that the second lesson lost its
    /// teachable moment — the one where the player has just done the thing it explains. (It was not
    /// lost from the game: <c>LessonsPanel</c> renders every id <c>FirstTouch.Fired</c> holds,
    /// forever. A lesson buried in a book the player has to go and open is worth a fraction of the
    /// same words arriving the instant they press the button, which is the whole premise of the
    /// first-touch tier existing at all.) Measured when this was found: of TWELVE call sites in
    /// <c>godot/scripts</c>, zero passed <paramref name="preempt"/>, and <c>ForgeMentorLessonsTests</c>
    /// carried a workaround comment for it ("free the banner slot for the mark-read lesson").</para>
    ///
    /// <para>So a lesson that arrives while the banner is busy is now QUEUED, and
    /// <see cref="Dismiss"/> drains it: the player's own "Got it" advances to the next one. Still no
    /// timer anywhere (law) — nothing appears or disappears except on a press.</para>
    ///
    /// <para><paramref name="preempt"/> (Wave D, generalized from the same insight ForgePanel's
    /// mark-read lesson needed in Wave B): lifts the busy-guard for a lesson whose own value
    /// outranks whatever generic orientation note happens to still be on screen. A currently-
    /// showing banner is ALWAYS an already-consumed lesson by construction — preempting it costs
    /// nothing the Lessons book has not already recorded permanently, it only reorders which of two
    /// lessons gets the screen first. Use for a SPECIFIC, actionable lesson (e.g. a live dilemma, or
    /// the lesson belonging to an act the player just performed) that can collide with a more
    /// generic "here is what this screen is" note fired moments earlier — not a default. With the
    /// queue in place the displaced note is not discarded either: it goes to the FRONT of the queue
    /// and is the next thing "Got it" shows.</para>
    ///
    /// <para>Returns whether <paramref name="fired"/> went on screen right now. A <see
    /// langword="false"/> return with a non-null <paramref name="fired"/> means queued, not dropped —
    /// callers that branch on it (<c>ForgePanel</c>'s material-ceiling/mark-read pair) still read
    /// correctly, since "did this one get the screen" is exactly the question they ask.</para>
    ///
    /// <para>U10 (§11.14.14): <paramref name="anchor"/> — the tutorial overlay's own pulse target
    /// while THIS line is on screen, or <see langword="null"/> (the default, and every call site
    /// before this unit) for a beat that deliberately speaks with no pointer. Travels with the line
    /// through the queue and back out again (see <see cref="CurrentAnchor"/>'s own doc) — the gap
    /// this unit closes: before it, only <c>ForgePanel</c>'s OWN separate one-slot banner could ever
    /// point at anything, so a lesson routed through THIS shared banner (five panels, plus Bryn's own
    /// station toast) could speak but never point.</para>
    /// </summary>
    public bool ShowFirstTouch(
        string? fired, bool preempt = false, MentorVoiceRank rank = MentorVoiceRank.Lesson, TutorialAnchor? anchor = null) =>
        fired is not null && Show(fired, preempt, rank, anchor);

    /// <summary>
    /// U4 (§11.14.14): the plain, non-gated half of <see cref="ShowFirstTouch"/> — same busy/
    /// preempt/queue rule, just for a caller that already knows it has something to say rather than
    /// one gating on <see cref="TutorialFlow.ConsumeFirstTouch"/>'s once-ever contract.
    ///
    /// <para>Exists because <c>MainUi.OnStationActivated</c>'s station router needed to show
    /// <see cref="MentorVoice.CurrentLesson"/> on EVERY press of Bryn's own station, not once ever
    /// — before this unit that call went through <c>ShowBellToast</c> instead (the four-second
    /// rejection banner), which truncated her longest lessons mid-sentence and rendered
    /// <c>TutorialFlow</c>'s <c>**bold**</c> markup as literal asterisks, since that toast path has
    /// no markup parser either. Both defects are fixed by routing through THIS banner instead: no
    /// timer (law), and <see cref="ObjectiveTracker.Plain"/> strips the emphasis here so no caller
    /// of either method has to remember to.</para>
    /// </summary>
    public bool Show(string line, bool preempt = false, MentorVoiceRank rank = MentorVoiceRank.Lesson, TutorialAnchor? anchor = null)
    {
        // Stripped once, here, rather than at each caller — the same markup-carrying strings
        // (TutorialFlow's TeachNote, quoted verbatim by MentorVoice.CurrentLesson) reach the CLI
        // too, where ** IS meaningful, so the sim/registry text itself must stay unchanged
        // (MentorVoice.Speak's own "never rewrites the line" contract). This is presentation-only,
        // the exact seam ObjectiveTracker's own doc already uses for the objective card.
        var plain = ObjectiveTracker.Plain(line);

        if (Visible && !preempt)
        {
            Enqueue(plain, rank, anchor);
            QueueChanged?.Invoke(); // U14: the backlog changed even though the screen did not
            return false;
        }

        if (Visible)
        {
            // Preempting: the note being displaced has already been consumed and would otherwise be
            // dropped, so it takes the front of its own rank band rather than the bin. Front, not
            // back: it was fired first and it is the more general of the two, so it reads better
            // after the specific one than buried behind whatever arrives later. Its own anchor
            // (U10) travels with it — a displaced line's pointer is exactly as much "already
            // consumed" as its text, never dropped on the floor while the text survives.
            Enqueue(_label.Text, _currentRank, CurrentAnchor, front: true);
        }

        _label.Text = plain;
        _currentRank = rank;
        CurrentAnchor = anchor; // U10: arrives with the line, same tick — see this property's own doc
        Visible = true;
        Changed?.Invoke(); // U10: same tick as the line/anchor above — see this event's own doc
        QueueChanged?.Invoke(); // U14: persist the new on-screen line (+ whatever it displaced)
        return true;
    }

    /// <summary>The banner's own "Got it" — never a timer, always the player's own press (law: no
    /// timers on decisions). Drains one queued lesson if any is waiting, so the press advances
    /// through the backlog instead of discarding it; only an empty queue closes the banner.
    ///
    /// <para>U10 (§11.14.14): <see cref="CurrentAnchor"/> travels with whichever line is now on
    /// screen — drained along with its own <c>Text</c>/<c>Rank</c> when the queue has one, or
    /// explicitly cleared to <see langword="null"/> when the banner actually closes. The clear is
    /// deliberate, not a leftover: it is what lets a caller read <see cref="CurrentAnchor"/> alone,
    /// with no separate <see cref="Visible"/> check, exactly the same contract <see
    /// cref="Panels.ForgePanel.MentorSpotlight"/> already established for its own dismiss.</para>
    /// </summary>
    public void Dismiss()
    {
        if (_pending.Count > 0)
        {
            (_label.Text, _currentRank, CurrentAnchor) = _pending[0];
            _pending.RemoveAt(0);
            Changed?.Invoke();
            QueueChanged?.Invoke(); // U14: the dismissed line is gone for good — persist that now
            return;
        }

        Visible = false;
        CurrentAnchor = null;
        Changed?.Invoke();
        QueueChanged?.Invoke(); // U14: nothing left at all — the next persisted snapshot must be empty
    }

    /// <summary>The line on screen right now, as shown (markup already stripped). Empty when the
    /// banner has never shown anything.</summary>
    public string CurrentLine => _label.Text;

    /// <summary>How many consumed-but-not-yet-shown lessons are waiting behind the current one.
    /// Test/inspection surface, the same idiom as <c>ForgePanel.LastFocusedSection</c>.</summary>
    public int PendingLessonCount => _pending.Count;

    /// <summary>
    /// U14 (§11.14.14): one line's full persisted shape — everything <see
    /// cref="SnapshotForPersistence"/>/<see cref="RestoreFromPersistence"/> round-trip through <see
    /// cref="TutorialFlow"/>'s own <c>user://tutorial_flow.json</c>. Plain data (<see
    /// cref="TutorialAnchor"/> is already Godot-free), so <c>System.Text.Json</c> serializes it with
    /// zero custom converters, the same contract that file's <c>FirstTouchFired</c> dictionary
    /// already relies on.
    /// </summary>
    public readonly record struct MentorBannerLine(string Text, MentorVoiceRank Rank, TutorialAnchor? Anchor);

    /// <summary>
    /// U14 (§11.14.14 defect): the fix for "quit the game with lines still queued, and those lessons
    /// are marked seen forever while the player never saw them." <see
    /// cref="TutorialFlow.ConsumeFirstTouch"/> marks an id FIRED — and persists that — the instant
    /// the game decides a lesson is due, well before this banner ever draws it; if the text then sits
    /// in <see cref="_pending"/> (or is still on screen, undismissed) when the process exits, the
    /// only remaining copy of it was runtime-only and vanished with the process, while the id stays
    /// permanently marked fired and can never fire again. This is the other half: everything the
    /// player has NOT yet dismissed — the current line, if <see cref="Visible"/>, followed by the
    /// whole backlog behind it, in EXACTLY the order <see cref="Dismiss"/> would walk them.
    ///
    /// <para>Deliberately keyed by CONTENT (this banner's own text/rank/anchor), never by the
    /// first-touch id <see cref="TutorialFlow.ConsumeFirstTouch"/> uses — this class owns no id and
    /// no <see cref="TutorialFlow"/> reference (class doc), and it does not need either: a line that
    /// has already been shown and dismissed is simply absent from <see cref="_pending"/> and is not
    /// the current line either, so it is absent HERE too. That absence is the whole anti-nag
    /// guarantee this snapshot depends on — there is no separate "shown" flag to get out of sync with
    /// "fired," because "shown" is exactly "no longer represented in this list."</para>
    /// </summary>
    public IReadOnlyList<MentorBannerLine> SnapshotForPersistence()
    {
        var lines = new List<MentorBannerLine>();
        if (Visible)
        {
            lines.Add(new MentorBannerLine(_label.Text, _currentRank, CurrentAnchor));
        }

        lines.AddRange(_pending.Select(p => new MentorBannerLine(p.Text, p.Rank, p.Anchor)));
        return lines;
    }

    /// <summary>
    /// U14: the boot-time inverse of <see cref="SnapshotForPersistence"/> — <c>MainUi</c> calls this
    /// once, right after <see cref="Build"/>, with whatever <see cref="TutorialFlow.Load"/> found on
    /// disk. The FIRST entry becomes the line on screen (exactly as if it had just been shown for
    /// real, <see langword="null"/> anchor and all) and every entry after it becomes the backlog, in
    /// order — a player who quit with several beats queued sees the SAME beats, in the SAME order, on
    /// their very next launch. A no-op for an empty snapshot, which is the ordinary case: most quits
    /// happen with nothing queued at all.
    ///
    /// <para>Fires neither <see cref="Changed"/> nor <see cref="QueueChanged"/> — nothing the player
    /// did caused this restore, and the very next HUD tick reads <see cref="CurrentAnchor"/> straight
    /// off this instance anyway (<see cref="TutorialAnchorArbiter"/> is pull-based, not event-driven,
    /// by its own contract), so there is no frame where a listener would need to react.</para>
    /// </summary>
    public void RestoreFromPersistence(IReadOnlyList<MentorBannerLine> lines)
    {
        if (lines.Count == 0)
        {
            return;
        }

        var first = lines[0];
        _label.Text = first.Text;
        _currentRank = first.Rank;
        CurrentAnchor = first.Anchor;
        Visible = true;

        _pending.Clear();
        for (var i = 1; i < lines.Count; i++)
        {
            _pending.Add((lines[i].Text, lines[i].Rank, lines[i].Anchor));
        }
    }

    /// <summary>Lessons consumed while the banner was busy, in the order they will be shown —
    /// highest <see cref="MentorVoiceRank"/> first, insertion order within a rank. U10 (§11.14.14):
    /// each entry now carries its OWN <see cref="TutorialAnchor"/> (or <see langword="null"/>)
    /// alongside its text and rank, so a beat's words and its pointer arrive and leave together —
    /// see <see cref="CurrentAnchor"/>'s own doc for why this was the whole point of the unit.</summary>
    private readonly List<(string Text, MentorVoiceRank Rank, TutorialAnchor? Anchor)> _pending = new();

    /// <summary>The rank of whatever is on screen right now, so a preempted line re-enters the queue
    /// at its own rank rather than being demoted by the act of being displaced.</summary>
    private MentorVoiceRank _currentRank = MentorVoiceRank.Lesson;

    /// <summary>Ceiling on the backlog. Four is a deliberate, low number: a player facing a fifth
    /// stacked lesson is being lectured, not taught, and every one of them is still readable in the
    /// Lessons book — so past this point dropping is the kinder failure. What CHANGED in U-T9-0 is
    /// not the number but which line gets dropped when it is reached (see <see cref="Enqueue"/>).
    ///
    /// <para><b>The cap is reachable, and that is measured, not theoretical.</b> A twelve-seed,
    /// ten-day <c>BaselinePlayer</c> census counted the course voices that land on the same in-game
    /// day: <b>day 4 carries four on eight of twelve seeds and five on the other four</b> — Act II,
    /// the first attribution beat, the first fulfilled commission, the warrant's end at dawn, and on
    /// a third of seeds the first hero death as well. So the T9 course cannot treat the cap as an
    /// impossible edge, and a caller firing "in a batch" is not always a bug: sometimes the day
    /// genuinely is that loud. The other half of the answer belongs to the acts themselves — a beat
    /// whose night is already full arms for tomorrow instead of queueing. <b>Landed in U29
    /// (§11.14.14, R21/R22)</b>: <see cref="TutorialFlow.ResolveTonightsActVoices"/> caps a night to
    /// two act-voices BEFORE a caller ever reaches this queue, so from U29 on this cap is reached by
    /// <see cref="MentorVoiceRank.Lesson"/> traffic only — the honest fix for a loud night was fewer
    /// voices, not a longer queue, and that fix now exists upstream of here.</para></summary>
    private const int MaxPendingLessons = 4;

    private void Enqueue(string lesson, MentorVoiceRank rank, TutorialAnchor? anchor, bool front = false)
    {
        // Same text twice would read as a stutter on consecutive presses. Cannot normally happen
        // (ConsumeFirstTouch is once-ever per id) but the queue should not be the thing that makes
        // it possible if two ids ever share copy.
        if (lesson == string.Empty || _pending.Any(p => p.Text == lesson))
        {
            return;
        }

        // U-T9-0: at the cap, drop the LOWEST-RANKED waiting line rather than refusing the newest
        // arrival. Before this, a full queue silently dropped whatever came last — so on the
        // measured five-voice day 4 the line most likely to be lost was the one that arrived last,
        // and the course's most important sentence (the proof) is a late-evening beat. Refusing the
        // incoming line is only correct when the incoming line IS the least important one.
        if (_pending.Count >= MaxPendingLessons)
        {
            var weakest = _pending.Count - 1;
            for (var i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].Rank <= _pending[weakest].Rank)
                {
                    weakest = i;
                }
            }

            if (_pending[weakest].Rank >= rank)
            {
                return; // nothing waiting is weaker than what just arrived — the arrival yields
            }

            _pending.RemoveAt(weakest);
        }

        // Ordered by rank, insertion order preserved inside a rank. `front` means the front of this
        // line's OWN band, never ahead of a higher-ranked one waiting behind it.
        var at = 0;
        while (at < _pending.Count && _pending[at].Rank > rank)
        {
            at++;
        }

        if (!front)
        {
            while (at < _pending.Count && _pending[at].Rank == rank)
            {
                at++;
            }
        }

        _pending.Insert(at, (lesson, rank, anchor));
    }

    /// <summary>Same small local widget-builders every other code-built panel on this project
    /// carries (<c>SimPanel</c>/<c>CommissionBoard</c> precedent) — this class
    /// is a bare <see cref="PanelContainer"/>, not a <c>SimPanel</c>, so it does not inherit theirs.</summary>
    private static Label AddLabel(Node parent, string text)
    {
        var label = new Label { Text = text };
        parent.AddChild(label);
        return label;
    }

    private static Button AddButton(Node parent, string name, string text, Action onPressed)
    {
        var button = new Button { Name = name, Text = text };
        button.Pressed += onPressed;
        parent.AddChild(button);
        return button;
    }
}
