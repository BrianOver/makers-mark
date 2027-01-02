using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Advisor;
using GameSim.Classes;
using GameSim.Contracts;
using GameSim.Counter;
using GameSim.Drama;
using GameSim.Heroes;
using Godot;
using GodotClient.Ui;

namespace GodotClient.Panels;

/// <summary>
/// The storefront: the counter, then the shelf as one panel (#1011 Wave 5), then the
/// rival's stall, folded and read-only.
///
/// <para><b>The shelf panel.</b> Five slots, the crafts in the player's hands, and one card for the
/// picked item: its price with minus / plus around <see cref="SuggestedPrice.For"/>, and its buttons.
/// Only the picked item's controls exist, so <c>Stock_{id}</c>, <c>StockPrice_{id}</c>,
/// <c>Price_{id}</c>, <c>Unstock_{id}</c> and the rest are found for that item alone;
/// <c>ShelfCard_{id}</c> (a slot) and <c>UnshelvedCard_{id}</c> (a tile in hand) exist for every item,
/// and a click on either picks it.</para>
///
/// <para>Every gesture ends in the same public seam its button calls (KTD-A):
/// <see cref="PlaceOnShelf"/>, <see cref="RemoveFromShelf"/>, <see cref="Reprice"/>. The filters here
/// mirror the sim's own validation and never replace it. Which slot an item sits in is not a sim
/// fact, so no position ever reaches a seam.</para>
/// </summary>
public partial class ShopPanel : SimPanel
{
    /// <summary>Item-art tile edge length (px) for a shelf/craft/rival card.</summary>
    private const float ItemArtSize = 56f;

    /// <summary>Sane minimum width (px) for a card's info column (R7-class guard, mirrors
    /// <c>HeroesPanel.RosterCardSize</c>/<c>DepthsPanel.VenueTileSize</c>'s fixed-width technique):
    /// a multi-word item name (e.g. the rival catalog's "Soldier's Longsword") must keep enough
    /// room to wrap at word boundaries instead of mid-word, regardless of how much width its
    /// <see cref="ArtRect"/> sibling claims.</summary>
    private const float InfoColumnMinWidth = 180f;

    private Label? _feedback;
    private VBoxContainer? _content;
    private ScrollContainer? _scroll;

    /// <summary>What each living hero would buy as the shelf stands, by the sim's own shopping answer
    /// (<see cref="HeroForecast.ForShelfAsItStands"/>). Recomputed every refresh, so it can never lag
    /// a price change.</summary>
    private IReadOnlyList<(HeroId Hero, HeroShoppingForecast Answer)> _forecasts = [];

    /// <summary>When the confirmation line was written.</summary>
    private (int Day, DayPhase Phase, int Actions) _feedbackAt;

    /// <summary>The item the player picked, or null for the default (see <see cref="PickedItem"/>).</summary>
    private ItemId? _picked;

    /// <summary>Prices the player set on crafts still in hand, by item, kept across rebuilds and
    /// while another craft is picked.</summary>
    private readonly Dictionary<ItemId, int> _drafts = [];

    /// <summary>The picked card's price tag, so a rebuild can hand keyboard focus to its successor.</summary>
    private PriceTag? _priceTag;

    /// <summary>
    /// U-T2 Wave C (§11.14.4, Act II, "pricing as a decision" — dilemma #2): the live tutorial
    /// chain, wired by <c>MainUi</c> right after both this panel and <see cref="TutorialFlow"/> are
    /// built (same "needs more than just the adapter" precedent as <c>ForgePanel.Tutorial</c>,
    /// Wave B) — <see cref="Reprice"/> reads/writes it through <see cref="Mentor"/>. Null-tolerant:
    /// every call site checks before use, so a caller that never wires this (most existing tests)
    /// sees zero behavior change.
    /// </summary>
    public TutorialFlow? Tutorial { get; set; }

    /// <summary>P2-PEOPLE-21: forwards <see cref="CounterPanel.OpenForgeRequested"/>. The counter
    /// body is nested inside this panel (PA7, see <see cref="_counter"/>'s own doc) rather than
    /// mounted directly by <c>MainUi</c>, so the bare "open the forge" request needs one hop before
    /// <c>MainUi</c> can act on it — wired once in <see cref="EnsureBuilt"/> alongside <see
    /// cref="_counter"/>'s own construction.</summary>
    public event System.Action? OpenForgeRequested;

    /// <summary>The shared "Bryn speaks a first-touch lesson" banner (<see cref="MentorBanner"/>,
    /// Wave C) — owned by <c>MainUi</c> so it draws above whatever panel is open, wired in
    /// alongside <see cref="Tutorial"/>.</summary>
    public MentorBanner? Mentor { get; set; }

    /// <summary>U5: the provenance popup — a single instance reused across shelf/unshelved
    /// cards, self-contained (this unit's scope keeps MainUi untouched), added as the LAST child
    /// in <see cref="EnsureBuilt"/> so it draws over the shelf sections.</summary>
    private ProvenanceCard? _provenance;

    /// <summary>PA7: the stepped counter-service body — built once (a persistent sibling of
    /// <see cref="_content"/>, never re-created by <see cref="Clear"/>) and re-bound every
    /// <see cref="Refresh"/> so it always reflects the live <c>state.Counter</c> alongside the
    /// async-prep shelf sections below it (spec: "no active customer" is a valid state, and the
    /// existing shelf/reprice/unstock controls remain live throughout).</summary>
    private CounterPanel? _counter;

    /// <summary>Dev/receipt-only override, mirroring <c>LedgerModal</c>'s own <c>_devStagedState</c>
    /// idiom ("hand-built GameState, zero sim mutation"): null in every real session — only
    /// <see cref="Dev_ShowSampleUnshelvedTrinket"/>, reachable exclusively through
    /// <c>shot_harness.gd</c>'s <c>call()</c> bridge, ever sets it.</summary>
    private GameState? _devStagedState;

    public override void _Ready() => EnsureBuilt();

    /// <summary>Shrink-center a <see cref="StatChip"/> in a <see cref="VBoxContainer"/> info column
    /// (U5 fix): a <see cref="Control"/>'s default horizontal size flag (<c>Fill</c>) stretches it
    /// to the parent VBox's full cross-axis width regardless of the <c>Expand</c> flag, so on a
    /// wide window an info column that claims 1700px of leftover header-row space turned every
    /// price/atk/def chip into a 1700px bar. <see cref="SizeFlags.ShrinkBegin"/> hugs the chip to
    /// its own content, left-aligned under the name label above it.</summary>
    private static void AddChip(Control parent, Control chip)
    {
        chip.SizeFlagsHorizontal = SizeFlags.ShrinkBegin;
        parent.AddChild(chip);
    }

