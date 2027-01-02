using System;
using System.Collections.Generic;
using System.Linq;
using GameSim.Advisor;
using GameSim.Classes;
using GameSim.Contracts;
using GameSim.Counter;
using GameSim.Drama;
using GameSim.Heroes;
using Godot;
using GodotClient.Town2d;
using GodotClient.Ui;

namespace GodotClient.Panels;

/// <summary>
/// The morning counter as one card (#1011 Wave 5): the customer and their words, the item, their
/// offer, and the three answers together. A pure render of <see cref="GameState.Counter"/>; every
/// button queues the sim's own counter action and the kernel stays the only gate
/// (<see cref="GameSim.Counter.CounterHandlers"/>).
///
/// <para>No live session shows the way to open one (Morning only). A live session shows the card:
/// before an offer, the shelved items this customer would buy; once one stands, the terms and the
/// answers. Today's walk-aways stay readable under it in either state (R8).</para>
///
/// <para>Embedded in <see cref="ShopPanel"/>, whose picked-item card calls <see cref="QueuePresent"/>
/// and <see cref="QueueSuggest"/> too, so an item this card leaves out can still be offered.</para>
/// </summary>
public partial class CounterPanel : SimPanel
{
    private Label? _feedback;
    private VBoxContainer? _body;
    private (int Day, DayPhase Phase, int Actions) _feedbackAt;

    /// <summary>When the bell was pressed on a standing offer. The question is on the card only while
    /// nothing has happened since, so an answered or changed offer never leaves it behind.</summary>
    private (int Day, DayPhase Phase, int Actions)? _leaveAskedAt;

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

    /// <summary>The price the player has typed against one standing offer, so a rebuilt card (the bell's
    /// question, a reopened drawer) never puts the customer's number back under "Name a price".</summary>
    private (int Day, HeroId Hero, ItemId Item, int Offer, int Price)? _namedPrice;

    /// <summary>The player chose to leave the customer and ring the bell anyway.</summary>
    public event Action? LeaveConfirmed;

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
        if (Moment != _feedbackAt)
        {
            SetCounterFeedback(string.Empty); // it confirmed an earlier action; something has happened since
        }

        Clear(_body!);

        // P2-SCREEN-27 (owner GPU capture, Shop drawer): used to render as ShopPanel's own bare
        // "CounterHeader" label, ahead of the shelf sections — a line describing THIS card,
        // sitting outside it, flush to the drawer edge between two real cards. Moved inside the
        // card it describes; see BuildCounterHeaderLine's own doc for the projection it mirrors.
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
        BuildSoldToday(state);
        BuildWalkedToday(state);

