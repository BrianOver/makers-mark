using System;
using System.Collections.Generic;
using System.Linq;
using GameSim.Classes;
using GameSim.Contracts;
using GameSim.Drama;
using GameSim.Heroes;
using Godot;
using GodotClient.Town2d;
using GodotClient.Ui;

namespace GodotClient.Panels;

/// <summary>
/// PA7 (plan 2026-07-21-002, PKD6/PKD8): the stepped Morning counter service played through real
/// UI — a pure render of <see cref="GameState.Counter"/> (PA3/PA4's sim state): meter chips are
/// the sim's own integers with NO local arithmetic, buttons queue the PA1 counter actions
/// VERBATIM, and the kernel stays the only real gate (this panel's <see cref="GateButton"/> calls
/// only MIRROR the sim's own legality checks — <see cref="GameSim.Counter.CounterHandlers"/>).
/// Embedded inside <see cref="ShopPanel"/> (whose own shelf list carries Present/Suggest — U8,
/// see this class's own remarks below) rather than its own MainUi drawer entry — working the
/// counter is part of running the shop, not a separate destination.
///
/// <para>Renders one of two shapes: no live session (<c>Counter is null</c> or already
/// <see cref="CounterState.Closed"/>) shows the "Open Counter" entry (Morning-only, mirroring
/// <see cref="OpenCounterAction"/>'s own CanHandle gate); a live session renders the active
/// customer card (class + a presentational mood-hint bucket over <see cref="Hero.MoodPermille"/>
/// — text only, no new action params), the Interest/Patience/Goodwill/Round meter chips, the
/// presented item and standing offer, the Accept/HoldFirm/Counter(+price)/CloseCounter controls,
/// and today's <see cref="CustomerWalked"/> reasons (R8 prose half). "No active customer" (queue
/// empty, player only arranging) is a valid, legibly-rendered state — async prep (the sibling
/// shelf sections) stays live throughout.</para>
///
/// <para>U8 (§11.12 plan, "shop counters identical and redundant — condense"): Present/Suggest
/// used to render HERE too, in <c>BuildShelfActions</c> — a second full iteration of <see
/// cref="GameSim.Contracts.PlayerState.Shelf"/> stacked directly above <see
/// cref="ShopPanel"/>'s own "Your Shelf" list, same item/icon/name/price, different buttons. That
/// method is gone; <see cref="QueuePresent"/> and <see cref="QueueSuggest"/> are now `public` so
/// <see cref="ShopPanel"/>'s single shelf list can call them directly, adding Present/Suggest onto
/// its OWN per-item row only while <see cref="CounterState.Active"/> is non-null (mirrors
/// <c>CounterHandlers.RequireActiveSession</c>) instead of building a second list to hold them.
/// </para>
/// </summary>
public partial class CounterPanel : SimPanel
{
    private Label? _feedback;
    private VBoxContainer? _body;

    /// <summary>P2-PEOPLE-21 ("Forge it — Torvald waits"): the counter's own discoverable route off
    /// an empty-shelf dead end — <see cref="ShelfCanServe"/> gates the button that raises this both
    /// directions, live, per hero. Bare event, the SAME shape <see cref="CampPanel.OpenForgeRequested"/>
    /// and <see cref="RaidForecastBoard.ForgeOneRequested"/> already use: <c>ShopPanel</c> forwards
    /// it (this panel is nested inside that one — PA7), <c>MainUi</c> wires the forward straight to
    /// <c>OpenPanel("Forge")</c>. No payload: the counter session (<see cref="CounterState.Active"/>)
    /// stays open across the navigation — <b>no timers on decisions</b> (THE-GAME.md §3.1, the day
    /// holds while the counter is open, so nothing here starts a countdown or frames a hurry) — so
    /// <see cref="ForgePanel"/> reads who is still waiting straight off live state instead of a
    /// snapshot this event would otherwise have to carry and could go stale the moment the counter
    /// advances. This is a route, never an order — <b>influence never orders</b>: the button opens
    /// the forge and names nothing to craft or charge, and the customer still decides at the present
    /// exactly as before.</summary>
    public event Action? OpenForgeRequested;

    /// <summary>U25 (§11.14.14, KTD2): the counter's own fleece dormant act needs a way to speak —
    /// set by <see cref="ShopPanel"/> right alongside its own <see cref="ShopPanel.Bind"/>-time
    /// re-wire (the same "hand the collaborator in after construction" pattern that class's own
    /// Tutorial/Mentor pair already uses), since this panel is built and owned by <see
    /// cref="ShopPanel"/> rather than mounted directly by <c>MainUi</c>. Null-tolerant: a caller
    /// with no <see cref="Tutorial"/> wired (most existing tests) never fires the beat.</summary>
    public TutorialFlow? Tutorial { get; set; }

    /// <summary>The shared "Bryn speaks" banner (<see cref="MentorBanner"/>) — owned by
    /// <c>MainUi</c>, forwarded here alongside <see cref="Tutorial"/>.</summary>
    public MentorBanner? Mentor { get; set; }

    public override void _Ready() => EnsureBuilt();

    public override void Refresh()
    {
        EnsureBuilt();
        if (Adapter is null)
        {
            return;
        }

        var state = Adapter.CurrentState;
        Clear(_body!);

        // P2-SCREEN-27 (owner GPU capture, Shop drawer): used to render as ShopPanel's own bare
        // "CounterHeader" label, ahead of the shelf sections — a line describing THIS card,
        // sitting outside it, flush to the drawer edge between two real cards. Moved inside the
        // card it describes; see BuildCounterHeaderLine's own doc for the projection it mirrors.
        BuildCounterHeaderLine(state);

        if (state.Counter is not { Closed: false } counter)
        {
            BuildClosedState(state);
        }
        else
        {
            BuildOpenSession(state, counter);
        }

        // Rendered in EITHER branch (not only the open-session body): the customer who just
        // closed the session by walking (the last hero in queue) must still be legible here, not
        // only a customer who walked mid-session while others remain (R8 prose half).
        BuildWalkedToday(state);

        // This panel is NESTED (ShopPanel puts it above the shelf sections), and SimPanel is a plain
        // Control — which is told nothing when a child's minimum size changes. Without this nudge the
        // enclosing VBoxContainer keeps reserving whatever height the FIRST build asked for, so a taller
        // refresh overflows into the sibling below and its buttons end up under the shelf drop-zones,
        // unclickable. See SimPanel._GetMinimumSize.
        UpdateMinimumSize();
    }

    /// <summary>
    /// U1 (§11.11, "tomorrow's asks, in front of tonight's shelf"): a persistent, read-only line
    /// naming who the counter will seat FIRST and what they will ask for — the SAME <see
    /// cref="CounterForecast.Queue"/> projection <c>CounterHandlers.ApplyOpen</c> builds the
    /// instant the counter opens, so this can never name a different hero than the one who
    /// actually sits down (U1 test 7). Morning-only, mirroring <c>ActionLegality</c>'s own
    /// <c>OpenCounterAction</c> gate (sim/GameSim/Advisor/ActionLegality.cs:67 —
    /// <c>phase == DayPhase.Morning</c>) rather than asserting an independent rule: outside
    /// Morning the counter cannot open at all, so naming a "first customer" would be a fact about
    /// a phase the player cannot currently act on. Read-only — no verb here; the verb is the
    /// counter button (OpenCounter/Present/Suggest) already on this same card.
    ///
    /// <para>P2-SCREEN-27: originally <c>ShopPanel.BuildCounterHeaderSection</c>, rendering
    /// straight into <c>ShopPanel</c>'s own content column ahead of the shelf sections — a line
    /// ABOUT the counter, sitting flush to the drawer edge OUTSIDE the "COUNTER SERVICE" card it
    /// describes, between it and the shelf card below. Moved here so it draws inside that same
    /// card, right under its own header, same text and same Morning/queue-empty gate as before —
    /// only where it draws changed.</para>
    /// </summary>
    private void BuildCounterHeaderLine(GameState state)
    {
        if (state.Phase != DayPhase.Morning)
        {
            return;
        }

        var queue = CounterForecast.Queue(state);
        if (queue.IsEmpty)
        {
            return;
        }

        var first = queue[0];
        if (!state.Heroes.TryGetValue(first.Hero.Value, out var hero))
        {
            return;
        }

        var wantText = first.WantSlot is { } slot ? $"wants {CounterHeaderSlotArticle(slot)}" : "is just browsing";
        var header = AddLabel(_body!, $"First at the counter: {hero.Name} — {wantText}, {first.Gold}g on hand.");
        header.Name = "CounterHeader";
        header.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
    }