    public override void Refresh()
    {
        EnsureBuilt();
        if (Adapter is null)
        {
            return;
        }

        var state = _devStagedState ?? Adapter.CurrentState;
        _counter!.Bind(Adapter); // PA7: re-bind (idempotent) so the counter body tracks this tick
        // U25 (§11.14.14, KTD2): the counter's own fleece dormant act needs the SAME Tutorial/Mentor
        // collaborators this panel already carries — re-assigned every refresh (idempotent, same
        // precedent as Bind above) rather than once at construction, since ShopPanel's own
        // Tutorial/Mentor setters can be called after _counter already exists.
        _counter!.Tutorial = Tutorial;
        _counter!.Mentor = Mentor;
        // Changing a shelved item's price rebuilds this panel. Without this hand-over the tag lost
        // focus after the first typed digit, so "25" became "2".
        var typing = _priceTag is { } tag && IsInstanceValid(tag) && tag.IsInsideTree() && tag.HasFocus() ? tag : null;
        var focusedBox = IsInsideTree() && GetViewport().GuiGetFocusOwner() is ItemBox box && IsAncestorOf(box) ? box.Name : null;
        _priceTag = null;
        if (Moment != _feedbackAt)
        {
            SetShopFeedback(string.Empty); // it confirmed an earlier action; something has happened since
        }

        _feedback!.GetParent()?.RemoveChild(_feedback); // it lives in the shelf's title row, rebuilt below
        Clear(_content!);

        var passesToday = PassesToday(state);
        _forecasts = state.Heroes.Values.Where(h => h.Alive)
            .Select(h => (h.Id, HeroForecast.ForShelfAsItStands(state, h.Id)))
            .ToList();

        BuildShelfSection(state, passesToday);
        BuildRivalSection(state);

        if (typing is not null && _priceTag is { } next && next.Name == typing.Name && next.IsVisibleInTree())
        {
            next.ContinueTypingFrom(typing);
        }
        else if (focusedBox is not null
            && _content!.FindChild(focusedBox, recursive: true, owned: false) is ItemBox again && again.IsVisibleInTree())
        {
            again.GrabFocus(); // a keyboard player keeps their place after picking
        }
    }

    /// <summary>How the feedback line names an item: "the Buckler", never its internal id ("I1"),
    /// which is a sim key and means nothing to the player.</summary>
    private string ItemLabel(int itemId) =>
        Adapter?.CurrentState.Items.TryGetValue(itemId, out var item) == true && item is not null
            ? $"the {item.Name}"
            : "the item";

    /// <summary>The one place this panel's confirmation line changes and is made visible.</summary>
    private void SetShopFeedback(string text)
    {
        _feedback!.Text = text;
        _feedback.Visible = !string.IsNullOrEmpty(text);
        _feedbackAt = Moment;
    }

    /// <summary>The day's pass-reasons, grouped per item (R8/AE4 — the legible half).</summary>
    private static Dictionary<int, List<HeroPassedOnItem>> PassesToday(GameState state)
    {
        var passesToday = new Dictionary<int, List<HeroPassedOnItem>>();
        foreach (var gameEvent in state.EventLog)
        {
            if (gameEvent is HeroPassedOnItem pass && gameEvent.Day == state.Day)
            {
                if (!passesToday.TryGetValue(pass.Item.Value, out var list))
                {
                    passesToday[pass.Item.Value] = list = [];
                }

                list.Add(pass);
            }
        }

        return passesToday;
    }

    /// <summary>
    /// The whole shelf on one panel (#1011 Wave 5): five slots, the crafts in the player's hands, and
    /// one card for the picked item with its price and its buttons. Replaces a card per item, each
    /// with its own row of buttons ("Stock menu is confusing, rework").
    /// </summary>
    private void BuildShelfSection(GameState state, Dictionary<int, List<HeroPassedOnItem>> passesToday)
    {
        var section = Section("Your Shelf");
        _content!.AddChild(section.Root);

        // The confirmation shares the title's row. On a row of its own it pushed every button down
        // the first time it appeared, so the second click of a double press hit something else.
        var title = section.Body.GetChild<Label>(0);
        section.Body.RemoveChild(title);
        var titleRow = AddRow(section.Body);
        titleRow.AddChild(title);
        titleRow.AddChild(_feedback);

        var inHand = UnshelvedPlayerCrafts(state).OrderByDescending(i => i.Id.Value).ToList();
        var picked = PickedItem(state, inHand);

        BuildSlots(section.Body, state, picked);
        BuildNobodyWants(section.Body, state);
        BuildHandStrip(section.Body, state, inHand, picked);

        if (picked is not null)
        {
            var card = UiKit.Card("PickedItemCard");
            section.Body.AddChild(card);
            var body = new VBoxContainer();
            card.AddChild(body);
            if (state.Player.Shelf.FirstOrDefault(e => e.Item == picked.Id) is { } entry)
            {
                BuildShelvedCard(body, state, picked, entry);
            }
            else
            {
                BuildInHandCard(body, state, picked);
            }
        }

        BuildPassReasons(section.Body, state, passesToday);
    }

    /// <summary>The item the card shows: the one the player picked while it is still theirs to sell,
    /// else the newest craft in hand, else the last thing shelved, else nothing.</summary>
    private Item? PickedItem(GameState state, IReadOnlyList<Item> inHand)
    {
        if (_picked is { } id)
        {
            if (state.Player.Shelf.Any(e => e.Item == id) && state.Items.TryGetValue(id.Value, out var shelved))
            {
                return shelved;
            }

            if (inHand.FirstOrDefault(i => i.Id == id) is { } held)
            {
                return held;
            }

            _picked = null; // sold, worn or gone
        }

        if (inHand.Count > 0)
        {
            return inHand[0];
        }

        return state.Player.Shelf.LastOrDefault() is { } last ? state.Items[last.Item.Value] : null;
    }

    private void Pick(ItemId id)
    {
        _picked = id;
        Refresh();
    }

    /// <summary>Forwards <see cref="CounterPanel.LeaveConfirmed"/>: ring the bell, offer or not.</summary>
    public event Action? LeaveCounterConfirmed;

    /// <summary>See <see cref="CounterPanel.AskBeforeLeaving"/>. Scrolls to the top, where the question is.</summary>
    public bool AskBeforeLeavingCounter()
    {
        EnsureBuilt();
        if (!_counter!.AskBeforeLeaving())
        {
            return false;
        }

        _scroll!.ScrollVertical = 0;
        return true;
    }

    /// <summary>The player stepped up to the counter: see <see cref="CounterPanel.ServeIfWaiting"/>.
    /// Scrolls to the top, where the customer is.</summary>
    public void ServeAtCounter()
    {
        EnsureBuilt();
        _counter!.ServeIfWaiting();
        _scroll!.ScrollVertical = 0;
    }

    /// <summary>Opens the picker on one craft in the player's hands, priced and ready to shelve, and
    /// scrolls to it. Ignored when the item is not in hand (already shelved, sold or worn).</summary>
    public void FocusUnshelved(int itemId)
    {
        EnsureBuilt();
        if (Adapter is null || UnshelvedPlayerCrafts(Adapter.CurrentState).All(i => i.Id.Value != itemId))
        {
            return;
        }

        Pick(new ItemId(itemId));
        Callable.From(ScrollToPickedCard).CallDeferred(); // after the rebuilt rows have been laid out
    }

    private void ScrollToPickedCard()
    {
        if (_scroll is not null && _content?.FindChild("PickedItemCard", recursive: true, owned: false) is Control card)
        {
            _scroll.EnsureControlVisible(card);
        }
    }

    /// <summary>Rows of five slots. The sim has no shelf limit, so a full row opens another one
    /// rather than pretending the shelf is full.</summary>
    private void BuildSlots(Control parent, GameState state, Item? picked)
    {
        var shelf = state.Player.Shelf;
        var slotCount = ((shelf.Count / SlotsPerRow) + 1) * SlotsPerRow;
        HBoxContainer? row = null;
        for (var i = 0; i < slotCount; i++)
        {
            if (i % SlotsPerRow == 0)
            {
                row = AddRow(parent);
            }

            row!.AddChild(i < shelf.Count
                ? FilledSlot(state, shelf[i], picked?.Id == shelf[i].Item)
                : EmptySlot(i - shelf.Count));
        }
    }