        // This panel is NESTED (ShopPanel puts it above the shelf sections), and SimPanel is a plain
        // Control — which is told nothing when a child's minimum size changes. Without this nudge the
        // enclosing VBoxContainer keeps reserving whatever height the FIRST build asked for, so a taller
        // refresh overflows into the sibling below and its buttons end up under the shelf drop-zones,
        // unclickable. See SimPanel._GetMinimumSize.
        UpdateMinimumSize();
    }

    /// <summary>
    /// Nobody is being served. In the morning: who is first in line and what they want, by the SAME
    /// <see cref="CounterForecast.Queue"/> projection <c>CounterHandlers.ApplyOpen</c> seats, so it can
    /// never name a different hero, beside the one button that serves them. Any other time: why the
    /// counter is empty and when that changes. One row, because the shelf below it has to fit too.
    /// </summary>
    private void BuildClosedState(GameState state)
    {
        if (state.Phase != DayPhase.Morning)
        {
            var closed = AddLabel(_body!, "The counter is closed. Next customers: morning.");
            closed.Name = "CounterClosedReason";
            closed.AddThemeColorOverride("font_color", GameTheme.TextDim);
            return;
        }

        var row = AddRow(_body!);
        if (FirstInLine(state) is { } first)
        {
            var want = first.Ask.WantSlot is { } slot ? $"wants {CounterHeaderSlotArticle(slot)}" : "is just browsing";
            var header = AddLabel(row, $"First at the counter: {first.Hero.Name} — {want}, {first.Ask.Gold}g on hand.");
            header.Name = "CounterHeader";
            header.AddThemeColorOverride("font_color", GameTheme.HeaderColor);
        }
        else
        {
            AddLabel(row, "Nobody is waiting this morning.");
        }

        // CounterHandlers.ApplyOpen takes this on any Morning with no live session, which is this branch.
        var open = AddButton(row, "OpenCounter", "Serve a customer", Verdict.Ok, OpenCounter);
        open.SizeFlagsVertical = SizeFlags.ShrinkCenter;
    }

    private static (Hero Hero, CounterAsk Ask)? FirstInLine(GameState state)
    {
        var queue = CounterForecast.Queue(state);
        return !queue.IsEmpty && state.Heroes.TryGetValue(queue[0].Hero.Value, out var hero) ? (hero, queue[0]) : null;
    }

    private void OpenCounter()
    {
        var action = new OpenCounterAction();
        Adapter!.Queue(action);
        SetCounterFeedback(Confirm(action, "Opened the counter"));
    }

    /// <summary>Stepping up to the counter in the shop serves the first in line, with no second press.
    /// Only when it can lead to a sale and has not already happened today: an open counter holds the
    /// day, so an empty shelf or a counter the player closed is left alone and the row says what is
    /// there instead.</summary>
    public void ServeIfWaiting()
    {
        if (Adapter?.CurrentState is { Phase: DayPhase.Morning, Counter: null } state
            && !state.Player.Shelf.IsEmpty && FirstInLine(state) is not null)
        {
            OpenCounter();
        }
    }

    /// <summary>Before the bell ends the morning on a customer whose offer stands, the card asks. True
    /// when it did, so the caller holds the bell. With no offer standing, or its item taken back off the
    /// shelf so that no answer is left to give, there is nothing to lose.</summary>
    public bool AskBeforeLeaving()
    {
        if (Adapter?.CurrentState is not { Counter: { Closed: false, Active: not null } counter } state
            || !OfferStands(counter)
            || state.Player.Shelf.All(e => e.Item != counter.Presented!.Value))
        {
            return false;
        }

        _leaveAskedAt = Moment;
        Refresh();
        return true;
    }

    private static bool OfferStands(CounterState counter) =>
        counter.Round > 0 && counter.StandingOfferGold is not null && counter.Presented is not null;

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

    private void BuildOpenSession(GameState state, CounterState counter)
    {
        var hero = counter.Active is { } activeId && state.Heroes.TryGetValue(activeId.Value, out var h) ? h : null;

        var card = Card("ActiveCustomerCard");
        _body!.AddChild(card);
        var body = new VBoxContainer();
        card.AddChild(body);

        if (hero is null)
        {
            // Active is null only once the queue is empty too, so closing is the one move left.
            AddLabel(body, "Nobody is waiting. Arrange your shelf, or close the counter.");
        }
        else
        {
            var offerStands = OfferStands(counter);
            BuildCustomer(body, state, counter, hero, offerStands);
            if (offerStands && _leaveAskedAt == Moment)
            {
                BuildLeaveQuestion(body, state, counter, hero);
                return;
            }

            if (offerStands)
            {
                BuildAnswer(body, state, counter, hero);
            }
            else
            {
                BuildOffers(body, state, hero);
            }

            BuildMeters(body, state, counter, hero);
        }

        // CounterHandlers.ApplyClose only ever rejects when Counter is null, never true here.
        var close = AddButton(body, "CloseCounter", "Close Counter", Verdict.Ok, () =>
        {
            var action = new CloseCounterAction();
            Adapter!.Queue(action);
            SetCounterFeedback(Confirm(action, "Closed the counter"));
        });
        close.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
    }

    /// <summary>How many shelved items the customer card offers directly; the shelf has the rest.</summary>
    private const int MaxCardPresents = 3;

    private static readonly Vector2 CustomerSize = new(72f, 96f);
    private static readonly Vector2 OfferedItemSize = new(48f, 48f);

    /// <summary>Who is at the counter and what they say: their want, or their reply and their price
    /// once an item has been offered. One speech bubble, never two.</summary>
    private void BuildCustomer(Control body, GameState state, CounterState counter, Hero hero, bool offerStands)
    {
        var row = AddRow(body);

        // U4: the same per-hero art the plaza uses, so this is provably the figure that walked in.
        var figure = new TextureRect
        {
            Name = "CustomerIcon",
            Texture = TownAssets2D.ForHero(hero.ClassId, hero.Id.Value),
            CustomMinimumSize = CustomerSize,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        row.AddChild(figure);

        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(column);
        var name = AddLabel(
            column, $"{hero.Name}, {ClassRegistry.Require(hero.ClassId).DisplayName}, {MoodHint(hero.MoodPermille)}");
        name.AddThemeColorOverride("font_color", GameTheme.HeaderColor);

        string speech;
        if (offerStands)
        {
            var reply = CustomerVoice.PresentReply(
                ShoppingVerdictKind.Buy, ItemName(counter.Presented!.Value), passReason: string.Empty);
            speech = $"{reply} I'd give {counter.StandingOfferGold}g.";
        }
        else
        {
            // P2-PEOPLE-25: a hero whose marked gear provably changed last night says so first.
            var want = CustomerVoice.WantLine(hero, state);
            speech = CustomerVoice.ThanksLine(hero, state) is { } thanks ? $"{thanks} {want}" : want;
        }

        column.AddChild(SpeechBubble(speech));
    }

    /// <summary>The item, their offer against the player's tag, and the three answers, each with the
    /// one line that says what it does. Replaces a paragraph that explained all three.</summary>
    private void BuildAnswer(Control body, GameState state, CounterState counter, Hero hero)
    {
        var presented = counter.Presented!.Value;
        var offer = counter.StandingOfferGold!.Value;

        var itemRow = AddRow(body);
        if (state.Items.TryGetValue(presented.Value, out var item))
        {
            itemRow.AddChild(ArtRect(
                IconRegistry.ItemArtId(item.RecipeId, item.Slot, item.Id.Value), OfferedItemSize,
                IconRegistry.Slot(item.Slot)));
        }

        var tag = state.Player.Shelf.FirstOrDefault(e => e.Item == presented)?.Price;
        var terms = AddLabel(itemRow, $"{ItemName(presented)}: {OfferAgainstTag(offer, tag)}");
        terms.Name = "CounterTerms";
        terms.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        terms.VerticalAlignment = VerticalAlignment.Center;
        terms.AddThemeFontSizeOverride("font_size", GameTheme.HudValueFontSize);

        // The shelf stays editable during a haggle. The sim refuses any answer about an item that has
        // left it (CounterHandlers.ApplyHaggle), so the buttons say so instead of taking the press.
        var legal = new Verdict(tag is not null, $"The {ItemName(presented)} is no longer on your shelf.");

        // U2's press cue sits on all three; the coin belongs to MarketLife2D, which sees the sale land.
        var answers = AddRow(body);
        AddAnswer(answers, "Accept", "Take the offer", $"sell at {offer}g", legal, QueueAccept);
        AddAnswer(answers, "HoldFirm", "Ask for more", AskForMoreLine(counter.PatienceRounds), legal, QueueHoldFirm);

        var priceRow = AddRow(body);
        var label = AddLabel(priceRow, "Your price");
        label.CustomMinimumSize = new Vector2(PriceLabelWidth, 0);
        label.VerticalAlignment = VerticalAlignment.Center;
        var named = _namedPrice is { } n && (n.Day, n.Hero, n.Item, n.Offer) == (state.Day, hero.Id, presented, offer) ? n.Price : offer;
        var price = AddPriceControls(priceRow, "CounterPrice", "CounterPrice", named, step: 1, max: Math.Max(1, hero.Gold));
        price.ValueChanged += value => _namedPrice = (state.Day, hero.Id, presented, offer, value);
        AddAnswer(answers, "Counter", "Name a price", "ends it; too high and they remember", legal, () => QueueCounter(price.Value));
    }

    /// <summary>The bell's question, in place of the three answers until it is settled. The cost it names
    /// is the sim's: closing drops the offer, and a hero who has not bought then shops both shelves, which
    /// is what <see cref="HeroForecast"/> answers.</summary>
    private void BuildLeaveQuestion(Control body, GameState state, CounterState counter, Hero hero)
    {
        var question = AddLabel(body, $"Leave {hero.Name} waiting?");
        question.Name = "LeaveQuestion";
        question.AddThemeFontSizeOverride("font_size", GameTheme.HudValueFontSize);
        AddLabel(
            body,
            $"Their {counter.StandingOfferGold}g offer for the {ItemName(counter.Presented!.Value)} ends. "
            + $"As the shelf stands, they would {InsteadOfTheOffer(state, hero)}.");

        var row = AddRow(body);
        var stay = AddButton(row, "StayWithCustomer", $"Stay with {hero.Name}", Verdict.Ok, () =>
        {
            _leaveAskedAt = null;
            Refresh();
        });
        stay.CustomMinimumSize = new Vector2(0, AnswerButtonHeight);
        stay.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        StylePrimary(stay);
        var leave = AddButton(row, "LeaveCustomer", "Leave and send them off", Verdict.Ok, () => LeaveConfirmed?.Invoke());
        leave.CustomMinimumSize = new Vector2(0, AnswerButtonHeight);
    }

    private static string InsteadOfTheOffer(GameState state, Hero hero)
    {
        var next = HeroForecast.ForShelfAsItStands(state, hero.Id);
        if (!next.WouldBuy)
        {
            return "buy no gear today";
        }

        return state.Player.Shelf.FirstOrDefault(e => next.FromPlayerShelf && e.Item == next.Item) is { } entry
            ? $"buy the {next.ItemName} off your shelf for {entry.Price}g"
            : "buy from the rival";
    }

    private const float PriceLabelWidth = 112f;

    private static string OfferAgainstTag(int offer, int? tag) => tag switch
    {
        null => "no longer on your shelf",
        { } t when offer < t => $"they offer {offer}g. Your tag: {t}g ({t - offer}g under).",
        { } t when offer == t => $"they offer {offer}g. Your tag: {t}g (the same).",
        { } t => $"they offer {offer}g. Your tag: {t}g ({offer - t}g over).",
    };

    private static string AskForMoreLine(int patience) => patience <= 1
        ? "they will walk out"
        : $"{patience} patience left";

    private void AddAnswer(Control row, string name, string verb, string consequence, Verdict verdict, Action pressed)
    {
        var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        row.AddChild(column);
        var button = AddButton(column, name, verb, verdict, () =>
        {
            GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);
            pressed();
        });
        button.CustomMinimumSize = new Vector2(0, AnswerButtonHeight);
        var line = AddLabel(column, consequence);
        line.Name = $"{name}Line";
        line.HorizontalAlignment = HorizontalAlignment.Center;
        line.AddThemeColorOverride("font_color", GameTheme.TextDim);
    }

    private const float AnswerButtonHeight = 40f;

    /// <summary>The shelved items this customer would buy, by the sim's own shopping answer, or the
    /// way to the forge when there are none. Anything else can still be offered from the shelf.</summary>
    private void BuildOffers(Control body, GameState state, Hero hero)
    {
        var fitting = state.Player.Shelf.Where(e => WouldBuy(state, hero, e)).Take(MaxCardPresents).ToList();
        if (fitting.Count == 0)
        {
            AddLabel(body, $"Nothing on your shelf suits {hero.Name}.");
            var forge = AddButton(
                body, "CounterForgeIt", $"Forge it, {hero.Name} waits", Verdict.Ok, () => OpenForgeRequested?.Invoke());
            forge.CustomMinimumSize = new Vector2(0, AnswerButtonHeight);
            StylePrimary(forge);
            return;
        }

        foreach (var entry in fitting)
        {
            var id = entry.Item;
            var item = state.Items[id.Value];
            var row = AddRow(body);
            row.AddChild(ArtRect(
                IconRegistry.ItemArtId(item.RecipeId, item.Slot, item.Id.Value), OfferedItemSize, IconRegistry.Slot(item.Slot)));
            var offer = AddButton(row, $"CardPresent_{id.Value}", $"Offer the {item.Name}", Verdict.Ok, () => QueuePresent(id));
            offer.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            AddButton(row, $"CardSuggest_{id.Value}", "Suggest", Verdict.Ok, () => QueueSuggest(id, item.Name));
        }

        var hint = AddLabel(body, "Offer asks their price. Suggest only raises their interest first.");
        hint.AddThemeColorOverride("font_color", GameTheme.TextDim);
    }

    /// <summary>Would this shelved item land as a genuine Buy if offered to this hero right now? The
    /// SAME <see cref="ShoppingAi.EvaluateItem"/> gate the sim applies, never a second guess at fit.</summary>
    private static bool WouldBuy(GameState state, Hero hero, ShelfEntry entry) =>
        state.Items.TryGetValue(entry.Item.Value, out var item)
        && ShoppingAi.EvaluateItem(hero, ClassRegistry.Require(hero.ClassId), item, entry.Price, state.Items).Kind
            == ShoppingVerdictKind.Buy;

    /// <summary>A presentational bucket over the sim's signed <see cref="Hero.MoodPermille"/> —
    /// branches on sign only (no derived arithmetic), invents no new action params.</summary>
    private static string MoodHint(int moodPermille) => moodPermille switch
    {
        > 0 => "warming to you",
        < 0 => "wary of you",
        _ => "neutral toward you",
    };

    /// <summary>Interest in five steps with a word, patience as pips, and the standing the sim really
    /// acts on. No raw permille and no round number (#1011 rule 4: a number only if the player can
    /// act on it).</summary>
    private static void BuildMeters(Control body, GameState state, CounterState counter, Hero hero)
    {
        var row = new HFlowContainer { Name = "CounterMeters" };
        body.AddChild(row);
        var steps = InterestSteps(counter.InterestPermille);
        row.AddChild(PipChip("Interest", steps, InterestWords.Length - 1, InterestWords[steps]));
        row.AddChild(PipChip("Patience", counter.PatienceRounds, WillingnessModel.InitialPatienceRounds, word: null));
        row.AddChild(HeroChips.StandingChip(hero.Id, state, hero.MoodPermille));
    }

    private static readonly string[] InterestWords =
        ["none yet", "curious", "interested", "keen", "very keen", "set on it"];

    /// <summary>The sim's 0 to <see cref="WillingnessModel.MaxInterestPermille"/> in five steps,
    /// rounded up so that any interest at all shows.</summary>
    private static int InterestSteps(int permille)
    {
        var top = InterestWords.Length - 1;
        var max = WillingnessModel.MaxInterestPermille;
        return Math.Clamp(((Math.Max(0, permille) * top) + max - 1) / max, 0, top);
    }

    /// <summary>A chip whose value is a row of pips: lit ones first, then empty ones.</summary>
    private static Control PipChip(string label, int lit, int total, string? word)
    {
        var chip = new PanelContainer { Name = $"StatChip{label}", MouseFilter = MouseFilterEnum.Ignore };
        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        chip.AddChild(row);
        row.AddChild(new Label { Text = label });
        for (var i = 0; i < total; i++)
        {
            row.AddChild(new ColorRect
            {
                Name = i < lit ? $"PipLit{i}" : $"PipEmpty{i}",
                Color = i < lit ? GameTheme.GoldColor : new Color(GameTheme.TextDim, 0.25f),
                CustomMinimumSize = PipSize,
                SizeFlagsVertical = SizeFlags.ShrinkCenter,
                MouseFilter = MouseFilterEnum.Ignore,
            });
        }

        if (word is not null)
        {
            row.AddChild(new Label { Text = word });
        }

        return chip;
    }

    private static readonly Vector2 PipSize = new(10f, 14f);

    /// <summary>The ONE seam the Present button (now on <see cref="ShopPanel"/>'s own shelf row —
    /// U8) AND this card's Offer button call (KTD-A) — queues the identical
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
        // the ONE seam every Offer button calls (KTD-A), so wiring it here covers them all.
        GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Click);

        var beforeCount = Adapter!.CurrentState.EventLog.Count;
        var action = new PresentItemAction(itemId);
        Adapter!.Queue(action);
        var newEvents = Adapter!.CurrentState.EventLog.Skip(beforeCount).ToList();

        if (newEvents.OfType<CustomerCountered>().Any())
        {
            SetCounterFeedback(string.Empty); // the card now says what they think and what they offer
            return;
        }

        string consequence;
        if (newEvents.OfType<CustomerWalked>().LastOrDefault() is { } walked)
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

        SetCounterFeedback(Confirm(action, $"Offered the {ItemName(itemId)} — {consequence}"));
    }

    /// <summary>Takes the standing offer, then names who is next. The sale itself is on the receipt line
    /// (<see cref="BuildSoldToday"/>), which outlives this confirmation.</summary>
    private void QueueAccept()
    {
        var beforeCount = Adapter!.CurrentState.EventLog.Count;

        var action = new HaggleResponseAction(HaggleResponseKind.Accept);
        Adapter!.Queue(action);

        var sold = Adapter!.CurrentState.EventLog.Skip(beforeCount).OfType<CounterSaleClosed>().Any();
        SetCounterFeedback(sold ? Confirm(action, $"Sale closed: {DescribeNextCustomer()}") : "No sale was made.");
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
        var before = Adapter!.CurrentState.Counter?.InterestPermille ?? 0;
        var heroName = Adapter!.CurrentState.Counter?.Active is { } activeId ? HeroName(activeId) : "the customer";

        var action = new SuggestItemAction(itemId);
        Adapter!.Queue(action);
        var after = Adapter!.CurrentState.Counter?.InterestPermille ?? before;
        if (before >= WillingnessModel.MaxInterestPermille)
        {
            SetCounterFeedback(Confirm(action, $"Suggested {itemName}: {heroName}'s interest is already as high as it goes"));
            return;
        }

        var interestRose = after > before;

        // Suggest never moves the offer on the table, only the next one. Say so, in words.
        var consequence = interestRose
            ? $"{heroName} is more interested. That lifts their next offer, not this one"
            : $"no change, {itemName} isn't what {heroName} needs right now";

        // Owner playtest ("interest went up but nothing happened lol"): give the meter movement a
        // voice. Derived from the SAME before/after delta above (the sim's own ApplySuggestBonus
        // already decided whether the upsell fit) — never a second guess at fit, so this can
        // never contradict the Interest chip in the same refresh.
        var reply = CustomerVoice.SuggestReply(itemName, interestRose);

        SetCounterFeedback(Confirm(action, $"{heroName}: \"{reply}\" Suggested {itemName}: {consequence}"));
    }

    private void QueueHoldFirm()
    {
        var offerBefore = Adapter!.CurrentState.Counter?.StandingOfferGold ?? 0;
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
        else if (Adapter!.CurrentState.Counter is { StandingOfferGold: { } newOffer })
        {
            // Either way: the next offer follows the tag, and the player may have lowered it.
            consequence = newOffer != offerBefore
                ? $"they went from {offerBefore}g to {newOffer}g"
                : $"they stay at {newOffer}g";
        }
        else
        {
            consequence = "no reaction yet — try again";
        }

        SetCounterFeedback(Confirm(action, $"Asked for more: {consequence}"));
    }

    /// <summary>Names the player's own price. It always closes the sale (ResolveCounter's three
    /// outcomes all do); what differs is how the customer remembers it.</summary>
    private void QueueCounter(int price)
    {
        var beforeCount = Adapter!.CurrentState.EventLog.Count;

        var action = new HaggleResponseAction(HaggleResponseKind.Counter, price);
        Adapter!.Queue(action);

        var newEvents = Adapter!.CurrentState.EventLog.Skip(beforeCount).ToList();
        string consequence;
        if (newEvents.OfType<CounterSaleClosed>().LastOrDefault() is { } closed)
        {
            var flavor = closed.Pinned
                ? "you read them exactly right — they're delighted"
                : closed.Fleeced
                    ? "but that price felt like a fleece — their goodwill dropped"
                    : "sale closed";
            consequence = $"{flavor}. {DescribeNextCustomer()}";

            // U25 (§11.14.14, KTD2): the counter's own dormant act — see
            // TutorialFlow.ConsumeFirstFleeceBeat's own doc. Fires once ever, after the sale
            // itself already closed, never a scold.
            if (closed.Fleeced && Tutorial?.ConsumeFirstFleeceBeat() is { } fleeceBeat)
            {
                Mentor?.Show(MentorVoice.Speak(fleeceBeat));
            }
        }
        else
        {
            consequence = "no reaction yet — try again";
        }

        SetCounterFeedback(Confirm(action, $"Named a price of {price}g — {consequence}"));
    }

    /// <summary>Today's receipt: what left the player's shop, who has it and what they paid, off the sim's
    /// own sale events, so it is still there after the customer and the morning are gone.</summary>
    private void BuildSoldToday(GameState state)
    {
        var sales = state.EventLog.Where(e => e.Day == state.Day).Select(e => e switch
        {
            CounterSaleClosed c => $"{ItemName(c.Item)} to {HeroName(c.Hero)} for {c.Price}g",
            ItemSold { FromPlayerShop: true } s => $"{ItemName(s.Item)} to {HeroName(s.Buyer)} for {s.Price}g",
            _ => null,
        }).OfType<string>().ToList();
        if (sales.Count == 0)
        {
            return;
        }

        var line = AddLabel(_body!, $"Sold today: {string.Join(", ", sales)}.");
        line.Name = "SoldToday";
        line.AddThemeColorOverride("font_color", GameTheme.GoldColor);
    }

    /// <summary>Today's <see cref="CustomerWalked"/> reasons (R8 prose half), in the customer's own
    /// words, kept under the card for the rest of the day.</summary>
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
            var line = AddLabel(_body!, $"{HeroName(walked.Hero)} left: \"{reply}\"");
            line.AddThemeColorOverride("font_color", GameTheme.RejectionColor);
        }
    }

    /// <summary>The customer's words: dark ink on paper, the only light surface on the card.</summary>
    private static Control SpeechBubble(string line)
    {
        var bubble = new PanelContainer { Name = "CustomerSpeech", MouseFilter = MouseFilterEnum.Ignore };
        var style = (StyleBoxFlat)GameTheme.PanelStyle().Duplicate();
        style.BgColor = PriceTag.Paper;
        bubble.AddThemeStyleboxOverride("panel", style);

        var label = AddLabel(bubble, line);
        label.AddThemeColorOverride("font_color", PriceTag.Ink);
        label.AddThemeFontSizeOverride("font_size", GameTheme.HudValueFontSize);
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

        _body = new VBoxContainer { Name = "CounterBody" };
        root.AddChild(_body);

        // Under the card, so a line that appears never moves the buttons being clicked. Hidden while
        // empty: a blank label still reserves a row.
        _feedback = AddLabel(root, string.Empty);
        _feedback.Name = "CounterFeedback";
        _feedback.Visible = false;
    }

    /// <summary>The one place this body's confirmation line changes — and the one place it is made
    /// visible.</summary>
    private void SetCounterFeedback(string text)
    {
        _feedback!.Text = text;
        _feedback.Visible = !string.IsNullOrEmpty(text);
        _feedbackAt = Moment;
        UpdateMinimumSize(); // see Refresh: a nested panel must tell its parent when it grows
    }
}