    /// <summary>Cosmetic slot phrasing for <see cref="BuildCounterHeaderLine"/> — mirrors
    /// <c>CustomerVoice.SlotArticle</c>'s wording (godot/scripts/ui/CustomerVoice.cs) without a
    /// second implementation of the WANT decision itself (that stays <see
    /// cref="CounterForecast.Wants"/> alone); this only turns an already-decided <see
    /// cref="ItemSlot"/> into English.</summary>
    private static string CounterHeaderSlotArticle(ItemSlot slot) => slot switch
    {
        ItemSlot.Weapon => "a weapon",
        ItemSlot.Shield => "a shield",
        ItemSlot.Armor => "some armor",
        ItemSlot.Trinket => "a trinket",
        _ => "some gear",
    };

    /// <summary>
    /// Owner ruling 2026-09-15 ("cut both — the banner AND the counter's closed-state body"):
    /// this used to render the "counter is quiet" label and the Open Counter button straight into
    /// <see cref="_body"/>, ~130px measured, sitting above <c>ShopPanel</c>'s Shelf/Unshelved
    /// sections — which by themselves already consume the Shop's whole 425px fold (measured,
    /// correcting the design doc's own "425 exactly" arithmetic, which had left no room for this
    /// body at ANY size). Folded the same way <c>ForgePanel</c> folds "What This Needs": collapsed
    /// by default, one press of "More" away.
    ///
    /// <para>Unlike that precedent the verb does NOT live in the disclosure header. A closed
    /// counter has no customer waiting and nothing at stake while it stays shut — folding it costs
    /// no player a decision they can no longer see the shape of (laws 3/7 are about a VERB's own
    /// cost, not a resting surface) — so the whole body, button included, is one deliberate click
    /// away rather than free-standing. Decision 2 ("price for the sale or the relationship") stays
    /// reachable, it is just no longer parked open in the Shop.</para>
    /// </summary>
    private void BuildClosedState(GameState state)
    {
        var section = UiKit.Disclosure("Counter Closed");
        _body!.AddChild(section.Root);
        section.Summary.Text = state.Phase == DayPhase.Morning
            ? "open it to serve today's customers"
            : "opens in the Morning";
        // SimPanel._GetMinimumSize's own documented hazard, retriggered: CounterPanel is a plain
        // Control nested as a SIBLING of ShopPanel's Shelf/Unshelved sections inside a
        // VBoxContainer, and a plain Control is never told when a child's minimum size changes.
        // The toggle flips section.Body.Visible internally (UiKit.Disclosure's own handler, wired
        // before this one), which changes CounterPanel's OWN combined minimum height — without
        // this nudge the enclosing VBox keeps reserving the COLLAPSED height, so "Open Counter"
        // renders past CounterPanel's old boundary and the shelf sections below swallow its
        // clicks. The exact historical bug this override exists for (see SimPanel.cs), retriggered
        // by a toggle instead of a Refresh.
        section.Toggle.Toggled += _ => UpdateMinimumSize();

        AddLabel(section.Body, "The counter is quiet — open it to serve this morning's customers.");
        // Real-click playtest, 2027-01-01: on day 1 customers are waiting, and the one verb that
        // serves them was behind "More". The button now sits in the section's header row, beside
        // the toggle: visible without unfolding, and no taller than the folded section was (the
        // 2026-09-15 ruling's concern was height, not the button). The body keeps the explanation.
        var open = AddButton(section.Header, "OpenCounter", "Open Counter", Verdict.Ok, () =>
        {
            var action = new OpenCounterAction();
            Adapter!.Queue(action);
            SetCounterFeedback(Confirm(action, "Opened the counter"));
        });
        // Mirrors CounterHandlers.ApplyOpen: Morning-only CanHandle, and rejects only while an
        // unclosed session is already live — which can't be true here (this branch only runs
        // when Counter is null or already Closed).
        GateButton(open, state.Phase == DayPhase.Morning, "The counter only opens in the Morning.");
        section.Header.MoveChild(open, section.Toggle.GetIndex()); // before the More toggle
    }

    private void BuildOpenSession(GameState state, CounterState counter)
    {
        var hero = counter.Active is { } activeId && state.Heroes.TryGetValue(activeId.Value, out var h) ? h : null;

        BuildActiveCustomerCard(state, hero);

        // Real-click playtest, 2027-01-01: after Present, the customer's offer and the Accept / Hold
        // Firm / Counter row sat at the bottom of the counter, past the meters and the desk — Accept
        // at y=1012 in a 648px window, so closing a sale meant a long scroll. Once an offer stands,
        // the offer, the customer's reply and the answer row come straight under the customer card.
        // Decision 2027-01-01 (reversible). Same controls, same names, only their order changes.
        var offerStands = counter.Active is not null && counter.StandingOfferGold is not null && counter.Presented is not null;
        if (offerStands)
        {
            BuildHaggleControls(counter, hero); // the answer first: it must fit the first screen
            BuildPresentedAndOffer(state, counter);
            BuildPresentReplyBubble(counter);
        }

        BuildNextStep(counter, hero);
        BuildMeters(state, counter, hero);
        BuildDesk(state, counter, hero);
        if (!offerStands)
        {
            BuildPresentedAndOffer(state, counter);
            BuildPresentReplyBubble(counter);
            // U8: Present/Suggest no longer render a second shelf list HERE — see QueuePresent/
            // QueueSuggest's own doc. ShopPanel's single shelf list calls them directly.
            BuildHaggleControls(counter, hero);
        }

        // CounterHandlers.ApplyClose only ever rejects when Counter is null — never true in this
        // branch — so CloseCounter is unconditionally legal here; no GateButton mirror needed.
        AddButton(_body!, "CloseCounter", "Close Counter", Verdict.Ok, () =>
        {
            var action = new CloseCounterAction();
            Adapter!.Queue(action);
            SetCounterFeedback(Confirm(action, "Closed the counter"));
        });
    }

    /// <summary>How many shelved items the customer card offers to present directly.</summary>
    private const int MaxCardPresents = 3;