    private ItemBox FilledSlot(GameState state, ShelfEntry entry, bool isPicked)
    {
        var item = state.Items[entry.Item.Value];
        var held = entry.EarmarkedFor is { } hero ? $", held for {HeroName(hero)}" : string.Empty;
        var slot = NewBox($"ShelfCard_{item.Id.Value}", new Vector2(SlotWidth, SlotHeight), isPicked);
        slot.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        var reasons = _forecasts.Where(f => f.Answer.FromPlayerShelf && f.Answer.Item == entry.Item)
            .Select(f => $"{HeroName(f.Hero)} ({f.Answer.Reason})").ToList();
        var wanted = reasons.Count > 0 ? $". Would buy it: {string.Join(", ", reasons)}" : string.Empty;
        slot.TooltipText = $"{item.Name}, {entry.Price}g{held}{wanted}";
        slot.PreviewText = item.Name;
        slot.Payload = () => new Godot.Collections.Dictionary { ["kind"] = ShelvedKind, ["itemId"] = item.Id.Value };
        slot.Clicked = () => Pick(item.Id);

        var column = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        slot.AddChild(column);
        column.AddChild(ItemArt(item));
        column.AddChild(ShelfEdgePrice(entry.Price));
        var buyers = BuyersOf(entry.Item);
        var buyer = new Label
        {
            Name = $"Buyer_{item.Id.Value}",
            Text = BuyerLine(buyers),
            HorizontalAlignment = HorizontalAlignment.Center,
            ClipText = true,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        buyer.AddThemeColorOverride("font_color", GameTheme.GoodColor);
        column.AddChild(buyer);
        return slot;
    }

    private ItemBox EmptySlot(int index)
    {
        var slot = NewBox($"EmptyShelfSlot_{index}", new Vector2(SlotWidth, SlotHeight), isPicked: false);
        slot.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        slot.TooltipText = "Empty. Click it, pick an item, set the price.";
        slot.Accepts = data => data.TryGetValue("kind", out var kind) && kind.AsString() == UnshelvedKind;
        slot.Drop = data => PlaceOnShelf(data["itemId"].AsInt32(), data["price"].AsInt32());
        slot.Clicked = PickForEmptySlot;

        var plus = new Label
        {
            Text = "+",
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        plus.AddThemeFontSizeOverride("font_size", GameTheme.TitleFontSize);
        plus.AddThemeColorOverride("font_color", GameTheme.TextDim);
        slot.AddChild(plus);
        return slot;
    }

    /// <summary>The living heroes who would buy this shelved item as the shelf stands.</summary>
    private List<string> BuyersOf(ItemId item) =>
        _forecasts.Where(f => f.Answer.FromPlayerShelf && f.Answer.Item == item).Select(f => HeroName(f.Hero)).ToList();

    /// <summary>"Torvald", or "Torvald +2" when more would buy it. A name too long for the slot is cut
    /// short before the count, so the count is never what gets lost.</summary>
    private static string BuyerLine(IReadOnlyList<string> buyers)
    {
        if (buyers.Count == 0)
        {
            return string.Empty;
        }

        var count = buyers.Count > 1 ? $" +{buyers.Count - 1}" : string.Empty;
        var name = buyers[0];
        while (name.Length > 1 && UiKit.WidestTextWidth([$"{name}{count}"], GameTheme.BodyFontSize) > BuyerTextWidth)
        {
            name = name.TrimEnd('…')[..^1].TrimEnd() + "…";
        }

        return name + count;
    }

    /// <summary>One line for the gear on the shelf that no hero would buy as it stands. The forecast
    /// covers ordinary gear shopping only, so a consumable or a piece that fills an accepted
    /// commission is left out: nobody has said they don't want those.</summary>
    private void BuildNobodyWants(Control parent, GameState state)
    {
        var unwantedEntries = state.Player.Shelf
            .Where(e => BuyersOf(e.Item).Count == 0
                && state.Items[e.Item.Value].Effect is null
                && CommissionHandlers.ForecastQueueFor(state, state.Items[e.Item.Value]) is null)
            .ToList();

        // Two pieces can share a name and only one of them be unwanted; the price tells them apart.
        var shared = state.Player.Shelf.GroupBy(e => state.Items[e.Item.Value].Name)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        string NameOf(ShelfEntry e)
        {
            var name = state.Items[e.Item.Value].Name;
            return shared.Contains(name) ? $"{name} at {e.Price}g" : name;
        }

        // Passed over for something better on the rival's shelf is not unwanted: face to face there is no
        // other shelf, and the same hero buys it.
        var takers = unwantedEntries.Select(e => (Entry: e, Hero: CounterTaker(state, e))).ToList();
        AddShelfNote(parent, "SellsAtTheCounter", "Would sell at the counter, not off the shelf",
            takers.Where(t => t.Hero is not null).Select(t => $"{NameOf(t.Entry)} ({t.Hero!.Name})"));
        AddShelfNote(parent, "NobodyWants", "As the shelf stands, nobody would buy",
            takers.Where(t => t.Hero is null).Select(t => NameOf(t.Entry)));
    }

    /// <summary>The first customer who would say yes to this piece at the counter, by the gate the counter
    /// itself applies (<see cref="ShoppingAi.EvaluateItem"/>): whoever is still in line while it is open,
    /// else the line it would open with. A customer who has left cannot be offered anything.</summary>
    private static Hero? CounterTaker(GameState state, ShelfEntry entry) =>
        (state.Counter is { Closed: false } open ? open.Queue : CounterForecast.Queue(state).Select(a => a.Hero))
            .Select(id => state.Heroes[id.Value])
            .FirstOrDefault(h => h.Alive
            && ShoppingAi.EvaluateItem(
                h, ClassRegistry.Require(h.ClassId), state.Items[entry.Item.Value], entry.Price, state.Items).Kind
                == ShoppingVerdictKind.Buy);

    private static void AddShelfNote(Control parent, string name, string lead, IEnumerable<string> items)
    {
        var listed = items.Distinct().ToList();
        if (listed.Count == 0)
        {
            return;
        }

        var line = AddLabel(parent, $"{lead}: {string.Join(", ", listed)}.");
        line.Name = name;
        line.AddThemeColorOverride("font_color", GameTheme.TextDim);
    }

    /// <summary>A click on an empty slot asks "what goes here?": the card turns to the newest craft in
    /// hand. It never shelves anything by itself; the price is still the player's to accept.</summary>
    private void PickForEmptySlot()
    {
        if (Adapter is null)
        {
            return;
        }

        var inHand = UnshelvedPlayerCrafts(Adapter.CurrentState).OrderByDescending(i => i.Id.Value).ToList();
        if (inHand.Count == 0)
        {
            SetShopFeedback("Nothing in your hands to put there. Craft at the forge first.");
            return;
        }

        if (_picked is not { } id || inHand.All(i => i.Id != id))
        {
            Pick(inHand[0].Id);
        }
    }

    /// <summary>The crafts not on the shelf yet, as tiles. The strip is also where a shelved item is
    /// dropped to take it back.</summary>
    private void BuildHandStrip(Control parent, GameState state, IReadOnlyList<Item> inHand, Item? picked)
    {
        var strip = NewBox("BackRoomDropZone", new Vector2(0, inHand.Count == 0 ? EmptyStripHeight : TileSize), isPicked: false);
        strip.Accepts = data => data.TryGetValue("kind", out var kind) && kind.AsString() == ShelvedKind;
        strip.Drop = data => RemoveFromShelf(data["itemId"].AsInt32());
        parent.AddChild(strip);

        if (inHand.Count == 0)
        {
            var empty = AddLabel(strip, state.Player.Shelf.IsEmpty
                ? "Nothing to sell yet: craft at the forge, then set it out here."
                : "Your hands are empty. Drag an item here to take it back.");
            empty.AddThemeColorOverride("font_color", GameTheme.TextDim);
            return;
        }

        var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        strip.AddChild(row);
        var title = new Label { Text = "In your hands", CustomMinimumSize = new Vector2(HandTitleWidth, 0) };
        row.AddChild(title);
        var tiles = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
        row.AddChild(tiles);
        foreach (var item in inHand)
        {
            var tile = NewBox($"UnshelvedCard_{item.Id.Value}", new Vector2(TileSize, TileSize), picked?.Id == item.Id);
            tile.TooltipText = $"{item.Name} [{ItemVocab.Display(item.Quality)}]";
            tile.PreviewText = item.Name;
            if (!IsSoldConsumable(state, item))
            {
                // Read at drag time, so a drop sells at the price the card shows.
                tile.Payload = () => new Godot.Collections.Dictionary
                {
                    ["kind"] = UnshelvedKind, ["itemId"] = item.Id.Value, ["price"] = AskingPrice(item),
                };
            }

            tile.Clicked = () => Pick(item.Id);
            tile.AddChild(ItemArt(item));
            tiles.AddChild(tile);
        }
    }

    /// <summary>The price the card would shelve this item at: what the player typed for it, else
    /// <see cref="SuggestedPrice.For"/>.</summary>
    private int AskingPrice(Item item) =>
        _drafts.TryGetValue(item.Id, out var draft) ? draft : SuggestedPrice.For(item);

    /// <summary>Mirrors ShopHandlers.ApplyStock check 3b: the one refusal a craft in hand can meet.
    /// The button and the drag both ask this.</summary>
    private static bool IsSoldConsumable(GameState state, Item item) =>
        item.Effect is not null && state.EventLog.Any(e => e is ItemSold sold && sold.Item == item.Id);

    private void BuildInHandCard(Control body, GameState state, Item item)
    {
        AddNameRow(body, item);

        var priceRow = AddRow(body);
        AddPricePicker(priceRow, $"StockPrice_{item.Id.Value}", $"PriceHint_{item.Id.Value}", AskingPrice(item), item,
            price => _drafts[item.Id] = price);

        var soldConsumable = IsSoldConsumable(state, item);
        const string soldReason = "Sold consumables don't come back.";
        var buttons = AddRow(body);
        var stock = AddButton(
            buttons, $"Stock_{item.Id.Value}", "Put on the shelf", new Verdict(!soldConsumable, soldReason),
            () => PlaceOnShelf(item.Id.Value, AskingPrice(item)));
        stock.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        if (!soldConsumable)
        {
            stock.CustomMinimumSize = new Vector2(0, MainButtonHeight);
            StylePrimary(stock);
        }

        AddButton(buttons, $"Provenance_{item.Id.Value}", "History", Verdict.Ok, () => OnShowProvenance(item.Id));
        if (soldConsumable)
        {
            AddLabel(body, soldReason);
        }

        AddQueueForecast(body, state, item);
    }

    private void BuildShelvedCard(Control body, GameState state, Item item, ShelfEntry entry)
    {
        var id = item.Id;
        AddNameRow(body, item);

        // The price changes as the player changes it: no second button to remember.
        var priceRow = AddRow(body);
        AddPricePicker(priceRow, $"Price_{id.Value}", $"PriceOrigin_{id.Value}", entry.Price, item,
            price => Reprice(id.Value, price));

        // Who would buy it; their reasons are on the slot's tooltip. Nobody at all is the line under the slots.
        var buyers = BuyersOf(id);
        if (buyers.Count > 0)
        {
            var line = AddLabel(body, $"As the shelf stands, {string.Join(", ", buyers)} would buy this.");
            line.Name = $"WouldBuy_{id.Value}";
            line.AddThemeColorOverride("font_color", GameTheme.GoodColor);
        }

        var buttons = AddRow(body);

        // Offer and Suggest exist only while someone is at the counter (CounterHandlers'
        // RequireActiveSession); absent, not disabled, when there is nobody to offer to. Same seams
        // as the counter's own card and desk (KTD-A).
        if (state.Counter is { Closed: false } counter && counter.Active is not null)
        {
            AddButton(buttons, $"Present_{id.Value}", "Offer it", Verdict.Ok, () => _counter!.QueuePresent(id));
            AddButton(buttons, $"Suggest_{id.Value}", "Suggest", Verdict.Ok, () => _counter!.QueueSuggest(id, item.Name));
        }

        AddButton(buttons, $"Unstock_{id.Value}", "Take it back", Verdict.Ok, () => RemoveFromShelf(id.Value));
        AddButton(buttons, $"Provenance_{id.Value}", "History", Verdict.Ok, () => OnShowProvenance(id));

        // P2-SCREEN-35: marks the piece the send-off and the night card lead with. Client-side only,
        // because it changes no outcome (law 3).
        AddButton(
            buttons, $"Follow_{id.Value}", FollowedItem.Current == id ? "Following ★" : "Follow", Verdict.Ok,
            () => ToggleFollow(id));

        // P2-PEOPLE-28 ("hold it for Torvald"): EarmarkedFor is the sim's own answer (law 4).
        var holdRow = AddRow(body);
        if (entry.EarmarkedFor is { } heldFor)
        {
            var heldLabel = AddLabel(holdRow, $"Held for {HeroName(heldFor)}");
            heldLabel.Name = $"HeldFor_{id.Value}";
            heldLabel.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            AddButton(holdRow, $"ClearHold_{id.Value}", "Put back on sale", Verdict.Ok, () => Earmark(id.Value, null));
        }
        else
        {
            var holdCandidates = state.Heroes.Values.Where(h => h.Alive).OrderBy(h => h.Id.Value).ToList();
            if (holdCandidates.Count > 0)
            {
                var holdPick = new OptionButton { Name = $"HoldPick_{id.Value}" };
                foreach (var candidate in holdCandidates)
                {
                    holdPick.AddItem(candidate.Name);
                    holdPick.SetItemMetadata(holdPick.ItemCount - 1, candidate.Id.Value);
                }

                holdPick.Select(0);
                holdRow.AddChild(holdPick);
                AddButton(
                    holdRow, $"Hold_{id.Value}", "Hold for them", Verdict.Ok,
                    () => Earmark(id.Value, holdPick.GetItemMetadata(
                        holdPick.Selected < 0 ? 0 : holdPick.Selected).AsInt32()));
            }
        }

        AddQueueForecast(body, state, item);
    }

    private static void AddNameRow(Control body, Item item)
    {
        var row = AddRow(body);
        var name = AddLabel(row, $"{item.Name} [{ItemVocab.Display(item.Quality)}]");
        name.Name = "PickedItemName";
        name.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        name.AddThemeFontSizeOverride("font_size", GameTheme.HudValueFontSize);

        // P2-HONEST-11: CombatMath never reads a trinket's stats, so its card never prints them.
        if (item.Slot == ItemSlot.Trinket)
        {
            UiKit.TrinketChips(row, item);
        }
        else
        {
            row.AddChild(StatChip("Atk", $"{item.Stats.Attack}"));
            row.AddChild(StatChip("Def", $"{item.Stats.Defense}"));
        }

        // P2-HONEST-16: the suggested price of a draught is built on this number.
        if (item.Effect is { } effect)
        {
            row.AddChild(StatChip("Heals", $"{effect.Magnitude}"));
        }
    }

    /// <summary>Minus, the price tag, plus, and where the price stands against the suggestion. The
    /// tag still takes typed digits, the wheel and the arrow keys.</summary>
    private void AddPricePicker(HBoxContainer row, string tagName, string noteName, int price, Item item, System.Action<int> changed)
    {
        var suggested = SuggestedPrice.For(item);
        var step = suggested >= BigPriceFrom ? BigPriceStep : 1;
        var tag = AddPriceControls(row, tagName, "Price", price, step, MaxPrice);

        var note = AddLabel(row, PriceNote(price, item));
        note.Name = noteName;
        note.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        note.AddThemeColorOverride("font_color", GameTheme.TextDim);

        tag.ValueChanged += value =>
        {
            note.Text = PriceNote(value, item);
            changed(value); // last: a shelved item's change rebuilds this whole card
        };
        _priceTag = tag;
    }

    private static string PriceNote(int price, Item item) =>
        PriceOrigin(price, item) == "suggested"
            ? "the suggested price"
            : $"your custom price ({SuggestedPrice.For(item)}g suggested)";

    /// <summary>P2-PEOPLE-17: absent, never invented, unless this piece fills an accepted commission.</summary>
    private void AddQueueForecast(Control body, GameState state, Item item)
    {
        if (QueueForecastLine(state, item) is { } line)
        {
            var label = AddLabel(body, line);
            label.Name = $"QueueForecast_{item.Id.Value}";
            label.AddThemeColorOverride("font_color", GameTheme.TextDim);
        }
    }

    /// <summary>Who passed on what today, and why. Each line is a button that opens that item's card,
    /// so "too dear" is one click from the price it is about.</summary>
    private void BuildPassReasons(Control parent, GameState state, Dictionary<int, List<HeroPassedOnItem>> passesToday)
    {
        foreach (var entry in state.Player.Shelf)
        {
            if (!passesToday.TryGetValue(entry.Item.Value, out var passes))
            {
                continue;
            }

            foreach (var pass in passes)
            {
                var line = AddButton(
                    parent, $"PassReason_{entry.Item.Value}_{pass.Hero.Value}",
                    $"{HeroName(pass.Hero)} passed on the {state.Items[entry.Item.Value].Name}: {pass.Reason}",
                    Verdict.Ok, () => Pick(entry.Item));
                line.Flat = true;
                line.Alignment = HorizontalAlignment.Left;
                line.AutowrapMode = TextServer.AutowrapMode.WordSmart;
                line.AddThemeColorOverride("font_color", GameTheme.RejectionColor);
            }
        }
    }

    private static Control ItemArt(Item item)
    {
        var artId = IconRegistry.ItemArtId(item.RecipeId, item.Slot, item.Id.Value);
        var art = ArtRect(
            artId, new Vector2(ItemArtSize, ItemArtSize), IconRegistry.Slot(item.Slot),
            IconRegistry.TryArt(artId, out _) ? null : item.Name); // without it, missing art prints its file key
        art.MouseFilter = MouseFilterEnum.Ignore; // the box around it takes the click
        return art;
    }

    /// <summary>The paper price strip along a slot's bottom edge.</summary>
    private static Control ShelfEdgePrice(int price)
    {
        var paper = new PanelContainer { MouseFilter = MouseFilterEnum.Ignore };
        paper.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = PriceTag.Paper });
        var label = new Label
        {
            Name = "Price",
            Text = $"{price}g",
            HorizontalAlignment = HorizontalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore,
        };
        label.AddThemeColorOverride("font_color", PriceTag.Ink);
        paper.AddChild(label);
        return paper;
    }

