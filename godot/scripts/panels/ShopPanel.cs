using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Advisor;
using GameSim.Contracts;
using GameSim.Economy;
using GameSim.Drama;
using GameSim.Heroes;
using Godot;
using GodotClient.Ui;

namespace GodotClient.Panels;

/// <summary>
/// The storefront (R16 display + R8/AE4 render half): the player shelf with
/// reprice/unstock controls and the day's <see cref="HeroPassedOnItem"/> reasons
/// rendered under each shelved item; unshelved player crafts with stock+price
/// controls; the rival shelf read-only. The unshelved filter mirrors (never
/// replaces) the sim's own StockAction validation — an invalid stock is still
/// the kernel's rejection to make.
///
/// <para>P007 U3 (R12/KTD2/KTD3): recomposed around three <see cref="UiKit.Section"/>s —
/// Your Shelf, Unshelved Crafts, Rival Shelf — each a themed card per item with
/// <see cref="ArtRect"/> art (falling back to the slot icon on any manifest miss) and a
/// <see cref="StatChip"/> price readout. Every sim read (<c>state.Player.Shelf</c>,
/// <see cref="UnshelvedPlayerCrafts"/>, <c>state.RivalShelf</c>, the <see cref="HeroPassedOnItem"/>
/// grouping) and every action queue (<see cref="SetPriceAction"/>, <see cref="UnstockAction"/>,
/// <see cref="StockAction"/>) is unchanged from the pre-rethink panel — only the visual
/// composition changed. Button/SpinBox <c>Name</c>s (<c>Reprice_{id}</c>, <c>Unstock_{id}</c>,
/// <c>Stock_{id}</c>, <c>Price_{id}</c>, <c>StockPrice_{id}</c>) are preserved verbatim so
/// existing/new tests keep driving through the same signals.</para>
///
/// <para>UI-5: Your Shelf and Unshelved Crafts each also carry a <see cref="UiKit.ListRow"/> —
/// the aligned icon|name|price|owned|action strip — for the row's ONE clear, gate-checkable
/// action (Unstock; Stock, whose real <see cref="UiKit.ListRow"/>'s enabled/whyNot mirrors the
/// same soldConsumable refusal the old <c>GateButton</c> call did). Reprice (which needs its
/// price control alongside it) and the provenance "History" trigger stay in a secondary
/// controlsRow below, unchanged Names. Rival Shelf stays on its original Card/ArtRect/StatChip
/// layout — it is read-only (no per-item action exists to gate), so forcing a ListRow there would
/// mean either a dead decorative button or a misleadingly Danger-tinted price; neither is an
/// improvement.</para>
///
/// <para>U5 (plan <c>2026-07-28-002</c>, design doc §B6): "dressing the shelf is dragging goods
/// onto it and flipping price tags". Every shelved-item card (<see cref="DragHandle"/>) and every
/// unshelved-craft card (also a <see cref="DragHandle"/>, carrying its stock price) can be picked
/// up and dropped onto the opposite side's <see cref="DropZone"/> — an empty shelf slot to stock,
/// or the back-room strip to unstock — and every drop routes into the SAME public seam the
/// existing button already calls (<see cref="PlaceOnShelf"/>/<see cref="RemoveFromShelf"/>/
/// <see cref="Reprice"/> — KTD-A), so a headless test can drive either path and see the identical
/// action land. <c>Price_{id}</c> is now a <see cref="PriceTag"/> (a reprice IS the flip); the
/// existing test suite still looks up <c>StockPrice_{id}</c> as a <see cref="SpinBox"/>
/// (<c>MainUiTests.ShopPanel_RendersHeroPassReason_AE4RenderHalf</c>), so the initial stock-price
/// control stays a SpinBox — only the ALREADY-shelved item's reprice control becomes a tag. Shelf
/// *position* stays purely cosmetic (an explicit non-goal — see the plan's Deferred section); the
/// slot a craft lands in never reaches the seam.</para>
///
/// <para>U6 (owner playtest note: "the store pricing should be auto tbh"): pricing is no
/// longer a chore the player must do before they can sell. Every unshelved craft's
/// <c>StockPrice_{id}</c> SpinBox now defaults to <see cref="SuggestedPrice.For"/> — the same
/// formula the Advisor already used — so pressing Stock (or dragging the card onto a shelf
/// slot) with zero price interaction produces a real, sensible price. The SpinBox stays live
/// and editable for anyone who wants to override it; a "priced at Ng — suggested/custom" hint
/// (recomputed on every edit, both here and on the already-shelved card) always names the
/// price and where it came from, so an auto-price never reads as a silent guess.</para>
///
/// <para>U8 (§11.12 plan, "shop counters identical and redundant — condense"): "Your Shelf" is
/// now the ONE shelf list. <see cref="CounterPanel"/>'s own former "Present / Suggest" section
/// used to iterate <c>state.Player.Shelf</c> a second time directly above this one, in the same
/// scroll — see <see cref="BuildShelfSection"/>'s own doc. Present/Suggest render on THIS card now,
/// only while a customer is actually at the counter; everything else (Unstock/Reprice/History,
/// Unshelved Crafts, the Rival Shelf, drag-to-stock) is unchanged.</para>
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
        Clear(_content!);

        var passesToday = PassesToday(state);

        // P2-SCREEN-27: the "First at the counter" line moved to CounterPanel.BuildCounterHeaderLine
        // — it names the SAME card CounterPanel renders, and used to sit here, outside it, flush to
        // the drawer edge between the counter card and this panel's own shelf section below. The
        // old ShopPanel.BuildCounterHeaderSection is gone with it; _counter renders that line now.
        //
        // 481px re-lay (owner ruling 2026-09-14). The ORDER below matters for one reason and it is
        // measured, not aesthetic: this panel's primary verb is drag-to-shelve (U5, "restock as
        // placement"), and a drag needs its SOURCE (an unshelved card) and its TARGET (an empty
        // shelf slot) on screen AT THE SAME TIME. "Who Would Buy This" used to render between them
        // — one line per living hero — and in a 425px drawer body that is what made
        // RealDragOntoShelfTests unperformable. It renders AFTER the unshelved cards now, and
        // folded, so the two halves of the gesture are adjacent. (Putting Unshelved FIRST was tried
        // before and reverted for the same co-visibility reason, from the other side — see
        // HudBoundsTests' own note; the shelf stays first, the forecast moves, nothing else does.)
        BuildShelfSection(state, passesToday);
        BuildUnshelvedSection(state);
        BuildForecastSection(state);
        BuildRivalSection(state);
    }

    /// <summary>The one place this panel's confirmation line changes — and the one place it is made
    /// visible. See <see cref="EnsureBuilt"/>'s note on why it starts hidden.</summary>
    /// <summary>How the feedback line names an item: "the Buckler", never its internal id ("I1"),
    /// which is a sim key and means nothing to the player.</summary>
    private string ItemLabel(int itemId) =>
        Adapter?.CurrentState.Items.TryGetValue(itemId, out var item) == true && item is not null
            ? $"the {item.Name}"
            : "the item";

    private void SetShopFeedback(string text)
    {
        _feedback!.Text = text;
        _feedback.Visible = !string.IsNullOrEmpty(text);
    }

    /// <summary>
    /// U2 (plan "who would buy this"): surfaces <see cref="HeroForecast.ForShelfAsItStands"/> —
    /// the same "as the shelf stands" shadow-tick the CLI's hero card already prints
    /// (<c>Program.PrintHeroCard</c>) — for every living hero, right where the player is standing
    /// when they make the sell-the-good-one-or-hold-it-for-the-hero-who-needs-it call. Read-only:
    /// no action queued, no sim mutation, recomputed fresh every <see cref="Refresh"/> off the
    /// live <c>state</c> so it can never go stale against a reprice/stock/unstock that just landed.
    ///
    /// <para>Wording is deliberately the CLI's own ("as the shelf stands: would buy X — reason" /
    /// "would buy nothing — reason") with only the hero's name prefixed — two phrasings of one
    /// forecast is a drift bug waiting to happen.</para>
    /// </summary>
    /// <para><b>481px re-lay (owner ruling 2026-09-14).</b> A <see cref="UiKit.Disclosure"/>, not a
    /// Section. This block renders one line PER LIVING HERO — six of them on a full roster — and it
    /// sits between "Your Shelf" and "Unshelved Crafts", i.e. between the drop TARGET and the drag
    /// SOURCE of this panel's core verb. In a 481px drawer that is the whole reason
    /// <c>RealDragOntoShelfTests</c> cannot get both ends of the gesture on screen at once. Folding
    /// it keeps the forecast exactly where it is (moving it was tried and reverted — see
    /// <c>HudBoundsTests</c>' own note) and returns ~5 rows of height to the two sections that
    /// actually need to be co-visible. The header still counts the buyers, so the sell-or-hold
    /// decision never depends on opening it.</para>
    private void BuildForecastSection(GameState state)
    {
        var section = UiKit.Disclosure("Who Would Buy This");
        _content!.AddChild(section.Root);

        if (state.Player.Shelf.IsEmpty)
        {
            section.Summary.Text = "nothing shelved yet";
            AddLabel(section.Body, "Nothing on the shelf to forecast — stock something first.");
            return;
        }

        var aliveHeroes = state.Heroes.Values.Where(h => h.Alive).ToList();
        if (aliveHeroes.Count == 0)
        {
            section.Summary.Text = "no heroes in town";
            AddLabel(section.Body, "  (no heroes in town to forecast for)");
            return;
        }

        var wouldBuy = 0;
        foreach (var hero in aliveHeroes)
        {
            var forecast = HeroForecast.ForShelfAsItStands(state, hero.Id);
            var heroName = HeroName(hero.Id);
            if (forecast.WouldBuy)
            {
                wouldBuy++;
            }

            AddLabel(section.Body, forecast.WouldBuy
                ? $"  {heroName} — as the shelf stands: would buy {forecast.ItemName} — {forecast.Reason}"
                : $"  {heroName} — as the shelf stands: would buy nothing — {forecast.Reason}");
        }

        // The one fact the fold may not eat: whether ANYONE would buy the shelf as it stands. That
        // is the sell-or-hold call this section exists for; the per-hero reasons are the detail.
        section.Summary.Text = $"{wouldBuy} of {aliveHeroes.Count} would buy as the shelf stands";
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
    /// U8 (§11.12 plan, "shop counters identical and redundant — condense"): the ONE shelf list.
    /// <c>state.Player.Shelf</c> used to be iterated here AND again in
    /// <c>CounterPanel.BuildShelfActions</c> ("Present / Suggest"), stacked directly above this
    /// section in the same scroll — same items, same <see cref="IconRegistry.Slot"/> icon, same
    /// name/quality/price shape, different button sets, reading as duplicate UI. Every card built
    /// here now also carries Present/Suggest (see the counter-condition inside the loop below) —
    /// that method is deleted, not merely hidden.
    /// </summary>
    private void BuildShelfSection(GameState state, Dictionary<int, List<HeroPassedOnItem>> passesToday)
    {
        var section = Section("Your Shelf");
        _content!.AddChild(section.Root);

        if (state.Player.Shelf.IsEmpty)
        {
            AddLabel(section.Body, "Nothing shelved yet — craft at the forge, then stock it here.");
        }

        foreach (var entry in state.Player.Shelf)
        {
            var item = state.Items[entry.Item.Value];
            var itemId = entry.Item;

            // U5: the whole card is the drag-off-the-shelf handle (KTD-A: the drop it produces
            // routes into the SAME RemoveFromShelf seam the Unstock button calls below).
            var card = new DragHandle
            {
                Name = $"ShelfCard_{itemId.Value}",
                PreviewText = $"Unshelve {item.Name}",
                Payload = () => new Godot.Collections.Dictionary { ["kind"] = ShelvedKind, ["itemId"] = itemId.Value },
            };
            section.Body.AddChild(card);
            var cardBody = new VBoxContainer();
            card.AddChild(cardBody);

            var headerRow = AddRow(cardBody);
            headerRow.AddChild(ArtRect(
                IconRegistry.ItemArtId(item.RecipeId, item.Slot, item.Id.Value), new Vector2(ItemArtSize, ItemArtSize),
                // Caption restored (item.Name): on a manifest MISS this is the ONLY place the
                // placeholder's caption comes from — dropping it here would show the raw asset
                // key (e.g. "item-rival-blade-2") instead of the item name. On a HIT it now also
                // renders under the icon (ArtRect's real-art branch honors it) alongside the
                // ListRow's own name column below — a little redundant, never wrong or ugly (the
                // same tradeoff ForgePanel's recipe cards already accept).
                IconRegistry.Slot(item.Slot), item.Name));

            // UI-5: the aligned icon|name|price|owned|action strip — Unstock (always legal, no
            // sim gate) is the shelf's one single-purpose quick action; Reprice needs its price
            // tag alongside it, so it — and the provenance popup trigger — stay in the secondary
            // controlsRow below, unchanged Names.
            var unstock = new Button { Name = $"Unstock_{itemId.Value}", Text = "Unstock" };
            unstock.Pressed += () => RemoveFromShelf(itemId.Value);
            cardBody.AddChild(ListRow(
                IconRegistry.Slot(item.Slot), $"{item.Name} [{ItemVocab.Display(item.Quality)}]", $"{entry.Price}g", "1",
                unstock, enabled: true));

            // U6 (auto pricing): names the price AND its provenance on the actual shelved item —
            // an auto-price must never look like a silent guess. Recomputed every Refresh, so a
            // Reprice that lands always re-derives suggested-vs-custom off the live entry.Price.
            var priceOrigin = AddLabel(
                cardBody, $"priced at {entry.Price}g — {PriceOrigin(entry.Price, item)}");
            priceOrigin.Name = $"PriceOrigin_{itemId.Value}";
            priceOrigin.AddThemeColorOverride("font_color", GameTheme.TextDim);

            // P2-PEOPLE-17 ("stocking a piece names the morning queue that will reach it first"):
            // absent (never a blank/invented line) unless this piece actually satisfies an accepted
            // commission right now.
            if (QueueForecastLine(state, item) is { } queueLine)
            {
                var queueLabel = AddLabel(cardBody, queueLine);
                queueLabel.Name = $"QueueForecast_{itemId.Value}";
                queueLabel.AddThemeColorOverride("font_color", GameTheme.TextDim);
            }

            var controlsRow = AddRow(cardBody);
            // U5: a reprice IS a tag flip now (design doc §B6) — MinValue stays the default 1, so
            // the tag itself can never carry (and therefore never queue) a sub-1 price.
            var priceTag = new PriceTag { Name = $"Price_{itemId.Value}", MinValue = 1, Value = entry.Price };
            priceTag.ValueChanged += price => Reprice(itemId.Value, price);
            controlsRow.AddChild(priceTag);
            // Legacy Reprice button kept (existing test looks it up by name): queues the exact
            // same action the tag's own edit would, through the same seam.
            AddButton(controlsRow, $"Reprice_{itemId.Value}", "Reprice", Verdict.Ok, () => Reprice(itemId.Value, priceTag.Value));
            // U5: "your craft writes the legends" made touchable — open the item's provenance
            // card (History entries + maker's mark + forge sub-scores) on click.
            AddButton(controlsRow, $"Provenance_{itemId.Value}", "History", Verdict.Ok, () => OnShowProvenance(itemId));

            // P2-SCREEN-35 ("follow one piece", decision-neutral link 3 verb): mark this piece as
            // the one the send-off and the night card lead with. Client-side toggle, not a queued
            // sim action — no PlayerAction exists for it because it changes no outcome (law 3).
            var following = FollowedItem.Current == itemId;
            AddButton(
                controlsRow, $"Follow_{itemId.Value}", following ? "Following ★" : "Follow", Verdict.Ok,
                () => ToggleFollow(itemId));

            // P2-PEOPLE-28 ("hold it for Torvald", decision 1 — sell the good one or hold it for
            // the hero who needs it): show only what the sim decided (law 4) — EarmarkedFor comes
            // straight off this entry, never a client-side flag. Held: name the hero and offer the
            // clear control. Open: a living-hero picker plus Hold — absent (no picker row, not a
            // disabled one) with no living hero to hold it for, mirroring Present/Suggest's own
            // genuinely-absent-not-disabled rule right below.
            var holdRow = AddRow(cardBody);
            if (entry.EarmarkedFor is { } heldFor)
            {
                var heldLabel = AddLabel(holdRow, $"Held for {HeroName(heldFor)}");
                heldLabel.Name = $"HeldFor_{itemId.Value}";
                AddButton(
                    holdRow, $"ClearHold_{itemId.Value}", "Put back on sale", Verdict.Ok,
                    () => Earmark(itemId.Value, null));
            }
            else
            {
                var holdCandidates = state.Heroes.Values.Where(h => h.Alive).OrderBy(h => h.Id.Value).ToList();
                if (holdCandidates.Count > 0)
                {
                    var holdPick = new OptionButton { Name = $"HoldPick_{itemId.Value}" };
                    foreach (var candidate in holdCandidates)
                    {
                        holdPick.AddItem(candidate.Name);
                        holdPick.SetItemMetadata(holdPick.ItemCount - 1, candidate.Id.Value);
                    }

                    holdPick.Select(0);
                    holdRow.AddChild(holdPick);
                    AddButton(
                        holdRow, $"Hold_{itemId.Value}", "Hold for…", Verdict.Ok,
                        () => Earmark(itemId.Value, holdPick.GetItemMetadata(
                            holdPick.Selected < 0 ? 0 : holdPick.Selected).AsInt32()));
                }
            }

            // U8 (§11.12 plan, "shop counters identical and redundant — condense"): Present/Suggest
            // used to render in CounterPanel.BuildShelfActions — a SECOND full iteration of this
            // same Player.Shelf, stacked directly above this list in the same scroll, same item/
            // icon/name/price, different buttons. That method is gone; these two verbs now live on
            // THIS card instead, and only exist at all while a customer is actually at the counter
            // (CounterHandlers.RequireActiveSession's own gate, mirrored) — genuinely ABSENT, not
            // disabled-and-present, when there is no one to present to, so the row never grows a
            // dead control. CounterPanel.QueuePresent/QueueSuggest are the SAME seams the counter
            // desk's drag-drop and handshake gestures call (KTD-A) — this is a second entry point
            // into them, not a second implementation.
            if (state.Counter is { Closed: false } counter && counter.Active is not null)
            {
                var counterRow = AddRow(cardBody);
                AddButton(counterRow, $"Present_{itemId.Value}", "Offer it", Verdict.Ok, () => _counter!.QueuePresent(itemId));
                AddButton(counterRow, $"Suggest_{itemId.Value}", "Suggest", Verdict.Ok, () => _counter!.QueueSuggest(itemId, item.Name));
            }

            if (passesToday.TryGetValue(itemId.Value, out var passes))
            {
                foreach (var pass in passes)
                {
                    var reason = AddLabel(cardBody, $"    {HeroName(pass.Hero)} passed: {pass.Reason}");
                    reason.AddThemeColorOverride("font_color", GameTheme.RejectionColor);
                }
            }
        }

        // U5: cosmetic empty-slot placeholders — the "back room strip" onto which an unshelved
        // craft's DragHandle can be dropped. Shelf position never reaches the seam (out of scope
        // per the plan), so a fixed count is exactly as meaningful as any other. Widened past
        // ItemArtSize (R7-class guard, LayoutTests.MinReadableWidth = 100px): an HBox sibling
        // caps a non-expand child to its own CustomMinimumSize, so a bare 56px art-tile square
        // squeezed the "+ shelve here" label into the one-character-per-line collapse.
        var slotsRow = AddRow(section.Body);
        for (var i = 0; i < EmptyShelfSlotCount; i++)
        {
            var slot = new DropZone
            {
                Name = $"EmptyShelfSlot_{i}",
                CustomMinimumSize = new Vector2(EmptyShelfSlotWidth, ItemArtSize),
                Accepts = data => data.TryGetValue("kind", out var kind) && kind.AsString() == UnshelvedKind,
                Drop = data => PlaceOnShelf(data["itemId"].AsInt32(), data["price"].AsInt32()),
                // A slot that says "+ shelve here" reads as a button, and a first-time player
                // clicks it. It used to be a drag target only, so the click did nothing — while
                // the real Stock button sat below the bottom of the 648px window.
                Clicked = StockFirstUnshelved,
                MouseDefaultCursorShape = CursorShape.PointingHand,
                TooltipText = "Click to shelve your next finished craft, or drag one here.",
            };
            var slotLabel = new Label
            {
                Text = "+ shelve here",
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.Off,
                CustomMinimumSize = new Vector2(EmptyShelfSlotWidth, 0),
            };
            slot.AddChild(slotLabel);
            slotsRow.AddChild(slot);
        }
    }

    /// <summary>What a click on an empty shelf slot does: presses the first unshelved craft's own
    /// Stock button, so it goes through exactly the gate and the price that button would use. Does
    /// nothing when there is no craft waiting (the shelf's own line already says so).</summary>
    private void StockFirstUnshelved()
    {
        if (_content is null)
        {
            return;
        }

        foreach (var node in _content.FindChildren("Stock_*", nameof(Button), recursive: true, owned: false))
        {
            if (node is Button { Disabled: false } stock)
            {
                stock.EmitSignal(BaseButton.SignalName.Pressed);
                return;
            }
        }
    }

    private void BuildUnshelvedSection(GameState state)
    {
        var section = Section("Unshelved Crafts");
        _content!.AddChild(section.Root);

        // U5: the "back room" landing strip — drop a shelved item's DragHandle here to pull it
        // back off the shelf (routes into the SAME RemoveFromShelf seam the Unstock button
        // calls). Present regardless of how many unshelved crafts there are.
        var backRoom = new DropZone
        {
            Name = "BackRoomDropZone",
            CustomMinimumSize = new Vector2(0, ListRowHeightHint),
            Accepts = data => data.TryGetValue("kind", out var kind) && kind.AsString() == ShelvedKind,
            Drop = data => RemoveFromShelf(data["itemId"].AsInt32()),
        };
        AddLabel(backRoom, "Drag a shelved item here to pull it back.");
        section.Body.AddChild(backRoom);

        var unshelved = UnshelvedPlayerCrafts(state).ToList();
        if (unshelved.Count == 0)
        {
            AddLabel(section.Body, "Nothing waiting — every craft is either shelved or worn.");
            return;
        }

        foreach (var item in unshelved)
        {
            // U5: the whole card is the drag-onto-a-shelf-slot handle, carrying the item's
            // current stock price (read live off the SpinBox alongside it at drag time — the
            // SAME value the Stock button reads). Payload is wired below once priceSpin exists.
            var card = new DragHandle
            {
                Name = $"UnshelvedCard_{item.Id.Value}",
                PreviewText = $"Shelve {item.Name}",
            };
            section.Body.AddChild(card);
            var cardBody = new VBoxContainer();
            card.AddChild(cardBody);

            var headerRow = AddRow(cardBody);
            headerRow.AddChild(ArtRect(
                IconRegistry.ItemArtId(item.RecipeId, item.Slot, item.Id.Value), new Vector2(ItemArtSize, ItemArtSize),
                // Caption restored (item.Name): on a manifest MISS this is the ONLY place the
                // placeholder's caption comes from — dropping it here would show the raw asset
                // key (e.g. "item-rival-blade-2") instead of the item name. On a HIT it now also
                // renders under the icon (ArtRect's real-art branch honors it) alongside the
                // ListRow's own name column below — a little redundant, never wrong or ugly.
                IconRegistry.Slot(item.Slot), item.Name));

            var chipRow = AddRow(cardBody);
            // P2-HONEST-11 (sim half, #685): CombatMath never reads a Trinket's stats — printing
            // its Atk/Def here was the exact lie a player reads as "this fights." UiKit.
            // TrinketChips shows the trinket's real contribution (its stamped craft modifiers, if
            // any) instead.
            if (item.Slot == ItemSlot.Trinket)
            {
                UiKit.TrinketChips(chipRow, item);
            }
            else
            {
                chipRow.AddChild(StatChip("Atk", $"{item.Stats.Attack}"));
                chipRow.AddChild(StatChip("Def", $"{item.Stats.Defense}"));
            }

            // P2-HONEST-16: SuggestedPrice.For(item) a few lines below prices this consumable
            // off the SAME Magnitude ExpeditionResolver spends healing a hero mid-run -- the
            // player setting a price for it could not see the number their own price depended on.
            if (item.Effect is { } effect)
            {
                chipRow.AddChild(StatChip("Heals", $"{effect.Magnitude}"));
            }

            // UI-5: Stock is this row's one gate-checked action — the exact soldConsumable gate
            // below (U6, mirroring ShopHandlers.ApplyStock check 3b: existence/provenance/equipped
            // are already filtered by UnshelvedPlayerCrafts, and the SpinBox floor of 1 keeps
            // prices positive) drives ListRow's own enabled/whyNot. Priced "—": the real price is
            // whatever the SpinBox alongside holds at press time, never a stale pre-filled quote.
            //
            // U6 (auto pricing, owner note "the store pricing should be auto tbh"): the SpinBox
            // now DEFAULTS to SuggestedPrice.For(item) rather than a flat 10, so a bare Stock
            // press (or a drag straight onto a shelf slot, which reads this same live Value) sells
            // at a real, item-specific price with zero pricing interaction. It stays a live,
            // editable override for anyone who wants one.
            var suggested = SuggestedPrice.For(item);
            var priceSpin = new SpinBox
            {
                Name = $"StockPrice_{item.Id.Value}",
                MinValue = 1,
                MaxValue = 99999,
                Rounded = true,
                Value = suggested,
            };
            var itemId = item.Id;
            // U5: wire the drag payload now that priceSpin exists — read live at drag-start
            // (identical to the Stock button's own read below).
            card.Payload = () => new Godot.Collections.Dictionary
            {
                ["kind"] = UnshelvedKind, ["itemId"] = itemId.Value, ["price"] = (int)priceSpin.Value,
            };
            var stock = new Button { Name = $"Stock_{item.Id.Value}", Text = "Put on the shelf" };
            stock.Pressed += () => PlaceOnShelf(itemId.Value, (int)priceSpin.Value);
            var soldConsumable = item.Effect is not null
                && state.EventLog.Any(e => e is ItemSold sold && sold.Item == itemId);
            cardBody.AddChild(ListRow(
                IconRegistry.Slot(item.Slot), $"{item.Name} [{ItemVocab.Display(item.Quality)}]", "—", "1", stock,
                enabled: !soldConsumable, whyNot: "Sold consumables don't come back."));

            var controlsRow = AddRow(cardBody);
            controlsRow.AddChild(priceSpin);
            // U6 (auto pricing): names the pre-filled price AND its provenance BEFORE the player
            // ever presses Stock, so the default never reads as a silent guess. Recomputed on
            // every edit — nudging the SpinBox off the suggestion flips it from "suggested" to
            // "custom" live, no press required to see which one is about to land.
            var priceHint = AddLabel(controlsRow, $"priced at {suggested}g — {PriceOrigin(suggested, item)}");
            priceHint.Name = $"PriceHint_{item.Id.Value}";
            priceHint.AddThemeColorOverride("font_color", GameTheme.TextDim);
            priceSpin.ValueChanged += value =>
                priceHint.Text = $"priced at {(int)value}g — {PriceOrigin((int)value, item)}";
            // U5: same provenance popup as the shelf section above.
            AddButton(controlsRow, $"Provenance_{item.Id.Value}", "History", Verdict.Ok, () => OnShowProvenance(item.Id));

            // P2-PEOPLE-17 ("stocking a piece names the morning queue that will reach it first"):
            // the exact fact the player needs at the moment they are deciding whether to Stock this
            // piece — absent (never invented) unless it actually satisfies an accepted commission.
            if (QueueForecastLine(state, item) is { } queueLine)
            {
                var queueLabel = AddLabel(cardBody, queueLine);
                queueLabel.Name = $"QueueForecast_{item.Id.Value}";
                queueLabel.AddThemeColorOverride("font_color", GameTheme.TextDim);
            }
        }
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

        if (state.RivalShelf.IsEmpty)
        {
            AddLabel(section.Body, "The rival stall sits empty.");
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

        // P2-HONEST-34: a piece a hero has paid for is closed to the shelf (ShopHandlers 3b, gear
        // included) — it no longer appears as a draggable "unshelved craft", the same double-sale
        // shape the Trinket fix above closed for worn gear.
        var sold = SaleHistory.SoldItemIds(state);
        return state.Items.Values.Where(i =>
            i.PlayerCrafted && !shelved.Contains(i.Id.Value) && !equipped.Contains(i.Id.Value)
            && !sold.Contains(i.Id.Value));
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

        var scroll = new ScrollContainer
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

        // Owner ruling 2026-09-15 ("Two fold budgets the 481px ruling could not close"): the 140px
        // scene banner is CUT so the Stock row clears the fold on open. The counter body stays —
        // decision 2 ("price for the sale or the relationship") partly lives there. This used to
        // mount UiKit.SceneBanner("panel_banner_shop") right here; ShopPanel no longer calls it at
        // all (BountyPanel/HeroPanel/TavernPanel still do, so the helper itself stays).
        _feedback = AddLabel(body, string.Empty);
        _feedback.Name = "ShopFeedback";
        // 481px re-lay: an empty confirmation line still reserved a full text row at the very top of
        // a 425px drawer body — the row a fresh open always shows blank. Godot's Container layout
        // skips a Visible=false child entirely, so starting hidden (and toggling in SetShopFeedback,
        // the only place this label's Text ever changes) reclaims that space until there is
        // something to say. Exactly the fix ForgePanel's own ForgeFeedback already shipped
        // (register #149).
        _feedback.Visible = false;

        // PA7: the counter-service body sits ABOVE the shelf sections — built once here (never
        // torn down by this panel's own Clear(_content) cycle), bound to the same Adapter, and
        // re-bound every Refresh (see call site above).
        _counter = new CounterPanel { Name = "CounterPanel" };
        _counter.OpenForgeRequested += () => OpenForgeRequested?.Invoke();
        body.AddChild(_counter);

        _content = new VBoxContainer { Name = "ShopContent" };
        body.AddChild(_content);

        // U5: added LAST (after root) so it draws over every shelf section, self-contained
        // (PKD8-style single overlay), hidden until a card's History button opens it.
        _provenance = new ProvenanceCard { Visible = false };
        AddChild(_provenance);
    }

    // ── U5: restock as placement — drag-and-drop seams ────────────────────────────────────────

    /// <summary>Number of cosmetic empty-slot placeholders drawn under Your Shelf — purely
    /// decorative (position is out of scope per the plan's Deferred section), so any fixed count
    /// is exactly as meaningful as any other.</summary>
    private const int EmptyShelfSlotCount = 3;

    /// <summary>Width (px) of an empty-shelf-slot placeholder — comfortably past
    /// <c>LayoutTests.MinReadableWidth</c> (100px) so its label never trips the R7
    /// one-character-per-line collapse canary.</summary>
    private const float EmptyShelfSlotWidth = 120f;

    /// <summary>Height (px) of the back-room drop strip in Unshelved Crafts.</summary>
    private const float ListRowHeightHint = 32f;

    /// <summary>Drag-payload discriminator for a shelved item's <see cref="DragHandle"/> (the
    /// back-room <see cref="DropZone"/> only accepts this kind).</summary>
    private const string ShelvedKind = "shelved";

    /// <summary>Drag-payload discriminator for an unshelved craft's <see cref="DragHandle"/> (an
    /// empty shelf slot's <see cref="DropZone"/> only accepts this kind).</summary>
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
    /// U5: a pick-up-able card. Godot's native drag-and-drop virtuals
    /// (<see cref="_GetDragData"/>/<see cref="Control._CanDropData"/>/<see cref="Control._DropData"/>)
    /// have no signal twin the way <c>_GuiInput</c> has its <c>GuiInput</c> C# event, so — same
    /// idiom as every other drag surface in this codebase (see <c>AlchemyBrewPuzzle.BrewCanvas</c>) —
    /// this is a small subclass. <see cref="_GetDragData"/> is the ONLY override, and it does
    /// nothing but build the payload <see cref="Payload"/> describes and show a text preview — no
    /// sim read, no action queue. A headless test drives this directly
    /// (<c>handle._GetDragData(Vector2.Zero)</c>), no mouse required.
    /// </summary>
    private sealed partial class DragHandle : PanelContainer
    {
        /// <summary>Builds this drag's payload (kind + itemId, and — for an unshelved craft —
        /// its live stock price) at drag-start time. Assigned by the caller once the values it
        /// closes over exist.</summary>
        public System.Func<Godot.Collections.Dictionary>? Payload;

        /// <summary>Text shown on the cursor while carried — cosmetic only.</summary>
        public string PreviewText = string.Empty;

        public override Variant _GetDragData(Vector2 atPosition)
        {
            SetDragPreview(new Label { Text = PreviewText });
            return Payload?.Invoke() ?? new Godot.Collections.Dictionary();
        }
    }

    /// <summary>
    /// U5: a drop target — an empty shelf slot (accepts an unshelved craft, calls
    /// <see cref="PlaceOnShelf"/>) or the back-room strip (accepts a shelved item, calls
    /// <see cref="RemoveFromShelf"/>). Both overrides are the one-line seam calls KTD-A requires;
    /// <see cref="_CanDropData"/> only ever tests the payload shape, never mutates anything. A
    /// headless test drives this directly (<c>zone._DropData(Vector2.Zero, payload)</c>), no
    /// mouse required.
    /// </summary>
    private sealed partial class DropZone : PanelContainer
    {
        public System.Func<Godot.Collections.Dictionary, bool>? Accepts;
        public System.Action<Godot.Collections.Dictionary>? Drop;

        /// <summary>Optional: what a plain left click on the zone does.</summary>
        public System.Action? Clicked;

        private bool _pressedInside;

        public override void _GuiInput(InputEvent @event)
        {
            if (Clicked is null || @event is not InputEventMouseButton { ButtonIndex: MouseButton.Left } button)
            {
                return;
            }

            if (button.Pressed)
            {
                _pressedInside = true;
                return;
            }

            // A click is a press and a release both inside the slot; dragging out cancels it.
            var inside = new Rect2(Vector2.Zero, Size).Grow(0.5f).HasPoint(button.Position);
            if (_pressedInside && inside)
            {
                Clicked();
                AcceptEvent();
            }

            _pressedInside = false;
        }

        public override bool _CanDropData(Vector2 atPosition, Variant data) =>
            Accepts is not null && data.VariantType == Variant.Type.Dictionary && Accepts(data.AsGodotDictionary());

        public override void _DropData(Vector2 atPosition, Variant data) =>
            Drop?.Invoke(data.AsGodotDictionary());
    }
}