    private void BuildActiveCustomerCard(GameState state, Hero? hero)
    {
        var card = Card("ActiveCustomerCard");
        _body!.AddChild(card);
        var cardBody = new VBoxContainer();
        card.AddChild(cardBody);

        if (hero is null)
        {
            AddLabel(cardBody, "No active customer — arranging stock between visits.");
            return;
        }

        var headerRow = AddRow(cardBody);
        // U4 (owner playtest 2026-08-15, "the hero buying at the counter didn't match the heroes
        // outside"): IconRegistry.Sprite(classId) resolves the retired class-only SVG contract
        // (superseded 2026-08-04, see gen_town_sprites.py:19-27) — every hero of a class rendered
        // identically here, and differently from the SAME hero's own body in the plaza. Route
        // through the same per-hero ladder Town2D.ReconcileHeroes uses so the counter customer is
        // provably the same figure the player saw walk in.
        var customerIcon = AddIcon(headerRow, TownAssets2D.ForHero(hero.ClassId, hero.Id.Value));
        customerIcon.Name = "CustomerIcon"; // test seam — the per-hero identity check (U4)
        var infoCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        headerRow.AddChild(infoCol);
        AddLabel(infoCol, $"{hero.Name} — {ClassRegistry.Require(hero.ClassId).DisplayName}");

        var moodRow = AddRow(infoCol);
        moodRow.AddChild(StatChip("Mood", MoodHint(hero.MoodPermille), MoodTone(hero.MoodPermille)));

        // P2-PEOPLE-25 ("the customer thanks you before they ask"): a hero wearing a marked item
        // that PROVABLY changed last night's outcome (CustomerVoice.ThanksLine — LethalSave/
        // BreakpointClear only, read off the sim's own AttributionBeatEvent log) opens with that,
        // before the stated want below. Null is the common, honest case: no bubble, not a filler
        // "thanks for the goods."
        if (CustomerVoice.ThanksLine(hero, state) is { } thanks)
        {
            cardBody.AddChild(BuildSpeechBubble($"{hero.Name}: \"{thanks}\""));
        }

        // U2 (owner playtest, "unsure WHAt to do after"): the customer opens with a stated want,
        // derived read-only from the sim's own gear-gap query / EvaluateItem preview
        // (CustomerVoice.WantLine) — never a second rule set, so Present can never contradict what
        // is spoken here.
        cardBody.AddChild(BuildSpeechBubble($"{hero.Name}: \"{CustomerVoice.WantLine(hero, state)}\""));

        // Real-click playtest, 2027-01-01: the customer stated a want here, and the only Present
        // buttons were on the shelf rows further down the drawer — twenty wheel notches away. The
        // verb now sits right under the want, one button per shelved item (the first three; the
        // shelf rows keep the full list). Same QueuePresent seam as the shelf rows and the desk.
        var presentRow = new HFlowContainer { Name = "CardPresentRow" };
        foreach (var entry in state.Player.Shelf.Take(MaxCardPresents))
        {
            if (!state.Items.TryGetValue(entry.Item.Value, out var shelved))
            {
                continue;
            }

            var id = entry.Item;
            AddButton(presentRow, $"CardPresent_{id.Value}", $"Present {shelved.Name}", Verdict.Ok, () => QueuePresent(id));
        }

        if (presentRow.GetChildCount() > 0)
        {
            cardBody.AddChild(presentRow);
        }
        else
        {
            presentRow.QueueFree();
        }

        // P2-PEOPLE-21: the frame that named this gap (runs/shots-2026-09-13/Counter.png) showed a
        // customer stating a want over an empty shelf with nowhere to send the player — "present an
        // item from the shelf" when there is nothing to present. ShelfCanServe is the real fact
        // (not merely "the shelf is empty": a shelf stocked with the wrong slot, or priced past this
        // hero's own afford/upgrade gate, reads exactly the same dead end), checked both directions
        // — the button is gone the instant something on the shelf would actually land as a Buy.
        if (!ShelfCanServe(state, hero))
        {
            AddButton(cardBody, "CounterForgeIt", "Forge something for them", Verdict.Ok,
                () => OpenForgeRequested?.Invoke());
        }
    }