    private static ItemBox NewBox(string name, Vector2 size, bool isPicked)
    {
        var box = new ItemBox
        {
            Name = name,
            CustomMinimumSize = size,
            MouseDefaultCursorShape = name == "BackRoomDropZone" ? CursorShape.Arrow : CursorShape.PointingHand,
        };
        var style = (StyleBoxFlat)GameTheme.PanelStyle().Duplicate();
        style.SetContentMarginAll(GameTheme.Space4);
        if (name == "BackRoomDropZone")
        {
            style.ContentMarginLeft = GameTheme.Space12; // holds a line of text, not art
        }

        if (isPicked)
        {
            style.BorderColor = GameTheme.GoldColor;
            style.SetBorderWidthAll(PickedBorderWidth);
        }

        box.AddThemeStyleboxOverride("panel", style);
        return box;
    }

    /// <summary>
    /// P2-HONEST-17: <see cref="GameState.RivalMarketSharePermille"/>
    /// (<see cref="GameSim.Economy.MarketShareSystem"/>, Evening — a fully idle day raises it toward
    /// the rival, any real-work day claws it back; <see cref="GameSim.Economy.RivalRestockSystem"/>,
    /// Morning, spends it discounting the rival's next-minted stock) had zero <c>godot/scripts</c>
    /// readers before this unit. Its own event, <c>MarketShareShifted</c>, was a DELIBERATE
    /// exclusion in full (P2-MEMORY-12: <c>LegendsWall.cs:1155</c>, formerly
    /// <c>AdventureTicker.cs</c>, "gauge material, not news" —
    /// <c>docs/reference/surfaces-census.md</c> §8) — this gauge is the reader that exclusion was
    /// always waiting on. P2-HONEST-23 later narrowed that exclusion to the active-recovery
    /// direction only: the idle-day half now speaks once, in the book's day log, at the moment it
    /// is charged (law 7 — "its cost is named in copy, never engineered"). The two surfaces are
    /// complementary, not a duplicate: this gauge shows the CURRENT standing share; the day-log
    /// line names the CAUSE of the one day that just moved it.
    ///
    /// <para>Mirrors <see cref="TavernPanel.ConfidenceGradient"/>'s own shape exactly: an ascending,
    /// iterable band list <see cref="For"/> matches against, rendered GENERICALLY by
    /// <see cref="BuildRivalSection"/> (never a switch over <see cref="Band"/> by name) so a band
    /// added here later needs no matching render-site edit — the same guard test shape
    /// (<c>ConfidenceBand_RendersItsOwnRoomLine_ForEveryBandInTheGradient</c>) covers this list too.
    /// CLAUDE.md law 12 ("show only what the sim decided") is why the boundaries are not invented
    /// round numbers picked for their own sake: <see cref="GameSim.Economy.RivalRestockSystem.MaxDiscountPermille"/>
    /// caps the rival's price cut at 40% and that system's own discount curve is LINEAR in the share
    /// permille, so quartering the 0-1000 share scale quarters the real price effect in lockstep —
    /// the words name the sim's actual economic consequence at each quarter, not a client-invented
    /// cutoff. Never a raw permille or percent on screen (that number is the exact defect this unit
    /// closes): a band phrase only.</para>
    /// </summary>
    public static class RivalEdgeGradient
    {
        public enum Band
        {
            /// <summary>Below 250‰ — recent real-work days have kept the rival's cut small.</summary>
            InCheck,