    /// <summary>P2-PEOPLE-21: is there anything on <see cref="PlayerState.Shelf"/> RIGHT NOW that
    /// would land as a genuine Buy if presented to this hero? Mirrors <see
    /// cref="GameSim.Drama.CounterForecast.Wants"/>'s own shelf-scan branch — the SAME
    /// <see cref="ShoppingAi.EvaluateItem"/> gate, never a second guess at fit — but answers a
    /// different question: <c>Wants</c> reports an EMPTY gear slot first even when nothing on the
    /// shelf could fill it, so it can't tell "the shelf is empty" from "the shelf is full and
    /// wrong." This can, which is exactly what deciding whether to send the player to the forge
    /// needs.</summary>
    private static bool ShelfCanServe(GameState state, Hero hero)
    {
        var heroClass = ClassRegistry.Require(hero.ClassId);
        foreach (var entry in state.Player.Shelf)
        {
            if (state.Items.TryGetValue(entry.Item.Value, out var item)
                && ShoppingAi.EvaluateItem(hero, heroClass, item, entry.Price, state.Items).Kind == ShoppingVerdictKind.Buy)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The customer's spoken reply once a round is actually open — a pure function of
    /// <see cref="CounterState.Round"/>/<see cref="CounterState.Presented"/>, which the sim only ever
    /// sets on a realized Buy verdict (a Pass never opens a round — <see cref="GameSim.Counter.CounterQueueSystem"/>).
    /// The Pass reply already renders via <see cref="BuildWalkedToday"/>'s own bubble, so this is
    /// Buy-only by construction and renders nothing before anything has been presented.</summary>
    private void BuildPresentReplyBubble(CounterState counter)
    {
        if (counter.Round <= 0 || counter.Presented is not { } presentedId || counter.Active is not { } activeId)
        {
            return;
        }

        var reply = CustomerVoice.PresentReply(ShoppingVerdictKind.Buy, ItemName(presentedId), passReason: string.Empty);
        _body!.AddChild(BuildSpeechBubble($"{HeroName(activeId)}: \"{reply}\""));
    }

    /// <summary>A presentational bucket over the sim's signed <see cref="Hero.MoodPermille"/> —
    /// branches on sign only (no derived arithmetic), invents no new action params.</summary>
    private static string MoodHint(int moodPermille) => moodPermille switch
    {
        > 0 => "warming to you",
        < 0 => "wary of you",
        _ => "neutral toward you",
    };

    private static UiKit.ChipTone MoodTone(int moodPermille) => moodPermille switch
    {
        > 0 => UiKit.ChipTone.Positive,
        < 0 => UiKit.ChipTone.Negative,
        _ => UiKit.ChipTone.Neutral,
    };

    /// <summary>
    /// Owner playtest ("person buying but really unsure WHAt to do after?"): states, in player
    /// words, what actually closes THIS sale — read BEFORE the player presses anything, every
    /// Refresh. There is no hidden interest threshold that closes a sale (Interest only ever
    /// widens the band a FUTURE round or presentment computes, per <c>HaggleResolver</c>/
    /// <c>WillingnessModel</c>); the sale closes only when the player presses Accept (takes the
    /// standing offer) or Counter (always closes, at the named price — <c>ResolveCounter</c>
    /// never rejects on price alone once it clears the afford/positive checks the button already
    /// gates on). Hold Firm is the one path that can end the sale WITHOUT a purchase: it burns a
    /// Patience round and the customer walks once that hits zero — the real "remaining gap" this
    /// panel can honestly report, so it is named here rather than an invented number.
    /// </summary>
    private void BuildNextStep(CounterState counter, Hero? hero)
    {
        string text;
        if (hero is null)
        {
            // PromoteActive only ever leaves Active null when the Queue is also empty (ApplyOpen/
            // Advance both derive Active from the queue head) — Close Counter is the only move left.
            text = "No customers waiting this morning — Close Counter when you're done arranging stock.";
        }
        else if (counter.StandingOfferGold is { } offer && counter.Presented is { } presentedId)
        {
            var word = counter.PatienceRounds == 1 ? "round" : "rounds";
            text = $"Next step: {hero.Name}'s standing offer is {offer}g for {ItemName(presentedId)}. " +
                   "Accept to close the sale now, Counter with your own price (always closes the deal — " +
                   $"for better or worse), or Hold Firm to push for more — {counter.PatienceRounds} " +
                   $"patience {word} left before {hero.Name} walks away with nothing bought.";
        }
        else
        {
            text = $"Next step: present an item from the shelf to {hero.Name} to open the negotiation " +
                   "(Suggest a fitting item first to raise their interest for a stronger opening offer).";
        }

        var label = AddLabel(_body!, text);
        label.Name = "CounterNextStep";
    }

    /// <summary>Interest/Patience/Standing/Round — the sim's own integers rendered 1:1, no
    /// UI-side arithmetic (CounterPanelTests pins this). Standing replaces the raw
    /// <see cref="CounterState.GoodwillPermille"/> reading this used to print (P2-ONBOARD-09):
    /// Goodwill is a per-session fleece-memory number nothing else reads for player-facing
    /// purposes, while the value that actually pays off — <see cref="RelationshipBands.For"/>,
    /// fed by <see cref="Hero.MoodPermille"/> and shelf purchases — is what
    /// <see cref="GameSim.Heroes.CommissionSystem"/>'s premium bonus and Bryn's own redemption
    /// beat (<c>TutorialFlow.RuleRevisedFactLanded</c>) both key on. Decision 2 ("price for the
    /// sale, or price for the relationship") only reads as a real choice if the counter names the
    /// fact the sim actually acts on, not an internal counter the player can't act on. Reuses
    /// <see cref="HeroChips.StandingChip"/> — the same chip HeroPanel/CampPanel already render for
    /// this hero, so the band is never toned or worded two different ways.</summary>
    private void BuildMeters(GameState state, CounterState counter, Hero? hero)
    {
        var row = AddRow(_body!);
        row.AddChild(StatChip("Interest", $"{counter.InterestPermille}",
            counter.InterestPermille > 0 ? UiKit.ChipTone.Positive : UiKit.ChipTone.Neutral));
        row.AddChild(StatChip("Patience", $"{counter.PatienceRounds}",
            counter.PatienceRounds <= 1 ? UiKit.ChipTone.Negative : UiKit.ChipTone.Neutral));
        if (hero is not null)
        {
            row.AddChild(HeroChips.StandingChip(hero.Id, state, hero.MoodPermille));
        }

        row.AddChild(StatChip("Round", $"{counter.Round}", UiKit.ChipTone.Accent));
    }

    /// <summary>
    /// U2 (plan 2026-07-28-002, design doc §B): the physical desk — drag an item from the shelf
    /// strip onto the counter mat to present it, click the customer's extended hand to accept,
    /// and read their posture/expression (mood bucket) plus a tapping foot (patience) instead of a
    /// chip row. Every gesture here routes into the SAME <see cref="QueuePresent"/>/
    /// <see cref="QueueAccept"/> seams the existing buttons call (KTD-A) — this is presentation
    /// ONLY, no new action, no changed seam signature.
    /// </summary>
    private void BuildDesk(GameState state, CounterState counter, Hero? hero)
    {
        var desk = new CounterDesk { Name = "CounterDesk" };
        _body!.AddChild(desk);

        // Mirrors CounterHandlers.RequireActiveSession (present) and ApplyHaggle's own rejection
        // (accept) verbatim — the SAME predicates BuildShelfActions/BuildHaggleControls gate their
        // buttons on, so the desk can never do something a real click could not.
        var canPresent = counter.Active is not null;
        var canAccept = counter.Active is not null && counter.Round > 0
            && counter.StandingOfferGold is not null && counter.Presented is not null;

        var shelf = new List<CounterDesk.ShelfIcon>();
        foreach (var entry in state.Player.Shelf)
        {
            if (state.Items.TryGetValue(entry.Item.Value, out var item))
            {
                shelf.Add(new CounterDesk.ShelfIcon(entry.Item.Value, item.Name, IconRegistry.Slot(item.Slot)));
            }
        }

        desk.SetShelf(shelf);
        desk.SetLegal(canPresent, canAccept);
        desk.SetCustomer(hero?.ClassId ?? string.Empty, hero?.Id.Value ?? 0, hero?.MoodPermille ?? 0, counter.PatienceRounds);
        desk.PresentRequested += itemId => QueuePresent(new ItemId(itemId));
        desk.AcceptRequested += QueueAccept;
    }

    /// <summary>The ONE seam the Present button (now on <see cref="ShopPanel"/>'s own shelf row —
    /// U8) AND the desk's drag-drop recogniser call (KTD-A) — queues the identical
    /// <see cref="PresentItemAction"/> either way, then reports what actually happened. Present is
    /// an <see cref="ActionTiming"/> immediate verb, so <see cref="CounterQueueSystem"/>'s resolve
    /// pass (internal — not cref-able from here) has ALREADY run (opened a round or walked the
    /// customer) by the time <see cref="SimAdapter.Queue"/> returns — read that off the fresh
    /// <see cref="CustomerCountered"/>/<see cref="CustomerWalked"/> events rather than assuming
    /// either outcome (owner playtest: a bare "Presented X" said nothing about which one
    /// happened). Public so <see cref="ShopPanel"/> can call it directly (U8) — it used to be
    /// reachable only through this panel's own now-deleted shelf list.</summary>
    public void QueuePresent(ItemId itemId)
    {
        // U2 (loud-failures-and-quiet-channels plan): CounterPanel had ZERO Cue.Play call sites —
        // this is press feedback for the panel's core verb, not the sale landing (MarketLife2D's
        // own EndJudging already covers a closed sale's Coin, for shelf AND stepped-counter sales
        // alike — see its remarks). Cue.Click is the "ordinary button press" cue its own doc
        // comment describes and had zero call sites anywhere until this unit. Unconditional,
        // queue-then-play, mirroring BountyPanel.OnPostPressed/LegendsWall's Honor button — this is
        // the ONE seam both the Present button and the desk's drag-drop recogniser call (KTD-A), so
        // wiring it here covers both entry points at once.
        GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);

        var beforeCount = Adapter!.CurrentState.EventLog.Count;
        var action = new PresentItemAction(itemId);
        Adapter!.Queue(action);
        var newEvents = Adapter!.CurrentState.EventLog.Skip(beforeCount).ToList();

        string consequence;
        if (newEvents.OfType<CustomerCountered>().LastOrDefault() is { } countered)
        {
            consequence = $"they're interested — standing offer {countered.OfferGold}g. Accept it, " +
                          "Counter with your own price, or Hold Firm for more";
        }
        else if (newEvents.OfType<CustomerWalked>().LastOrDefault() is { } walked)
        {
            // M2b: the same WalkReply seam the speech bubble uses (see BuildWalkedToday), read
            // against the settled post-action state — a walk moves the queue but never touches the
            // hero's gear, memories or gold, so the replay still reproduces the recorded refusal.
            var spoken = CustomerVoice.WalkReply(
                Adapter!.CurrentState, walked.Hero, walked.Item, walked.Reason);

            // A voiced refusal is punctuated as speech; the sim's own log prose stays parenthetical,
            // exactly as it read before M2b.
            consequence = spoken == walked.Reason
                ? $"{HeroName(walked.Hero)} passed ({spoken}) — {DescribeNextCustomer()}"
                : $"{HeroName(walked.Hero)} passed. \"{spoken}\" — {DescribeNextCustomer()}";
        }
        else
        {
            consequence = "no reaction yet — try again";
        }

        SetCounterFeedback(Confirm(action, $"Presented {ItemName(itemId)} — {consequence}"));
    }

    /// <summary>The ONE seam both the Accept button and the desk's handshake click call (KTD-A) —
    /// queues the identical Accept <see cref="HaggleResponseAction"/> either way, then names the
    /// sale it just closed (item, hero, price) and what the counter looks like next — Accept
    /// never rejects once <see cref="BuildHaggleControls"/>'s <c>legal</c> gate allows the press
    /// (the sim's Accept branch — internal, not cref-able from here — is unconditional once a
    /// standing offer exists).</summary>
    private void QueueAccept()
    {
        // U2: same press-feedback cue as QueuePresent (see its remarks) — the ONE seam both the
        // Accept button and the desk's handshake click call. Never Coin: the sale landing is
        // MarketLife2D.EndJudging's job, and playing it again here would double it on every sale.
        GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);

        var before = Adapter!.CurrentState.Counter;
        var itemName = before?.Presented is { } presentedId ? ItemName(presentedId) : "the item";
        var heroName = before?.Active is { } activeId ? HeroName(activeId) : "the customer";
        var offer = before?.StandingOfferGold ?? 0;

        var action = new HaggleResponseAction(HaggleResponseKind.Accept);
        Adapter!.Queue(action);

        SetCounterFeedback(Confirm(action, $"Sold {itemName} to {heroName} for {offer}g — {DescribeNextCustomer()}"));
    }