            /// <summary>Below 500‰ but not <see cref="InCheck"/>.</summary>
            Creeping,

            /// <summary>Below 750‰ but not <see cref="Creeping"/>.</summary>
            Biting,

            /// <summary>750‰ and up — within a quarter of the rival's full 40% ceiling.</summary>
            Dominant,
        }

        public readonly record struct BandInfo(Band Kind, int UpperBoundExclusive, string Phrase, UiKit.ChipTone Tone);

        /// <summary>Ascending by <see cref="BandInfo.UpperBoundExclusive"/> so <see cref="For"/>'s
        /// first match is always the right one — same contract as
        /// <see cref="TavernPanel.ConfidenceGradient.Bands"/>.</summary>
        public static readonly IReadOnlyList<BandInfo> Bands = new[]
        {
            new BandInfo(Band.InCheck, 250, "You've pushed the rival back.", UiKit.ChipTone.Positive),
            new BandInfo(Band.Creeping, 500, "The rival's edge is creeping up.", UiKit.ChipTone.Neutral),
            new BandInfo(Band.Biting, 750, "The rival's prices are biting.", UiKit.ChipTone.Negative),
            new BandInfo(Band.Dominant, int.MaxValue, "The rival is undercutting you hard.", UiKit.ChipTone.Negative),
        };