    /// <summary>Names what the counter looks like right after an action just resolved it — the
    /// shared "what's next" clause every closing/losing verb's consequence sentence ends on, so
    /// the player is never left staring at a changed number with no idea what to do with it.</summary>
    private string DescribeNextCustomer()
    {
        var counter = Adapter!.CurrentState.Counter;
        if (counter is null)
        {
            return "the counter is closed for the morning";
        }

        if (counter.Active is { } activeId)
        {
            return $"{HeroName(activeId)} is up next";
        }

        return counter.Closed
            ? "that was the last customer this morning"
            : "no one else is waiting — arranging stock only";
    }

    private void BuildPresentedAndOffer(GameState state, CounterState counter)
    {
        var row = AddRow(_body!);
        if (counter.Presented is { } presentedId && state.Items.TryGetValue(presentedId.Value, out var item))
        {
            row.AddChild(StatChip("Presented", item.Name));
        }
        else
        {
            AddLabel(row, "Nothing presented yet.");
        }

        row.AddChild(StatChip(
            "Standing Offer", counter.StandingOfferGold is { } offer ? $"{offer}g" : "—",
            counter.StandingOfferGold is not null ? UiKit.ChipTone.Accent : UiKit.ChipTone.Neutral));
    }

    /// <summary>The ONE seam the Suggest button (now on <see cref="ShopPanel"/>'s own shelf row —
    /// U8) calls — queues the identical <see cref="SuggestItemAction"/>, then names the interest
    /// swing (owner playtest: "hit suggest and interest went up but nothing happened lol" —
    /// Suggest never touches the CURRENT standing offer, only <see
    /// cref="CounterState.InterestPermille"/>, which the NEXT Present/HoldFirm reads; nothing
    /// visibly changing THIS round is correct behavior, so this says so rather than leaving a bare
    /// number to explain itself). Public so <see cref="ShopPanel"/> can call it directly — it used
    /// to be reachable only through this panel's own now-deleted shelf list.</summary>
    public void QueueSuggest(ItemId itemId, string itemName)
    {
        // Read the before-value off the LIVE state at press time (the caller no longer hands in
        // a closed-over CounterState snapshot — ShopPanel's row only knows the itemId/name).
        var before = Adapter!.CurrentState.Counter?.InterestPermille ?? 0;
        var heroName = Adapter!.CurrentState.Counter?.Active is { } activeId ? HeroName(activeId) : "the customer";

        var action = new SuggestItemAction(itemId);
        Adapter!.Queue(action);
        var after = Adapter!.CurrentState.Counter?.InterestPermille ?? before;
        var interestRose = after > before;

        var consequence = interestRose
            ? $"interest rose {before} to {after} — a stronger offer on the next round or " +
              "item, not this one"
            : $"interest held at {before} — {itemName} isn't what {heroName} needs right now";

        // Owner playtest ("interest went up but nothing happened lol"): give the meter movement a
        // voice. Derived from the SAME before/after delta above (the sim's own ApplySuggestBonus
        // already decided whether the upsell fit) — never a second guess at fit, so this can
        // never contradict the Interest chip in the same refresh.
        var reply = CustomerVoice.SuggestReply(itemName, interestRose);

        SetCounterFeedback(Confirm(action, $"Suggested {itemName} — {consequence} — {heroName}: \"{reply}\""));
    }

    private void BuildHaggleControls(CounterState counter, Hero? hero)
    {
        var section = Section("Haggle");
        _body!.AddChild(section.Root);

        // Mirrors CounterHandlers.ApplyHaggle's own rejection verbatim ("No standing offer to
        // respond to — present an item first.") — a round must be open with a live offer.
        var legal = counter.Active is not null && counter.Round > 0
            && counter.StandingOfferGold is not null && counter.Presented is not null;

        var row = AddRow(section.Body);
        const string noStandingOfferReason = "No standing offer to respond to — present an item first.";
        AddButton(row, "Accept", "Accept", new Verdict(legal, noStandingOfferReason), QueueAccept);

        AddButton(row, "HoldFirm", "Hold Firm", new Verdict(legal, noStandingOfferReason), () =>
        {
            // U2: same press-feedback cue as Present/Accept — Hold Firm has no closing outcome of
            // its own to acknowledge (a walk plays no cue either; CustomerWalked's own reveal stays
            // silent, same as before this unit), just the press itself.
            GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);

            var beforeCount = Adapter!.CurrentState.EventLog.Count;
            var action = new HaggleResponseAction(HaggleResponseKind.HoldFirm);
            Adapter!.Queue(action);
            var newEvents = Adapter!.CurrentState.EventLog.Skip(beforeCount).ToList();

            string consequence;
            if (newEvents.OfType<CustomerWalked>().LastOrDefault() is { } walked)
            {
                consequence = $"{HeroName(walked.Hero)}'s patience ran out and they walked away with " +
                              $"nothing bought — {DescribeNextCustomer()}";
            }
            else if (Adapter!.CurrentState.Counter is { StandingOfferGold: { } newOffer } after)
            {
                var word = after.PatienceRounds == 1 ? "round" : "rounds";
                consequence = $"they reconsider — new standing offer {newOffer}g " +
                              $"({after.PatienceRounds} patience {word} left)";
            }
            else
            {
                consequence = "no reaction yet — try again";
            }

            SetCounterFeedback(Confirm(action, $"Held firm — {consequence}"));
        });