        public static BandInfo For(int rivalMarketSharePermille) =>
            Bands.First(b => rivalMarketSharePermille < b.UpperBoundExclusive);
    }

    /// <para><b>481px re-lay (owner ruling 2026-09-14).</b> A <see cref="UiKit.Disclosure"/>: the
    /// rival's stall is a read-only comparison the player consults when pricing, not a verb, and it
    /// renders a full art card per rival item at the BOTTOM of a 481px drawer. The header keeps the
    /// one line that actually feeds the price-for-the-sale-or-the-relationship decision — the Rival
    /// Edge phrase (P2-HONEST-17's meter) — so folding the cards away never costs the player a
    /// fact they were pricing against.</para>
    private void BuildRivalSection(GameState state)
    {
        var section = UiKit.Disclosure("Rival Shelf");
        _content!.AddChild(section.Root);

        // P2-HONEST-17: the meter, not the number — see RivalEdgeGradient's own doc.
        var edge = RivalEdgeGradient.For(state.RivalMarketSharePermille);
        AddChip(section.Body, StatChip("Rival Edge", edge.Phrase, edge.Tone));
        section.Summary.Text = edge.Phrase;

        // The other half of the same forecast: who would rather buy over there.
        foreach (var (hero, answer) in _forecasts.Where(f => f.Answer.WouldBuy && !f.Answer.FromPlayerShelf))
        {
            AddLabel(section.Body, $"As the shelves stand, {HeroName(hero)} would buy the rival's {answer.ItemName}: {answer.Reason}");
        }

        if (state.RivalShelf.IsEmpty)
        {
            AddLabel(section.Body, "The rival stall sits empty until the bell. It restocks before the heroes shop.");
            return;
        }

        foreach (var entry in state.RivalShelf)
        {
            var item = state.Items[entry.Item.Value];

            var card = Card($"RivalCard_{entry.Item.Value}");
            section.Body.AddChild(card);
            var headerRow = AddRow(card);
            // U7 (proof-the-player-never-sees plan): rival items resolve through a CATEGORY icon
            // (IconRegistry.RivalCategoryArtId, keyed on ItemSlot) rather than
            // AssetCatalog.ItemIconId(item.RecipeId) — the recipe id is a synthetic catalog key
            // ("rival-blade-2") with no committed art and never will have per-id art (see that
            // method's own doc), so composing it here always hit ArtRect's placeholder branch.
            // IconRegistry.Slot(item.Slot) stays as the defensive fallback glyph for the
            // placeholder box, same as before, in the impossible case the category PNG is ever
            // missing from a checkout.
            headerRow.AddChild(ArtRect(
                IconRegistry.RivalCategoryArtId(item.Slot), new Vector2(ItemArtSize, ItemArtSize),
                // Caption restored (item.Name): on a manifest MISS this is the ONLY place the
                // placeholder's caption comes from — dropping it here would show the raw asset
                // key (e.g. "item-rival-weapon") instead of the item name. On a HIT it now also
                // renders under the icon (ArtRect's real-art branch honors it) alongside the
                // fuller infoCol line below — a little redundant, never wrong or ugly.
                IconRegistry.Slot(item.Slot), item.Name));

            var infoCol = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(InfoColumnMinWidth, 0),
            };
            headerRow.AddChild(infoCol);
            AddLabel(infoCol, $"{item.Name} [{ItemVocab.Display(item.Quality)}]");
            AddChip(infoCol, StatChip("Price", $"{entry.Price}g"));
        }
    }

    /// <summary>
    /// Dev/receipt tool only (never called from real play), reachable via <c>shot_harness.gd</c>'s
    /// <c>call()</c> bridge — the P2-HONEST-11 visible-half receipt: a synthetic, unshelved,
    /// player-crafted Trinket with NO craft modifier stamped, off the live <c>Adapter.CurrentState</c>
    /// (same "hand-built GameState, zero sim mutation" idiom as
    /// <see cref="LedgerModal.Dev_ShowLedgerWithProvenanceBeat"/>), so <c>SHOT_STATE=ShopTrinket</c>
    /// can photograph the Unshelved Crafts card rendering <see cref="UiKit.TrinketChips"/>' honesty-
    /// phrase fallback ("a favor, not fighting gear") instead of the Atk/Def numbers
    /// <c>CombatMath</c> never reads for that slot, without depending on a real craft ever landing
    /// one this run. <see cref="Dev_ShowSampleTrinketGear"/> in <c>HeroesPanel</c> is this receipt's
    /// twin for the OTHER branch (a modifier actually stamped).
    /// </summary>
    public void Dev_ShowSampleUnshelvedTrinket()
    {
        if (Adapter is null)
        {
            return;
        }

        EnsureBuilt();
        var itemId = new ItemId(90302);
        var item = new Item(
            itemId, "recipe-receipt-trinket", "Lucky Charm", ItemSlot.Trinket, QualityGrade.Common,
            new ItemStats(0, 0, 1), new MakersMark("You", CraftedOnDay: 1), ImmutableList<ItemHistoryEntry>.Empty);

        var baseState = Adapter.CurrentState;
        _devStagedState = baseState with { Items = baseState.Items.SetItem(itemId.Value, item) };
        Refresh();
    }

    /// <summary>U5: open the self-contained provenance popup for a shelf/unshelved item's
    /// ItemId, reading live state off <c>Adapter</c> the same way every other click handler here does.</summary>
    private void OnShowProvenance(ItemId itemId)
    {
        if (Adapter is null)
        {
            return;
        }

        EnsureBuilt();
        _provenance!.ShowFor(Adapter.CurrentState, itemId);
    }

    /// <summary>P2-SCREEN-35 ("follow one piece"): mark <paramref name="itemId"/> as the one piece
    /// the send-off and the night card lead with, or unmark it if it is already the one followed —
    /// one at a time, so pressing Follow on a second piece MOVES the mark rather than adding a
    /// second. Client-side only (<see cref="FollowedItem"/>'s own doc): no <c>PlayerAction</c>,
    /// no <c>Adapter</c> call, so a Refresh is the only thing needed to repaint the button.</summary>
    private void ToggleFollow(ItemId itemId)
    {
        if (FollowedItem.Current == itemId)
        {
            FollowedItem.Clear();
        }
        else
        {
            FollowedItem.Set(itemId);
        }

        Refresh();
    }

    /// <summary>Player crafts that could go on the shelf: marked, not shelved, not on a hero's back.</summary>
    private static IEnumerable<Item> UnshelvedPlayerCrafts(GameState state)
    {
        var shelved = state.Player.Shelf.Select(e => e.Item.Value).ToHashSet();
        var equipped = new HashSet<int>();
        foreach (var hero in state.Heroes.Values)
        {
            // T10 U48 (godot-side instance, found 2026-09-03 by the widened
            // GearWornCheckCensusTests): this used to check Weapon/Shield/Armor only, so an
            // equipped Trinket still showed here as a draggable "unshelved" item — the exact
            // double-sale bug shape ShopHandlers.ApplyStock and ActionLegality.StockLegal were
            // already fixed for on the sim side.
            foreach (var slot in new[] { hero.Gear.Weapon, hero.Gear.Shield, hero.Gear.Armor, hero.Gear.Trinket })
            {
                if (slot is { } id)
                {
                    equipped.Add(id.Value);
                }
            }
        }

        return state.Items.Values.Where(i =>
            i.PlayerCrafted && !shelved.Contains(i.Id.Value) && !equipped.Contains(i.Id.Value));
    }

    private void EnsureBuilt()
    {
        if (_content is not null)
        {
            return;
        }

        // U25 (c): the LW3 lit customer strip that used to live here (BuildStageStrip) is
        // retired — the walkable market room now carries the shop's own choreography
        // (Town2D.MarketLife2D, U5 of the world-and-interiors plan), so this drawer strip was a
        // redundant, duplicate-choreography second copy. A plain root VBox anchored full-rect
        // (kept, rather than reverting to BuildScrollBody, since the drawer-content shape is
        // otherwise unchanged).
        var root = new VBoxContainer { Name = "ShopRoot" };
        root.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(root);

        var scroll = _scroll = new ScrollContainer
        {
            Name = "Scroll",
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        root.AddChild(scroll);
        var body = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
        };
        scroll.AddChild(body);

        _feedback = AddLabel(body, string.Empty); // BuildShelfSection moves it into the shelf's title row
        _feedback.Name = "ShopFeedback";
        _feedback.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        _feedback.HorizontalAlignment = HorizontalAlignment.Right;
        _feedback.Visible = false; // until there is something to confirm

        // PA7: the counter-service body sits ABOVE the shelf sections — built once here (never
        // torn down by this panel's own Clear(_content) cycle), bound to the same Adapter, and
        // re-bound every Refresh (see call site above).
        _counter = new CounterPanel { Name = "CounterPanel" };
        _counter.OpenForgeRequested += () => OpenForgeRequested?.Invoke();
        _counter.LeaveConfirmed += () => LeaveCounterConfirmed?.Invoke();
        body.AddChild(_counter);

        _content = new VBoxContainer { Name = "ShopContent" };
        body.AddChild(_content);

        // U5: added LAST (after root) so it draws over every shelf section, self-contained
        // (PKD8-style single overlay), hidden until a card's History button opens it.
        _provenance = new ProvenanceCard { Visible = false };
        AddChild(_provenance);
    }

    // ── U5: restock as placement — drag-and-drop seams ────────────────────────────────────────

    private const int SlotsPerRow = 5;

    /// <summary>Slot width floor: five fit the 600px drawer, and a slot's own label stays past the
    /// 100px readable-width canary once the box's margins are taken off.</summary>
    private const float SlotWidth = 108f;

    /// <summary>An empty slot's height. A row with something on it grows to fit the buyer's name.</summary>
    private const float SlotHeight = 92f;

    /// <summary>What a slot's text has to fit in: the slot less its margins.</summary>
    private const float BuyerTextWidth = SlotWidth - (2 * GameTheme.Space4);

    /// <summary>A craft in the player's hands: the item art plus the box's margins.</summary>
    private const float TileSize = 66f;

    private const float HandTitleWidth = 112f;
    private const float EmptyStripHeight = 36f;
    private const int PickedBorderWidth = 3;

    /// <summary>From this suggested price on, minus / plus move by five instead of one. Exact prices
    /// stay one typed number, wheel notch or arrow key away.</summary>
    private const int BigPriceFrom = 50;

    private const int BigPriceStep = 5;
    private const int MaxPrice = 100000;
    private const float MainButtonHeight = 40f;

    /// <summary>Drag-payload discriminator for a shelved item's slot (the strip in the
    /// player's hands only accepts this kind).</summary>
    private const string ShelvedKind = "shelved";

    /// <summary>Drag-payload discriminator for an unshelved craft's tile (an empty
    /// shelf slot only accepts this kind).</summary>
    private const string UnshelvedKind = "unshelved";

    /// <summary>
    /// U5 seam (KTD-A): places a craft on the shelf — queues the exact <see cref="StockAction"/>
    /// a Stock button press OR a shelf-slot drop produces (design doc §B6: "drag goods onto shelf
    /// slots"). The one funnel both paths call, so they can never drift apart.
    /// </summary>
    public void PlaceOnShelf(int itemId, int price)
    {
        if (Adapter is null)
        {
            return;
        }

        var id = new ItemId(itemId);
        // U1 (§11.14.14 defect, "pricing-as-a-decision" fired from the wrong surface): the FIRST
        // price a player ever sets in a campaign is this one — the initial stock price, not
        // necessarily a later Reprice edit — so the shelf half of the pricing lesson fires HERE,
        // before the StockAction that commits it, never after. A player who stocks at the
        // suggested price and never once touches a price tag must still hear it exactly once.
        ShowShelfPricingLesson();
        _picked = null; // the card moves on to the next craft in hand, or to this item on the shelf
        _drafts.Remove(id);
        var stock = new StockAction(id, price);
        Adapter.Queue(stock);
        GodotClient.Audio.AudioDirector.For(this)?.Play(GodotClient.Audio.Cue.Shelve);
        // U6 (auto pricing): names the price's origin in the immediate feedback too, not just the
        // persistent shelf-card hint — the item is already in state (it is being SHELVED, not
        // created), so the lookup is always safe.
        var origin = Adapter.CurrentState.Items.TryGetValue(itemId, out var item)
            ? PriceOrigin(price, item)
            : "custom";
        SetShopFeedback(Confirm(stock, $"Shelved {ItemLabel(itemId)} at {price}g ({origin} price)"));
    }

    /// <summary>
    /// U5 seam (KTD-A): pulls a craft back off the shelf — queues the exact
    /// <see cref="UnstockAction"/> an Unstock button press OR a drag-off-the-shelf drop produces.
    /// </summary>
    public void RemoveFromShelf(int itemId)
    {
        if (Adapter is null)
        {
            return;
        }

        var id = new ItemId(itemId);
        _picked = id;
        var unstock = new UnstockAction(id);
        Adapter.Queue(unstock);
        SetShopFeedback(Confirm(unstock, $"Took {ItemLabel(itemId)} off the shelf"));
    }

    /// <summary>U6 (auto pricing): "suggested" when <paramref name="price"/> is exactly what
    /// <see cref="SuggestedPrice.For"/> would price <paramref name="item"/> at right now, else
    /// "custom" — the one word every price-provenance label in this panel (pre-stock hint,
    /// shelved-card hint, stock feedback) renders, so the phrasing can never drift between the
    /// three call sites.</summary>
    private static string PriceOrigin(int price, Item item) =>
        price == SuggestedPrice.For(item) ? "suggested" : "custom";

    /// <summary>
    /// P2-PEOPLE-17 ("stocking a piece names the morning queue that will reach it first", decision
    /// 1 — sell the good one or hold it for the hero who needs it): reads
    /// <see cref="CommissionHandlers.ForecastQueueFor"/> — the sim's own commission-match predicate
    /// and its own Morning shopping order, NEVER re-derived here — and renders the one fact it
    /// computes: which accepted commission this piece would fill, and who shops ahead of that hero
    /// in the queue right now. A fact about queue POSITION, never advice about pricing or holding
    /// the piece (law 12, "influence never orders") — this never says what the player should do
    /// about it. Null (no line rendered, never an invented one) when the item satisfies no accepted
    /// commission.
    /// </summary>
    private string? QueueForecastLine(GameState state, Item item)
    {
        var forecast = CommissionHandlers.ForecastQueueFor(state, item);
        if (forecast is null)
        {
            return null;
        }

        var heroName = HeroName(forecast.Commission.Hero);
        var fillsLine = $"Fills {heroName}'s ask (+{forecast.Commission.PremiumGold}g).";
        if (forecast.AheadInQueue.IsEmpty)
        {
            return $"{fillsLine} No one shops before {heroName} does.";
        }

        var aheadNames = string.Join(", ", forecast.AheadInQueue.Select(HeroName));
        return $"{fillsLine} {aheadNames} shop before {heroName} does.";
    }

    /// <summary>
    /// U5 seam (KTD-A): reprices a shelved item — queues the exact <see cref="SetPriceAction"/> a
    /// <see cref="PriceTag"/> edit OR the legacy Reprice button press produces. The tag's own
    /// <c>MinValue = 1</c> clamp already keeps <paramref name="price"/> &gt;= 1 before this is
    /// ever reached — this method never re-clamps, so a caller bypassing the tag cannot queue a
    /// price the tag itself could never have shown.
    /// </summary>
    public void Reprice(int itemId, int price)
    {
        if (Adapter is null)
        {
            return;
        }

        var id = new ItemId(itemId);
        var reprice = new SetPriceAction(id, price);
        Adapter.Queue(reprice);
        SetShopFeedback(Confirm(reprice, $"Repriced {ItemLabel(itemId)} to {price}g"));
        // U1 (§11.14.14 defect): the pricing lesson no longer fires from here. Reprice can only
        // ever touch an item that was stocked first (ActionLegality.SetPriceLegal requires the
        // item already be on Player.Shelf), so by the time a player reaches this button the shelf
        // half of the lesson has already had its turn from PlaceOnShelf — see
        // ShowShelfPricingLesson's own doc for why re-firing it here was both too late (one line
        // after the price already queued) and wrong (Reprice-only meant a stock-and-never-touch-it
        // player never heard it at all). Retired into the Lessons book, not deleted:
        // FirstTouch.Fired keeps whatever fired at the first stock re-readable there forever.
    }

    /// <summary>
    /// P2-PEOPLE-28 ("hold it for Torvald", decision 1 — sell the good one or hold it for the
    /// hero who needs it): queues <see cref="EarmarkAction"/> for the hold picker AND the clear
    /// button — <paramref name="heroId"/> null clears. No client-side validity check duplicated
    /// here (KTD-A): <see cref="ActionLegality.IsLegal"/> runs at kernel apply time and a
    /// rejection surfaces the normal way, same as every other queued action from this panel.
    /// </summary>
    public void Earmark(int itemId, int? heroId)
    {
        if (Adapter is null)
        {
            return;
        }

        var id = new ItemId(itemId);
        var hero = heroId is { } h ? new HeroId(h) : (HeroId?)null;
        var earmark = new EarmarkAction(id, hero);
        Adapter.Queue(earmark);
        SetShopFeedback(Confirm(earmark, hero is { } heldHero
            ? $"Holding {ItemLabel(itemId)} for {HeroName(heldHero)}"
            : $"Put {ItemLabel(itemId)} back on open sale"));
    }

    /// <summary>
    /// U1 (§11.14.14 defect, "pricing-as-a-decision" fired from the wrong surface): the SHELF
    /// half of the pricing dilemma — named the first time the player EVER sets a shelf price, which
    /// is the initial stock price, not a later reprice edit. Before this unit the only firing site
    /// was <see cref="Reprice"/>, one line AFTER the SetPriceAction it fired for was already
    /// queued — so a player who stocked at the suggested price and never touched a tag never heard
    /// it — AND the copy it spoke described the COUNTER's own machinery (goodwill/mood swings on a
    /// pin or a fleece, <c>WillingnessModel</c>) though it fired off a SHELF action:
    /// <see cref="GameSim.Heroes.ShoppingAi.EvaluateItem"/> (the shelf's own gate) has no
    /// price-fairness check at all, ever — role fit, veteran quality, affordability, gear-score
    /// gain, nothing else. The new copy claims only what the shelf actually does (a pure
    /// afford/can't-afford gate) and names the counter as where the remembered half of a price
    /// decision actually lives; <see cref="TutorialFlow"/>'s OpenCounter TeachNote is that other,
    /// true half, taught on the surface that actually has the mechanism. Routed through the SAME
    /// once-ever first-touch engine (<see cref="TutorialFlow.ConsumeFirstTouch"/>) under the SAME
    /// id, so the corrected copy simply replaces the old one for every campaign, past and future —
    /// never a second mechanism. Shown on the SAME shared banner Wave C introduced for exactly this
    /// (<see cref="MentorBanner"/>). Null-tolerant: a caller with no <see cref="Tutorial"/>/
    /// <see cref="Mentor"/> wired (most existing tests) sees no banner ever, never a crash.
    /// </summary>
    private void ShowShelfPricingLesson() =>
        Mentor?.ShowFirstTouch(Tutorial?.ConsumeFirstTouch(
            "pricing-as-a-decision",
            MentorVoice.Speak(MentorCorpus.ShelfPriceGatesAffordabilityText)));

    /// <summary>
    /// A framed box an item lives in: a shelf slot, a tile in the player's hands, or the strip those
    /// tiles sit in. It can be clicked, dragged from and dropped on, each only when the matching
    /// delegate is set. Godot's drag virtuals have no C# event, hence the subclass; it decides
    /// nothing itself (KTD-A), so a headless test can call the overrides directly.
    /// </summary>
    private sealed partial class ItemBox : PanelContainer
    {
        /// <summary>Builds the drag payload (kind, itemId and, from the hand, the price) at drag time.</summary>
        public System.Func<Godot.Collections.Dictionary>? Payload;

        /// <summary>Text on the cursor while carried.</summary>
        public string PreviewText = string.Empty;

        public System.Func<Godot.Collections.Dictionary, bool>? Accepts;
        public System.Action<Godot.Collections.Dictionary>? Drop;
        public System.Action? Clicked;

        private bool _pressedInside;

        public override void _Ready()
        {
            if (Clicked is not null)
            {
                FocusMode = FocusModeEnum.All;
                FocusEntered += QueueRedraw;
                FocusExited += QueueRedraw;
            }
        }

        public override void _Draw()
        {
            if (HasFocus())
            {
                DrawRect(new Rect2(Vector2.Zero, Size).Grow(-1f), GameTheme.GoldColor, filled: false, width: 1f);
            }
        }

        public override void _GuiInput(InputEvent @event)
        {
            if (Clicked is not null && @event.IsActionPressed("ui_accept"))
            {
                AcceptEvent();
                Clicked();
                return;
            }

            if (Clicked is null || @event is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                return;
            }

            if (button.Pressed)
            {
                _pressedInside = true;
                return;
            }

            // A click is a press and a release both inside the box; dragging out cancels it.
            var inside = new Rect2(Vector2.Zero, Size).Grow(0.5f).HasPoint(button.Position);
            var clicked = _pressedInside && inside;
            _pressedInside = false;
            if (clicked)
            {
                AcceptEvent(); // before Clicked, which rebuilds the panel and detaches this node
                Clicked();
            }
        }

        public override Variant _GetDragData(Vector2 atPosition)
        {
            if (Payload is null)
            {
                return default;
            }

            _pressedInside = false; // a drag is not a click
            SetDragPreview(new Label { Text = PreviewText });
            return Payload();
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data) =>
            Accepts is not null && data.VariantType == Variant.Type.Dictionary && Accepts(data.AsGodotDictionary());

        public override void _DropData(Vector2 atPosition, Variant data) =>
            Drop?.Invoke(data.AsGodotDictionary());
    }
}