        // U2 (design doc §B5): a coin stack you count out, not a SpinBox you type into — the SAME
        // seam either way (Counter reads priceStack.Value). Node name kept as "CounterPrice" so
        // nothing that looked it up by name needs to change, only its type.
        var maxPrice = hero?.Gold ?? 99999;
        var priceStack = new CoinStack
        {
            Name = "CounterPrice",
            MinValue = 1,
            MaxValue = Math.Max(1, maxPrice),
            Value = counter.StandingOfferGold ?? 1,
        };
        row.AddChild(priceStack);
        AddButton(row, "Counter", "Counter", new Verdict(legal, noStandingOfferReason), () =>
        {
            // U2 (loud-failures-and-quiet-channels plan): same press-feedback cue as Present/
            // Accept/Hold Firm — never Coin here either, for the same double-play reason QueueAccept
            // documents (MarketLife2D.EndJudging's own remarks: its Coin already covers a stepped
            // counter sale, same as a shelf sale).
            GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);

            // Counter always closes the sale once it clears the afford/positive checks GateButton
            // already mirrors (ResolveCounter's three outcomes — fleece, pin, plain — all call
            // CloseSale) — so unlike Hold Firm there is no "nothing happened" branch to report here.
            var before = Adapter!.CurrentState.Counter;
            var itemName = before?.Presented is { } presentedId ? ItemName(presentedId) : "the item";
            var heroName = before?.Active is { } activeId ? HeroName(activeId) : "the customer";
            var goodwillBefore = before?.GoodwillPermille ?? 0;
            var beforeCount = Adapter!.CurrentState.EventLog.Count;
            var price = priceStack.Value;

            var action = new HaggleResponseAction(HaggleResponseKind.Counter, price);
            Adapter!.Queue(action);

            var newEvents = Adapter!.CurrentState.EventLog.Skip(beforeCount).ToList();
            string consequence;
            if (newEvents.OfType<CounterSaleClosed>().LastOrDefault() is { } closed)
            {
                // Pinned is explicit on the event; a fleece isn't, so read it off the ONE field a
                // fleece actually moves (Goodwill drops — WillingnessModel.FleeceGoodwillPenaltyPermille,
                // internal, not cref-able from here) rather than re-deriving the ceiling ourselves.
                var goodwillAfter = Adapter!.CurrentState.Counter?.GoodwillPermille ?? goodwillBefore;
                var fleeced = !closed.Pinned && goodwillAfter < goodwillBefore;
                var flavor = closed.Pinned
                    ? "you read them exactly right — they're delighted"
                    : fleeced
                        ? "but that price felt like a fleece — their goodwill dropped"
                        : "sale closed";
                consequence = $"sold {itemName} to {heroName} for {closed.Price}g ({flavor}) — " +
                              DescribeNextCustomer();

                // U25 (§11.14.14, KTD2): the counter's own dormant act — see
                // TutorialFlow.ConsumeFirstFleeceBeat's own doc. Fires once ever, after the sale
                // itself already closed, never a scold.
                if (fleeced && Tutorial?.ConsumeFirstFleeceBeat() is { } fleeceBeat)
                {
                    Mentor?.Show(MentorVoice.Speak(fleeceBeat));
                }
            }
            else
            {
                consequence = "no reaction yet — try again";
            }

            SetCounterFeedback(Confirm(action, $"Countered at {price}g — {consequence}"));
        });
    }

    /// <summary>Today's <see cref="CustomerWalked"/> reasons (R8 prose half) — mirrors
    /// <see cref="ShopPanel"/>'s own <c>HeroPassedOnItem</c> rendering for the atomic path.
    /// U2: the reason is now the customer's own parting LINE, spoken in a speech bubble, rather
    /// than a plain log row — still a real <see cref="Label"/> underneath (RenderedText still
    /// finds the hero name and reason prose), just framed to read as speech.</summary>
    private void BuildWalkedToday(GameState state)
    {
        var walkedToday = state.EventLog.OfType<CustomerWalked>().Where(e => e.Day == state.Day).ToList();
        foreach (var walked in walkedToday)
        {
            // M2b: routed through the exhaustive PassReasonKind seam (CustomerVoice.WalkReply), which
            // re-derives the sim's own typed reason read-only and hands back walked.Reason verbatim
            // unless it can reproduce that exact refusal. The one reason it re-voices is the
            // storied-gear gate: a hero refusing to part with a piece of the player's old work says
            // so in their own words, because that refusal IS the item's promotion being felt.
            var reply = CustomerVoice.WalkReply(state, walked.Hero, walked.Item, walked.Reason);
            _body!.AddChild(BuildSpeechBubble($"{HeroName(walked.Hero)}: \"{reply}\""));
        }
    }

    /// <summary>A small speech-bubble-framed line — <see cref="GameTheme.PanelStyle"/>'s own
    /// duplicate-and-tweak idiom (see <c>UiKit.CompactChipStyle</c>), just re-bordered in
    /// <see cref="GameTheme.RejectionColor"/> so a walk-away reads as spoken rather than logged.</summary>
    private static Control BuildSpeechBubble(string line)
    {
        var bubble = new PanelContainer { Name = "WalkAwaySpeechBubble" };
        var style = (StyleBoxFlat)GameTheme.PanelStyle().Duplicate();
        style.BorderColor = GameTheme.RejectionColor;
        bubble.AddThemeStyleboxOverride("panel", style);

        var label = AddLabel(bubble, line);
        label.AddThemeColorOverride("font_color", GameTheme.RejectionColor);
        return bubble;
    }

    private void EnsureBuilt()
    {
        if (_body is not null)
        {
            return;
        }

        // U8 (§11.12 plan, owner screenshot finding — not a reported line, a screenshot showed
        // "…UNTER SERVICE"/"…terest 0"/"Standing Offer -…", the header and meter text truncated
        // on BOTH edges): unlike every OTHER section on this drawer (ShopPanel's "Your Shelf"/
        // "Unshelved Crafts"/"Rival Shelf" all wrap their rows in UiKit.Section/Card, which
        // inherit a themed PanelContainer stylebox — and its content margin — from the cascading
        // theme), this panel's header/meters/offer rows were added directly to a bare
        // VBoxContainer with NO stylebox and therefore NO content margin at all. DrawerHost's own
        // content slot hands every registered panel the FULL DrawerWidth with zero inset
        // (ApplySlide's own remarks: <c>_slot</c> is a sibling of the wood-bordered <c>_panel</c>,
        // deliberately NOT a PanelContainer child, specifically so it never gets an automatic
        // content-margin adjustment) — so THIS panel's flush-to-the-edge text is the one surface
        // with nothing standing between it and that raw edge. A MarginContainer is the exact fix
        // already used for this exact reason elsewhere (<c>NewGameSelect.BuildTitleScreen</c>'s
        // own "CardMargin", <c>MainUi.BuildSystemMenu</c>'s "SystemMenuMargin") — giving this
        // panel the same breathing room every other card-shaped surface already has.
        var margin = new MarginContainer { Name = "CounterMargin" };
        margin.SetAnchorsPreset(LayoutPreset.FullRect);
        margin.AddThemeConstantOverride("margin_left", GameTheme.Space16);
        margin.AddThemeConstantOverride("margin_right", GameTheme.Space16);
        margin.AddThemeConstantOverride("margin_top", GameTheme.Space8);
        margin.AddThemeConstantOverride("margin_bottom", GameTheme.Space8);
        AddChild(margin);

        var root = new VBoxContainer { Name = "CounterRoot" };
        margin.AddChild(root);

        _feedback = AddLabel(root, string.Empty);
        _feedback.Name = "CounterFeedback";
        // 481px re-lay (owner ruling 2026-09-14): an empty confirmation line still reserved a full
        // text row, and this body sits ABOVE the shop's shelf sections in a 425px drawer — 27px
        // that pushed the empty shelf slot (drag-to-shelve's drop target) past the fold by 8px.
        // Same Visible toggle ForgePanel's ForgeFeedback already uses (register #149); the line is
        // byte-identical the moment there is anything to confirm.
        _feedback.Visible = false;

        AddHeader(root, "COUNTER SERVICE");
        _body = new VBoxContainer { Name = "CounterBody" };
        root.AddChild(_body);
    }

    /// <summary>The one place this body's confirmation line changes — and the one place it is made
    /// visible. See <see cref="Build"/>'s note on why it starts hidden.</summary>
    private void SetCounterFeedback(string text)
    {
        _feedback!.Text = text;
        _feedback.Visible = !string.IsNullOrEmpty(text);
    }

    /// <summary>
    /// U2 (plan 2026-07-28-002, design doc §B5): the counter desk canvas — a shelf strip you can
    /// drag an item off of, a mat you drop it onto, the customer's extended hand you shake to
    /// accept, and the customer themselves (posture leaning/slumping by mood bucket, a foot
    /// tapping faster as patience drains). Every gesture is recognised entirely in here via the
    /// <c>GuiInput</c> C# EVENT (subscribed, not a <c>_GuiInput</c> override — the same idiom
    /// <c>AlchemyBrewPuzzle</c>'s BrewCanvas and <c>DrawerHost</c>'s dim veil use, so
    /// a headless test can drive the whole recogniser with
    /// <c>EmitSignal(Control.SignalName.GuiInput, ...)</c>) and every branch terminates in exactly
    /// one of the two public events below (KTD-A) — nothing here builds an action or touches the
    /// sim; the owning <see cref="CounterPanel"/> wires both events straight to the SAME
    /// <see cref="QueuePresent"/>/<see cref="QueueAccept"/> methods the existing buttons call.
    /// <see cref="Size"/> is seeded in the constructor (mirrors <c>BrewCanvas</c>) so the hit-tests
    /// have sane geometry even before a real container layout pass has run.
    /// </summary>
    private sealed partial class CounterDesk : Control
    {
        /// <summary>One shelf slot's identity + art, precomputed by the owner (the desk stays
        /// GameSim-shape-agnostic beyond the bare id — mirrors <c>BrewCanvas</c> taking plain
        /// reagent ints, not a domain enum).</summary>
        public readonly record struct ShelfIcon(int ItemId, string Name, Texture2D Icon);

        private const float ShelfIconSize = 28f;
        private const float ShelfStep = 34f;

        private static readonly Color MatIdle = new(0.18f, 0.16f, 0.20f, 0.55f);
        private static readonly Color MatHover = new(0.30f, 0.50f, 0.28f, 0.55f);
        private static readonly Color MatEdgeIdle = new(0.5f, 0.45f, 0.35f, 0.8f);
        private static readonly Color MatEdgeHover = new(0.55f, 0.9f, 0.5f);
        private static readonly Color HandLegal = new(0.85f, 0.7f, 0.35f);
        private static readonly Color HandIllegal = new(0.4f, 0.38f, 0.34f, 0.6f);
        private static readonly Color ShelfBg = new(0.20f, 0.18f, 0.24f, 0.85f);
        private static readonly Color ShelfEdge = new(0.6f, 0.55f, 0.4f, 0.8f);
        private static readonly Color FootColor = new(0.25f, 0.22f, 0.20f);

        /// <summary>Fires with the shelf item's id when a drag release lands on the mat — the
        /// recogniser's ONE present seam (KTD-A); the owner wires this to <c>QueuePresent</c>.</summary>
        public event Action<int>? PresentRequested;

        /// <summary>Fires on one decisive click of the handshake affordance — the recogniser's ONE
        /// accept seam (KTD-A); the owner wires this to <c>QueueAccept</c>.</summary>
        public event Action? AcceptRequested;

        private IReadOnlyList<ShelfIcon> _shelf = Array.Empty<ShelfIcon>();
        private bool _canPresent;
        private bool _canAccept;
        private string _classId = string.Empty;
        private int _heroId;
        private int _moodPermille;
        private int _patienceRounds = 3;

        private bool _dragging;
        private int _dragItemId = -1;
        private Vector2 _dragPos;

        private float _anim;
        private Texture2D? _customerTex;
        private string _customerTexFor = string.Empty;

        public CounterDesk()
        {
            Name = "CounterDesk";
            CustomMinimumSize = new Vector2(0, 150);
            Size = new Vector2(560, 150); // seeded real footprint — see type remarks
            SizeFlagsHorizontal = SizeFlags.ExpandFill;
            MouseFilter = MouseFilterEnum.Stop;
            // Subscribed (not a `_GuiInput` override) so a headless test can drive the whole
            // drag-to-present + handshake recogniser via EmitSignal(Control.SignalName.GuiInput, ...).
            GuiInput += OnGuiInput;
        }

        /// <summary>Bind this refresh's shelf contents (presentation only — never mutates the
        /// sim's actual shelf).</summary>
        public void SetShelf(IReadOnlyList<ShelfIcon> shelf)
        {
            _shelf = shelf;
            if (_dragging && _shelf.All(s => s.ItemId != _dragItemId))
            {
                // The shelf changed under an in-flight drag (e.g. a stale carried item sold out
                // from under it on reopen) — clear it so a stale release cannot fire a present.
                _dragging = false;
                _dragItemId = -1;
            }

            QueueRedraw();
        }

        /// <summary>Mirror the SAME legality predicates <see cref="ShopPanel"/>'s Present/Suggest
        /// row (U8) and <see cref="CounterPanel.BuildHaggleControls"/> gate their buttons on, so
        /// the desk can never fire something a disabled/absent button could not.</summary>
        public void SetLegal(bool canPresent, bool canAccept)
        {
            _canPresent = canPresent;
            _canAccept = canAccept;
            QueueRedraw();
        }

        /// <summary>Drive posture/expression from the sim's own <paramref name="moodPermille"/>
        /// bucket and a tapping foot from <paramref name="patienceRounds"/> — presentation only,
        /// read nowhere near <see cref="PresentRequested"/>/<see cref="AcceptRequested"/>.
        /// <paramref name="heroId"/> (U4) is the per-hero identity <see cref="CustomerTexture"/>
        /// resolves through — without it every hero of a class drew identically here.</summary>
        public void SetCustomer(string classId, int heroId, int moodPermille, int patienceRounds)
        {
            _classId = classId;
            _heroId = heroId;
            _moodPermille = moodPermille;
            _patienceRounds = patienceRounds;
            QueueRedraw();
        }

        // ── pure hit-tests (public: a headless test drives the recogniser's decision without a
        // mouse, exactly like CoinStack.DenominationAt/AlchemyBrewPuzzle.IsOverCauldron) ─────────

        private static Rect2 ShelfIconRect(int index) => new(6f + index * ShelfStep, 6f, ShelfIconSize, ShelfIconSize);

        /// <summary>Which shelf item (if any) sits at this LOCAL point.</summary>
        public int? ShelfItemIdAt(Vector2 localPos)
        {
            for (var i = 0; i < _shelf.Count; i++)
            {
                if (ShelfIconRect(i).HasPoint(localPos))
                {
                    return _shelf[i].ItemId;
                }
            }

            return null;
        }

        /// <summary>The counter mat rect — the SAME rect <c>_Draw</c> paints, so a drop lands
        /// exactly where the drawing says it will.</summary>
        private static Rect2 MatRect(Vector2 size) => new(size.X * 0.32f, size.Y - 92f, 130f, 78f);

        /// <summary>Pure hit-test: is this LOCAL point over the counter mat?</summary>
        public bool IsOverMat(Vector2 localPos) => Size.X > 0f && Size.Y > 0f && MatRect(Size).HasPoint(localPos);

        private static Rect2 HandshakeRect(Vector2 size) => new(size.X - 66f, size.Y - 66f, 50f, 50f);

        /// <summary>Pure hit-test for the customer's extended hand (the accept affordance).</summary>
        public bool IsOverHandshake(Vector2 localPos) => Size.X > 0f && Size.Y > 0f && HandshakeRect(Size).HasPoint(localPos);

        // ── the whole recogniser: every branch ends in PresentRequested or AcceptRequested ──────

        private void OnGuiInput(InputEvent @event)
        {
            switch (@event)
            {
                case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } down:
                {
                    if (_canPresent && ShelfItemIdAt(down.Position) is { } itemId)
                    {
                        _dragging = true;
                        _dragItemId = itemId;
                        _dragPos = down.Position;
                        QueueRedraw();
                    }
                    else if (_canAccept && IsOverHandshake(down.Position))
                    {
                        AcceptRequested?.Invoke(); // one decisive click — no drag needed
                    }

                    break;
                }

                case InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: false } up when _dragging:
                {
                    var itemId = _dragItemId;
                    var overMat = IsOverMat(up.Position);
                    _dragging = false;
                    _dragItemId = -1;
                    QueueRedraw();
                    if (overMat)
                    {
                        PresentRequested?.Invoke(itemId); // KTD-A: same seam the Present button calls
                    }
                    // else: dropped off-mat — shelved harmlessly, no action, no error state.

                    break;
                }

                case InputEventMouseMotion motion when _dragging:
                    _dragPos = motion.Position;
                    QueueRedraw();
                    break;
            }
        }

        /// <summary>Accumulated-delta-only animation clock (no wall-clock, no RNG) for the tapping
        /// foot — purely cosmetic, never read by <see cref="OnGuiInput"/>.</summary>
        public override void _Process(double delta)
        {
            _anim += (float)delta;
            QueueRedraw();
        }

        // ── drawing (primitives + the existing hero-sprite art — no new art, no SubViewport) ────

        public override void _Draw()
        {
            var size = Size;
            if (size.X <= 0f || size.Y <= 0f)
            {
                return;
            }

            DrawShelf(size);
            DrawMat(size);
            DrawHandshake(size);
            DrawCustomer(size);
            DrawCarriedItem();
        }

        private void DrawShelf(Vector2 size)
        {
            for (var i = 0; i < _shelf.Count; i++)
            {
                var rect = ShelfIconRect(i);
                DrawRect(rect, ShelfBg);
                DrawRect(rect, ShelfEdge, filled: false, width: 1f);

                if (_dragging && _shelf[i].ItemId == _dragItemId)
                {
                    continue; // carried — drawn following the cursor instead, see DrawCarriedItem
                }

                var icon = _shelf[i].Icon;
                if (icon is not null)
                {
                    var tint = _canPresent ? Colors.White : new Color(1f, 1f, 1f, 0.5f);
                    DrawTextureRect(icon, rect.Grow(-3f), false, tint);
                }
            }
        }

        private void DrawMat(Vector2 size)
        {
            var rect = MatRect(size);
            var hovered = _dragging && rect.HasPoint(_dragPos);
            DrawRect(rect, hovered ? MatHover : MatIdle);
            DrawRect(rect, hovered ? MatEdgeHover : MatEdgeIdle, filled: false, width: hovered ? 2.5f : 1.5f);

            var font = GetThemeDefaultFont();
            if (font is not null)
            {
                DrawString(
                    font, new Vector2(rect.Position.X + 6f, rect.Position.Y + rect.Size.Y / 2f), "present here",
                    HorizontalAlignment.Left, rect.Size.X - 12f, GetThemeDefaultFontSize());
            }
        }

        private void DrawHandshake(Vector2 size)
        {
            var rect = HandshakeRect(size);
            var color = _canAccept ? HandLegal : HandIllegal;
            DrawRect(rect, new Color(color, 0.25f));
            DrawRect(rect, color, filled: false, width: 2f);

            // A plain palm + three fingers — a primitive glyph, not generated art.
            var palm = rect.Grow(-10f);
            DrawRect(palm, color);
            for (var f = 0; f < 3; f++)
            {
                var fx = palm.Position.X + palm.Size.X * (0.2f + f * 0.3f);
                DrawLine(new Vector2(fx, palm.Position.Y), new Vector2(fx, palm.Position.Y - 8f), color, 3f);
            }
        }

        /// <summary>The customer figure: the same per-hero town body art (<see cref="TownAssets2D.ForHero"/>,
        /// never new art), leaned by mood bucket, over a foot that taps faster the lower
        /// <see cref="_patienceRounds"/> gets — plain dot-eyes + a mouth line bent by the same mood
        /// bucket for expression. Nothing here is read by <see cref="OnGuiInput"/>.</summary>
        private void DrawCustomer(Vector2 size)
        {
            if (string.IsNullOrEmpty(_classId))
            {
                return; // no active customer — the desk still shows shelf/mat, just no figure
            }

            var cx = size.X * 0.14f;
            var baseY = size.Y - 10f;

            var lean = _moodPermille switch
            {
                > 50 => -8f,  // leaning in, interested
                < -50 => 10f, // slumping away
                _ => 0f,
            };

            // Tapping foot: faster and wider the fewer patience rounds remain.
            var urgency = _patienceRounds switch { <= 1 => 1f, 2 => 0.5f, _ => 0.15f };
            var tapFreq = 2f + urgency * 6f;
            var tapSwing = 3f + urgency * 7f;
            var footX = cx + Mathf.Sin(_anim * tapFreq) * tapSwing;
            DrawRect(new Rect2(footX - 7f, baseY - 4f, 14f, 6f), FootColor);

            var tex = CustomerTexture();
            const float h = 64f;
            const float w = 40f;
            if (tex is not null)
            {
                DrawSetTransform(new Vector2(cx, baseY - h * 0.5f), Mathf.DegToRad(lean), Vector2.One);
                DrawTextureRect(tex, new Rect2(new Vector2(-w / 2f, -h / 2f), new Vector2(w, h)), false);
                DrawSetTransform(Vector2.Zero, 0f, Vector2.One);
            }
            else
            {
                DrawCircle(new Vector2(cx, baseY - h * 0.5f), w * 0.45f, new Color(0.5f, 0.45f, 0.55f));
            }

            // Expression: dot eyes + a mouth line bent by the same mood bucket.
            var faceY = baseY - h + 6f;
            DrawCircle(new Vector2(cx - 6f, faceY), 1.6f, Colors.Black);
            DrawCircle(new Vector2(cx + 6f, faceY), 1.6f, Colors.Black);
            var curve = _moodPermille switch { > 50 => 3f, < -50 => -3f, _ => 0f };
            DrawLine(new Vector2(cx - 5f, faceY + 7f - curve), new Vector2(cx, faceY + 8f + curve * 0.4f), Colors.Black, 1.4f);
            DrawLine(new Vector2(cx, faceY + 8f + curve * 0.4f), new Vector2(cx + 5f, faceY + 7f - curve), Colors.Black, 1.4f);
        }

        private void DrawCarriedItem()
        {
            if (!_dragging)
            {
                return;
            }

            var icon = _shelf.FirstOrDefault(s => s.ItemId == _dragItemId).Icon;
            if (icon is null)
            {
                return;
            }

            DrawTextureRect(icon, new Rect2(_dragPos - new Vector2(15f, 15f), new Vector2(30f, 30f)), false);
        }

        /// <summary>The customer figure: <see cref="TownAssets2D.ForHero"/>, the SAME per-hero
        /// ladder <c>Town2D.ReconcileHeroes</c> resolves the plaza body from — U4 (owner playtest,
        /// "the hero buying at the counter didn't match the heroes outside") replaced the old
        /// <see cref="IconRegistry.Sprite"/> class-only call, which drew every hero of a class
        /// identically. Cached on the (classId, heroId) pair so a redraw never re-resolves.</summary>
        private Texture2D? CustomerTexture()
        {
            if (string.IsNullOrEmpty(_classId))
            {
                return null;
            }

            var cacheKey = $"{_classId}:{_heroId}";
            if (_customerTexFor != cacheKey)
            {
                _customerTexFor = cacheKey;
                _customerTex = TownAssets2D.ForHero(_classId, _heroId);
            }

            return _customerTex;
        }
    }
}
