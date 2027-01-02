#if GDUNIT_TESTS
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using GameSim;
using GameSim.Advisor;
using GameSim.Classes;
using GameSim.Contracts;
using GameSim.Drama;
using GameSim.Kernel;
using GdUnit4;
using Godot;
using GodotClient.Panels;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// P007 U3 (R12/R11/R15): the storefront rebuilt around <c>UiKit.Section</c>/<c>Card</c>/
/// <c>StatChip</c>/<c>ArtRect</c> — every scenario drives the SAME sim reads (<c>state.Player.
/// Shelf</c>, unshelved player crafts, <c>state.RivalShelf</c>) and action queues
/// (<see cref="StockAction"/>/<see cref="SetPriceAction"/>/<see cref="UnstockAction"/>) the
/// pre-rethink panel used, through the real Controls (<see cref="Press"/>/
/// <see cref="PressEnabled"/>), proving only the visual composition changed.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ShopPanelTests
{
    private const int StockPrice = 42;

    [TestCase]
    public void CraftedAndStockedItem_RendersCard_WithNameQualityPriceAndControls()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);

            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var item = ui.Adapter.CurrentState.Items[itemId.Value];
            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains("Your Shelf");
            AssertThat(shopText).Contains(item.Name);
            AssertThat(shopText).Contains(item.Quality.ToString());
            AssertThat(shopText).Contains($"{StockPrice}g");

            // The shelved item is the picked one (nothing is left in hand), so its card is open.
            Find<Button>(ui.Shop, $"Unstock_{itemId.Value}");
            Find<PriceTag>(ui.Shop, $"Price_{itemId.Value}");
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>
    /// U49 ("a player can set a price, and a test proves it"): every other scenario in this file sets
    /// <c>StockPrice_{id}</c>'s value straight from C#, so the shelf price had
    /// never once been driven the way a player actually sets one. This scenario drives it through
    /// <see cref="HumanPlayer.EnterNumber"/> — a real click on the tag, real digit keys — and reads the proof off <c>state.Player.Shelf</c>, never off the
    /// widget: the widget echoing "777" would only prove Godot can display text.
    /// </summary>
    [TestCase]
    public async Task HumanPlayer_TypesAStockPrice_AndTheShelvedItemLandsAtThatPrice()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            var player = new HumanPlayer(ui);
            await player.WaitForLayout(ui.Shop); // freshly opened panel: let its rows reach their
                                                  // final position before clicking one of them.
            const int typedPrice = 777; // three digits, far above SuggestedPrice.For's usual floor —
                                         // coincidentally matching the pre-filled suggestion would hide
                                         // a capability that silently no-ops.

            // The unshelved craft's card sits below the fold on a fresh open (RealDragOntoShelfTests
            // hit the same thing) — a player scrolls to it before touching anything in it.
            var priceField = Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}");
            AssertThat(await player.ScrollIntoView(priceField))
                .OverrideFailureMessage(
                    "Could not scroll the price field into view at all — a player cannot type a price " +
                    "into a field they cannot see.")
                .IsTrue();

            await player.EnterNumber($"StockPrice_{itemId.Value}", typedPrice);

            var stockButton = Find<Button>(ui.Shop, $"Stock_{itemId.Value}");
            AssertThat(await player.ScrollIntoView(stockButton))
                .OverrideFailureMessage("Could not scroll the Stock button into view after pricing it.")
                .IsTrue();
            await player.ClickControl(stockButton, "Stock");
            ui.Adapter.AdvancePhase(); // lands the stock

            var shelved = ui.Adapter.CurrentState.Player.Shelf.Single(e => e.Item == itemId);
            AssertThat(shelved.Price)
                .OverrideFailureMessage(
                    "The typed stock price never reached the sim -- the shelved item's own price is " +
                    "the proof, not the tag's displayed value.")
                .IsEqual(typedPrice);
        }
        finally
        {
            Unmount(ui);
        }
    }

    // U25 (c): StageStrip_IsMountedOutsideTheScrollBody_SoItStaysVisibleWhilScrolling deleted —
    // the drawer's own lit customer strip (ShopPanel.Stage) it pinned is retired as redundant.
    // U4 (painted-interiors plan): the InteriorStage-hosted richer choreography that superseded it
    // was ALSO retired (InteriorStage deleted). U5 (world-and-interiors plan): ShopStage itself is
    // now deleted too — its choreography lives in Town2D.MarketLife2D (MarketLifeTests.cs), hosted
    // by the walkable market room. The gold-chip-pop coverage that survives independently of any of
    // this moved to DayAdvanceHudTests.MorningSale_PopsTheGoldChip.

    [TestCase]
    public void ShelfCard_PriceLabel_ShrinksToContent_InsteadOfStretchingFullPanelWidth()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            // UI-5: the shelf row's price now lives in its ListRow's fixed-width "Price" Label
            // (was a standalone StatChip wrapped in AddChip's ShrinkBegin fix) — same underlying
            // R7-class guard (must not stretch to the row's full width), different control.
            var price = Find<Label>(ui.Shop, "Price");
            AssertThat(price.SizeFlagsHorizontal).IsNotEqual(Control.SizeFlags.ExpandFill);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void FreshCampaign_EmptyShelf_RendersThemedEmptyState_NotBlankPanel()
    {
        var ui = MountMainUi();
        try
        {
            AssertThat(ui.Adapter.CurrentState.Player.Shelf.IsEmpty).IsTrue();

            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains("Your Shelf");
            AssertThat(shopText).Contains("craft at the forge");

            // The section itself still renders (themed panel + header), never a blank void.
            AssertThat(ui.Shop.FindChildren("*", "PanelContainer", recursive: true, owned: false).Count > 0)
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void PressingStockButton_QueuesStockAction_InPendingActions()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);

            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");

            var pending = ui.Adapter.AppliedThisPhase.OfType<StockAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].Item).IsEqual(itemId);
            AssertThat(pending[0].Price).IsEqual(StockPrice);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>P2-PEOPLE-28 ("hold it for Torvald"): the hold picker queues the exact EarmarkAction for the
    /// chosen living hero; once the sim has it, the card reads "Held for <name>" straight off
    /// ShelfEntry.EarmarkedFor (law 4) and the clear control queues the null earmark.</summary>
    [TestCase]
    public void HoldForHero_QueuesEarmark_CardReadsHeldFor_AndPutBackQueuesTheClear()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock, renders the shelf card

            var pick = Find<OptionButton>(ui.Shop, $"HoldPick_{itemId.Value}");
            AssertThat(pick.ItemCount).IsGreater(0);
            pick.Select(0);
            var heroId = pick.GetItemMetadata(0).AsInt32();
            var heroName = ui.Adapter.CurrentState.Heroes[heroId].Name;
            AssertThat(pick.GetItemText(0)).IsEqual(heroName);

            PressEnabled(ui.Shop, $"Hold_{itemId.Value}");
            var earmarks = ui.Adapter.AppliedThisPhase.OfType<EarmarkAction>().ToList();
            AssertThat(earmarks.Count).IsEqual(1);
            AssertThat(earmarks[0].Item).IsEqual(itemId);
            AssertThat(earmarks[0].Hero).IsEqual(new HeroId(heroId));

            ui.Adapter.AdvancePhase(); // re-render off the sim's own shelf entry
            var entry = ui.Adapter.CurrentState.Player.Shelf.Single(e => e.Item == itemId);
            AssertThat(entry.EarmarkedFor).IsEqual(new HeroId(heroId));
            AssertThat(Find<Label>(ui.Shop, $"HeldFor_{itemId.Value}").Text).Contains($"Held for {heroName}");

            PressEnabled(ui.Shop, $"ClearHold_{itemId.Value}");
            var clears = ui.Adapter.AppliedThisPhase.OfType<EarmarkAction>().Where(e => e.Hero is null).ToList();
            AssertThat(clears.Count).IsEqual(1);
            AssertThat(clears[0].Item).IsEqual(itemId);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void StockingWithNoPriceInteraction_AutoPricesAtTheSuggestion_AndShowsWhereItCameFrom()
    {
        // Owner playtest note, verbatim: "The store pricing should be auto tbh - focus less on
        // this for now." The player must be able to sell without ever touching a price control —
        // this drives Stock exactly as-is, with no price edit, and proves the landed price is
        // the Advisor's own SuggestedPrice, shown on screen with its provenance.
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);

            var suggested = SuggestedPrice.For(ui.Adapter.CurrentState.Items[itemId.Value]);
            var spin = Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}");
            AssertThat(spin.Value).IsEqual(suggested); // pre-filled — zero interaction needed

            // No blocking price prompt anywhere under the panel: a real modal would be an
            // AcceptDialog (ConfirmationDialog derives from it too), and none exists.
            AssertThat(ui.Shop.FindChildren("*", "AcceptDialog", recursive: true, owned: false).Count)
                .IsEqual(0);

            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var shelf = ui.Adapter.CurrentState.Player.Shelf;
            AssertThat(shelf.Count).IsEqual(1);
            AssertThat(shelf[0].Item).IsEqual(itemId);
            AssertThat(shelf[0].Price).IsEqual(suggested);

            // The UI shows the chosen price AND names it as a suggestion — never a silent guess.
            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains($"{suggested}g");
            AssertThat(shopText).Contains("suggested");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void OverridingTheSuggestedPrice_BeforeStocking_LandsTheCustomPrice_LabeledCustom()
    {
        // The suggestion must stay a default, not a floor or a lock — an override is still one
        // price change away, and once it lands the UI must stop calling it "suggested".
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            var suggested = SuggestedPrice.For(ui.Adapter.CurrentState.Items[itemId.Value]);
            var overridden = suggested + 37;

            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = overridden;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var shelf = ui.Adapter.CurrentState.Player.Shelf;
            AssertThat(shelf[0].Price).IsEqual(overridden);

            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains($"{overridden}g");
            AssertThat(shopText).Contains("custom");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ShelfItem_WithUncommittedArt_RendersSlotIconFallback_StillShowingNameAndPrice()
    {
        // KTD3 fallback path: a RecipeId no art pipeline ever generated, so ArtRect must miss
        // the manifest and render the slot-icon placeholder — never a blank hole, never a crash.
        var ui = MountMainUi(new SimAdapter(ShelfWithUncommittedArt()));
        try
        {
            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains("Mystery Blade");
            AssertThat(shopText).Contains("15g");

            var placeholders = ui.Shop.FindChildren("ArtRectFallback", "PanelContainer", recursive: true, owned: false);
            AssertThat(placeholders.Count > 0).IsTrue();
            AssertThat(RenderedText(placeholders[0])).Contains("Mystery Blade"); // never the raw art key
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void VeteranHero_PassesOnPoorShelfItem_QualityTooLowReasonRendersUnderTheCard()
    {
        // U9 ("quality gets teeth"): a real Morning tick where every hero is a deep-floor
        // veteran and the only shelf item is Poor-grade proves the refusal reason is surfaced —
        // no HeroShoppingSystem/ShoppingAi mocking, the same real sim tick every other ShopPanel
        // scenario in this file drives.
        var ui = MountMainUi(new SimAdapter(VeteranPartyWithPoorShelfItemState()));
        try
        {
            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(DayPhase.Morning);
            ui.OpenPanel("Shop"); // U21: RefreshAll only refreshes the currently open drawer — open
                                  // it BEFORE the tick so the post-tick pass reasons actually render.

            ui.Adapter.AdvancePhase(); // Morning: every veteran evaluates and refuses the Poor item

            var passes = ui.Adapter.LastEvents.OfType<HeroPassedOnItem>().ToList();
            AssertThat(passes.Count).IsGreater(0);

            var shopText = RenderedText(ui.Shop);
            AssertThat(shopText).Contains("veteran");
            AssertThat(shopText).Contains("bring common or better"); // gate-b retune: gate is Common now (Poor still refused)

            // The item is still on the shelf (every veteran refused it) — proves this is the
            // "passed" render path, not a sale.
            AssertThat(ui.Adapter.CurrentState.Player.Shelf.Any(e => e.Item == PoorItemId)).IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    private static readonly ItemId PoorItemId = new(9101);

    /// <summary>Every default hero bumped to the U9 veteran floor threshold, gear cleared, gold
    /// plentiful (the fixture is about the QUALITY gate, not affordability/gear-score); the only
    /// shelf item is a Poor-grade weapon light enough for every class (mystic included) to
    /// consider; the rival shelf is cleared so nothing else competes for a hero's single buy.</summary>
    private static GameState VeteranPartyWithPoorShelfItemState()
    {
        var baseState = GameComposition.NewCampaign(9101);
        var item = new Item(
            PoorItemId, "test-veteran-quality-gate", "Rusty Test Blade", ItemSlot.Weapon,
            QualityGrade.Poor, new ItemStats(Attack: 5, Defense: 0, Weight: 3),
            new MakersMark("You", 1), ImmutableList<ItemHistoryEntry>.Empty);

        var heroes = baseState.Heroes.Values
            .Select(h => h with { Gold = 500, Gear = GearSet.Empty, DeepestFloorReached = 3 })
            .ToImmutableSortedDictionary(h => h.Id.Value, h => h);

        return baseState with
        {
            Heroes = heroes,
            RivalShelf = ImmutableList<ShelfEntry>.Empty,
            Items = baseState.Items.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, 8)) },
        };
    }

    /// <summary>Buy 2x copper then craft the scripted dagger, driven directly through the
    /// adapter (setup only — Forge interaction is exercised by MainUiTests/PlayableLoopTests).
    /// Leaves the sim with one unshelved player craft.</summary>
    private static ItemId CraftDagger(MainUi ui)
    {
        ui.Adapter.Queue(new BuyMaterialAction(ScriptedSession.CraftMaterial, ScriptedSession.CopperNeeded));
        ui.Adapter.AdvancePhase(); // Morning: buy lands
        ui.Adapter.Queue(new CraftAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial));
        ui.Adapter.AdvancePhase(); // Expedition: craft lands
        AssertThat(ui.Adapter.LastRejections.Count).IsEqual(0);
        ui.OpenPanel("Shop"); // U21: RefreshAll is visibility-gated — open it so the new unshelved
                              // craft's row (SpinBox/Stock button) actually exists to find/press
        return ScriptedSession.CraftedItem(ui.Adapter.CurrentState);
    }

    private static readonly ItemId MysteryItemId = new(501);

    private static GameState ShelfWithUncommittedArt()
    {
        var baseState = GameFactory.NewGame(9001);
        var item = new Item(
            MysteryItemId, "no-such-recipe-in-any-manifest", "Mystery Blade", ItemSlot.Weapon,
            QualityGrade.Common, new ItemStats(5, 0, 3), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty);

        return baseState with
        {
            Items = ImmutableSortedDictionary<int, Item>.Empty.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, 15)) },
        };
    }

    // ── U5 (plan 2026-07-28-002, design doc §B6): restock as placement + price tags ────────────
    // KTD-A: every gesture (drag/drop, tag flip) terminates in the SAME public seam the pre-U5
    // button already called (PlaceOnShelf/RemoveFromShelf/Reprice), so these scenarios drive the
    // ACTUAL gesture — Control's `_GetDragData`/`_CanDropData`/`_DropData` are public virtuals
    // inherited from `Control`, so a plain `Control`-typed find can invoke the overrides on the
    // (private) DragHandle/DropZone subclasses directly — no mouse, no OS drag required.

    [TestCase]
    public void DropOnEmptyShelfSlot_QueuesTheIdenticalStockAction_TheStockButtonWouldProduce()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            const int price = 77;
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = price;

            // Pick up the unshelved craft's card exactly as a real drag would: _GetDragData reads
            // the SAME price the card shows and its button sells at.
            var dragSource = Find<Control>(ui.Shop, $"UnshelvedCard_{itemId.Value}");
            var payload = dragSource._GetDragData(Vector2.Zero);

            var dropZone = Find<Control>(ui.Shop, "EmptyShelfSlot_0");
            AssertThat(dropZone._CanDropData(Vector2.Zero, payload)).IsTrue();
            dropZone._DropData(Vector2.Zero, payload);

            var pending = ui.Adapter.AppliedThisPhase.OfType<StockAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].Item).IsEqual(itemId);
            AssertThat(pending[0].Price).IsEqual(price);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>#1011 Wave 5: click an empty slot, pick an item, set the price. The click opens the
    /// card on the newest craft in hand and sells nothing by itself.</summary>
    [TestCase]
    public void ClickingAnEmptyShelfSlot_OpensTheCardOnTheNewestCraft_AndShelvesNothing()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 1, inHand: 2)));
        try
        {
            ui.OpenPanel("Shop");
            PickInShop(ui, FirstShelvedId);
            AssertThat(ui.Shop.FindChild($"Price_{FirstShelvedId}", recursive: true, owned: false)).IsNotNull();

            ClickBox(ui.Shop, "EmptyShelfSlot_0");

            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId + 1}", recursive: true, owned: false))
                .OverrideFailureMessage("The card did not turn to the newest craft in hand.")
                .IsNotNull();
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<StockAction>().Count()).IsEqual(0);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void TheShelf_IsFiveSlots_AndAFullRowOpensAnother()
    {
        foreach (var (shelved, empties) in new[] { (0, 5), (1, 4), (4, 1), (5, 5), (7, 3) })
        {
            var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved, inHand: 0)));
            try
            {
                ui.OpenPanel("Shop");
                AssertThat(CountSlots(ui, "ShelfCard_")).IsEqual(shelved);
                AssertThat(CountSlots(ui, "EmptyShelfSlot_"))
                    .OverrideFailureMessage($"{shelved} item(s) shelved should leave {empties} empty slots.")
                    .IsEqual(empties);
            }
            finally
            {
                Unmount(ui);
            }
        }
    }

    [TestCase]
    public void PickingATile_ThenPlus_ThenPutOnTheShelf_ShelvesThatItemOnceAtThatPrice()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 0, inHand: 2)));
        try
        {
            ui.OpenPanel("Shop");
            PickInShop(ui, FirstInHandId); // the older one, not the default
            var suggested = SuggestedPrice.For(ui.Adapter.CurrentState.Items[FirstInHandId]);
            PressEnabled(ui.Shop, "PriceUp");
            PressEnabled(ui.Shop, "PriceUp");
            PressEnabled(ui.Shop, "PriceDown");
            PressEnabled(ui.Shop, $"Stock_{FirstInHandId}");

            var entry = ui.Adapter.CurrentState.Player.Shelf.Single();
            AssertThat(entry.Item.Value).IsEqual(FirstInHandId);
            AssertThat(entry.Price).IsEqual(suggested + 1);

            // The card moves on to the craft still in hand.
            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId + 1}", recursive: true, owned: false)).IsNotNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>A typed price belongs to the craft it was typed for: it survives a rebuild and never
    /// leaks onto the next item.</summary>
    [TestCase]
    public void APriceSetInHand_SurvivesARefresh_AndStaysWithItsItem()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 0, inHand: 2)));
        try
        {
            ui.OpenPanel("Shop");
            Find<PriceTag>(ui.Shop, $"StockPrice_{FirstInHandId + 1}").Value = 77;
            ui.Shop.Refresh();
            AssertThat(Find<PriceTag>(ui.Shop, $"StockPrice_{FirstInHandId + 1}").Value).IsEqual(77);

            PickInShop(ui, FirstInHandId);
            AssertThat(Find<PriceTag>(ui.Shop, $"StockPrice_{FirstInHandId}").Value)
                .IsEqual(SuggestedPrice.For(ui.Adapter.CurrentState.Items[FirstInHandId]));

            // Pricing the second craft leaves the first one's price alone, and a drag sells at it.
            Find<PriceTag>(ui.Shop, $"StockPrice_{FirstInHandId}").Value = 31;
            var payload = Find<Control>(ui.Shop, $"UnshelvedCard_{FirstInHandId + 1}")._GetDragData(Vector2.Zero);
            Find<Control>(ui.Shop, "EmptyShelfSlot_0")._DropData(Vector2.Zero, payload);
            AssertThat(ui.Adapter.CurrentState.Player.Shelf.Single().Price).IsEqual(77);
            AssertThat(Find<PriceTag>(ui.Shop, $"StockPrice_{FirstInHandId}").Value).IsEqual(31);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Repricing rebuilds the panel after every digit. The tag used to lose the keyboard
    /// with it, so a typed "25" landed as 2.</summary>
    [TestCase]
    public async Task HumanPlayer_TypesATwoDigitReprice_AndBothDigitsLand()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 1, inHand: 0)));
        try
        {
            ui.OpenPanel("Shop");
            var player = new HumanPlayer(ui);
            await player.WaitForLayout(ui.Shop);
            AssertThat(await player.ScrollIntoView(Find<PriceTag>(ui.Shop, $"Price_{FirstShelvedId}"))).IsTrue();
            await player.EnterNumber($"Price_{FirstShelvedId}", 25);

            AssertThat(ui.Adapter.CurrentState.Player.Shelf.Single().Price).IsEqual(25);

            // A second price starts over instead of appending (it used to read 2530).
            await player.EnterNumber($"Price_{FirstShelvedId}", 30);
            AssertThat(ui.Adapter.CurrentState.Player.Shelf.Single().Price).IsEqual(30);

            player.Tap(Key.Backspace);
            player.Tap(Key.Key7);
            await SettleLayout(ui);
            AssertThat(ui.Adapter.CurrentState.Player.Shelf.Single().Price).IsEqual(37);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>A consumable that already sold cannot be shelved again, by the button or by a drag.</summary>
    [TestCase]
    public void ASoldConsumable_CanBeNeitherPressedNorDraggedOntoTheShelf()
    {
        var world = UnshelvedConsumableState();
        var sold = new ItemSold(ConsumableTestItemId, new HeroId(1), 5, FromPlayerShop: true);
        var ui = MountMainUi(new SimAdapter(world with { EventLog = world.EventLog.Add(sold) }));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Button>(ui.Shop, $"Stock_{ConsumableTestItemId.Value}").Disabled).IsTrue();
            var payload = Find<Control>(ui.Shop, $"UnshelvedCard_{ConsumableTestItemId.Value}")._GetDragData(Vector2.Zero);
            AssertThat(Find<Control>(ui.Shop, "EmptyShelfSlot_0")._CanDropData(Vector2.Zero, payload)).IsFalse();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>One card serves every item, so a keyboard player must be able to change which.</summary>
    [TestCase]
    public async Task AKeyboardPlayer_PicksATile_WithFocusAndEnter()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 0, inHand: 2)));
        try
        {
            ui.OpenPanel("Shop");
            var player = new HumanPlayer(ui);
            await player.WaitForLayout(ui.Shop);
            Find<Control>(ui.Shop, $"UnshelvedCard_{FirstInHandId}").GrabFocus();
            player.Tap(Key.Enter);
            await SettleLayout(ui);

            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId}", recursive: true, owned: false)).IsNotNull();
            AssertThat(Find<Control>(ui.Shop, $"UnshelvedCard_{FirstInHandId}").HasFocus())
                .OverrideFailureMessage("The rebuild dropped keyboard focus, so the player loses their place.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>The craft result card opens the shop on the piece just made.</summary>
    [TestCase]
    public void FocusUnshelved_PicksThatCraft_AndIgnoresAnItemThatIsNotInHand()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 1, inHand: 2)));
        try
        {
            ui.OpenPanel("Shop");
            ui.Shop.FocusUnshelved(FirstInHandId);
            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId}", recursive: true, owned: false)).IsNotNull();

            ui.Shop.FocusUnshelved(FirstShelvedId);
            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId}", recursive: true, owned: false))
                .OverrideFailureMessage("An id that is not in hand must leave the picked craft alone.")
                .IsNotNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>#1019: id, mark and history ride through shelving, repricing and taking back.</summary>
    [TestCase]
    public void AnItem_KeepsItsIdMarkAndHistory_ThroughStockRepriceAndTakingBack()
    {
        var ui = MountMainUi(new SimAdapter(ShelfAndHandState(shelved: 0, inHand: 1)));
        try
        {
            ui.OpenPanel("Shop");
            var before = ui.Adapter.CurrentState.Items[FirstInHandId];

            PressEnabled(ui.Shop, $"Stock_{FirstInHandId}");
            PressEnabled(ui.Shop, "PriceUp");
            PressEnabled(ui.Shop, $"Unstock_{FirstInHandId}");

            var after = ui.Adapter.CurrentState.Items[FirstInHandId];
            AssertThat(after.Id).IsEqual(before.Id);
            AssertThat(after.Mark).IsEqual(before.Mark);
            AssertThat(after.History.SequenceEqual(before.History)).IsTrue();
            AssertThat(ui.Shop.FindChild($"Stock_{FirstInHandId}", recursive: true, owned: false)).IsNotNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    private const int FirstShelvedId = 9900;
    private const int FirstInHandId = 9950;

    private static GameState ShelfAndHandState(int shelved, int inHand)
    {
        var baseState = GameFactory.NewGame(9900);
        Item Make(int id) => new(
            new ItemId(id), "test-recipe", $"Test Blade {id}", ItemSlot.Weapon, QualityGrade.Common,
            new ItemStats(Attack: 5, Defense: 0, Weight: 2), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty);
        var onShelf = Enumerable.Range(FirstShelvedId, shelved).Select(Make).ToList();
        var items = onShelf.Concat(Enumerable.Range(FirstInHandId, inHand).Select(Make))
            .ToImmutableSortedDictionary(i => i.Id.Value, i => i);
        return baseState with
        {
            Items = items,
            Player = baseState.Player with { Shelf = onShelf.Select(i => new ShelfEntry(i.Id, 10)).ToImmutableList() },
        };
    }

    private static int CountSlots(MainUi ui, string prefix) =>
        ui.Shop.FindChildren($"{prefix}*", "PanelContainer", recursive: true, owned: false).Count;

    /// <summary>From review: press inside a slot, drag off it, release — that is a cancelled click
    /// and must not open anything.</summary>
    [TestCase]
    public void PressingAShelfSlot_ThenReleasingOutsideIt_PicksNothing()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            var slot = Find<Control>(ui.Shop, $"ShelfCard_{itemId.Value}");
            var card = Find<Control>(ui.Shop, "PickedItemCard");
            slot._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true });
            slot._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(-40f, -40f),
            });

            AssertThat(Find<Control>(ui.Shop, "PickedItemCard") == card)
                .OverrideFailureMessage("Releasing the mouse outside the slot still rebuilt the card, so it counted as a click.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void DragShelvedItemOffTheShelf_QueuesTheIdenticalUnstockAction_TheUnstockButtonWouldProduce()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var dragSource = Find<Control>(ui.Shop, $"ShelfCard_{itemId.Value}");
            var payload = dragSource._GetDragData(Vector2.Zero);

            var dropZone = Find<Control>(ui.Shop, "BackRoomDropZone");
            AssertThat(dropZone._CanDropData(Vector2.Zero, payload)).IsTrue();
            dropZone._DropData(Vector2.Zero, payload);

            var pending = ui.Adapter.AppliedThisPhase.OfType<UnstockAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].Item).IsEqual(itemId);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ShelfSlotDropZone_RejectsAShelvedItemsPayload_AndBackRoomRejectsAnUnshelvedOne()
    {
        // The two drop zones are NOT interchangeable — a shelved-item payload dropped on a shelf
        // slot (or an unshelved-craft payload dropped on the back room) must be refused so the
        // wrong drag can never masquerade as the right one.
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var shelfPayload = Find<Control>(ui.Shop, $"ShelfCard_{itemId.Value}")._GetDragData(Vector2.Zero);
            AssertThat(Find<Control>(ui.Shop, "EmptyShelfSlot_0")._CanDropData(Vector2.Zero, shelfPayload)).IsFalse();

            Variant unshelvedPayload =
                new Godot.Collections.Dictionary { ["kind"] = "unshelved", ["itemId"] = itemId.Value, ["price"] = 5 };
            AssertThat(Find<Control>(ui.Shop, "BackRoomDropZone")._CanDropData(Vector2.Zero, unshelvedPayload)).IsFalse();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void PriceTagEdit_QueuesSetPriceAction_WithExactlyTheShownInteger()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var tag = Find<PriceTag>(ui.Shop, $"Price_{itemId.Value}");
            tag.SetValue(123);

            AssertThat(tag.Value).IsEqual(123);
            var pending = ui.Adapter.AppliedThisPhase.OfType<SetPriceAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].Item).IsEqual(itemId);
            AssertThat(pending[0].Price).IsEqual(123);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void PriceTag_CanNeverQueueAPriceBelowOne()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            Find<PriceTag>(ui.Shop, $"StockPrice_{itemId.Value}").Value = StockPrice;
            PressEnabled(ui.Shop, $"Stock_{itemId.Value}");
            ui.Adapter.AdvancePhase(); // lands the stock

            var tag = Find<PriceTag>(ui.Shop, $"Price_{itemId.Value}");
            tag.SetValue(-50); // below the floor — the tag itself must clamp, never queue it raw

            AssertThat(tag.Value).IsEqual(1);
            var pending = ui.Adapter.AppliedThisPhase.OfType<SetPriceAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].Item).IsEqual(itemId);
            AssertThat(pending[0].Price).IsEqual(1);

            // Nudging further down (already at the floor) must not re-queue a duplicate action —
            // PriceTag.SetValue is a no-op once clamped-value == current value.
            tag.Nudge(-10);
            AssertThat(tag.Value).IsEqual(1);
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<SetPriceAction>().Count()).IsEqual(1);
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── U2 (plan "who would buy this"): HeroForecast.ForShelfAsItStands surfaced read-only ─────
    // (sim/GameSim/Advisor/HeroForecast.cs) — was called by the CLI's hero card and by nothing in
    // the Godot client, so the player was choosing sell-or-hold blind while the sim already knew
    // the answer. Same forecast-exactness guarantee the sim tests pin (HeroForecastTests.cs):
    // this only proves the PRESENTATION reads it correctly, never re-derives the verdict itself.

    [TestCase]
    public void AShelvedItemAHeroWouldBuy_NamesThatHero_OnItsSlotAndItsCard()
    {
        var ui = MountMainUi(new SimAdapter(KnownBuyerAndItemState()));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Label>(ui.Shop, $"Buyer_{KnownForecastItemId.Value}").Text)
                .StartsWith("Torvald").Contains("…"); // the slot is narrower than this name; the card has it whole
            AssertThat(Find<Label>(ui.Shop, $"WouldBuy_{KnownForecastItemId.Value}").Text)
                .StartsWith("As the shelf stands, ").Contains(KnownForecastHeroName);
            AssertThat(ui.Shop.FindChild("NobodyWants", recursive: true, owned: false)).IsNull();
            AssertThat(RenderedText(ui.Shop)).NotContains("Who Would Buy This"); // the folded list it replaces
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>A long name is cut before the count, and the line always fits its slot.</summary>
    [TestCase]
    public async Task ALongBuyerName_KeepsTheCount_AndFitsTheSlot()
    {
        var world = KnownBuyerAndItemState();
        var first = world.Heroes.Values.First(h => h.Name == KnownForecastHeroName);
        world = world with { Heroes = world.Heroes.ToImmutableSortedDictionary(
            p => p.Key, p => first with { Id = p.Value.Id, Name = $"{KnownForecastHeroName} {p.Key}" }) };
        var ui = MountMainUi(new SimAdapter(world));
        try
        {
            ui.Town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            ui.OpenPanel("Shop");
            await SettleLayout(ui);

            var label = Find<Label>(ui.Shop, $"Buyer_{KnownForecastItemId.Value}");
            AssertThat(label.Text).EndsWith($" +{world.Heroes.Count - 1}");
            AssertThat(UiKit.WidestTextWidth([label.Text], GameTheme.BodyFontSize))
                .OverrideFailureMessage($"\"{label.Text}\" is wider than its {label.Size.X}px slot, so part of it is clipped.")
                .IsLessEqual(label.Size.X);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void NobodyWants_LeavesOutCommissionedPiecesAndConsumables_AndTellsTwinsApart()
    {
        var kael = QueueForecastHero(1, "Kael", gold: 0); // can afford nothing, so the forecast names no buyer
        var sword = QueueForecastWeapon(1, "Iron Sword");
        var commission = new Commission(kael.Id, ItemSlot.Weapon, QualityGrade.Common, DeadlineDay: 99, PremiumGold: 40)
        {
            Accepted = true,
        };
        var heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(1, kael);

        var ui = MountMainUi(new SimAdapter(QueueForecastWorld(heroes, sword, shelfPrice: 20, commission)));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(ui.Shop.FindChild("NobodyWants", recursive: true, owned: false))
                .OverrideFailureMessage("A piece that fills an accepted commission was called unwanted.")
                .IsNull();
        }
        finally
        {
            Unmount(ui);
        }

        var world = QueueForecastWorld(heroes, sword, shelfPrice: 20, commission: null);
        var twin = QueueForecastWeapon(2, "Iron Sword");
        var salve = UnshelvedConsumableState().Items[ConsumableTestItemId.Value];
        ui = MountMainUi(new SimAdapter(world with
        {
            Items = world.Items.Add(twin.Id.Value, twin).Add(salve.Id.Value, salve),
            Player = world.Player with
            {
                Shelf = world.Player.Shelf.Add(new ShelfEntry(twin.Id, 500)).Add(new ShelfEntry(salve.Id, 9)),
            },
        }));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Label>(ui.Shop, "NobodyWants").Text)
                .IsEqual("As the shelf stands, nobody would buy: Iron Sword at 20g, Iron Sword at 500g.");
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Losing to the rival's shelf is not being unwanted: on day 1 the shop called a piece
    /// unwanted that the first customer at the counter then bought.</summary>
    [TestCase]
    public void APieceTheRivalBeatsOnTheShelf_SaysWhoWouldBuyItAtTheCounter()
    {
        var world = KnownBuyerAndItemState();
        var plain = world.Items[KnownForecastItemId.Value] with { Stats = new ItemStats(Attack: 1, Defense: 0, Weight: 3) };
        var ui = MountMainUi(new SimAdapter(world with { Items = world.Items.SetItem(KnownForecastItemId.Value, plain) }));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Label>(ui.Shop, $"Buyer_{KnownForecastItemId.Value}").Text).IsEmpty();
            AssertThat(Find<Label>(ui.Shop, "SellsAtTheCounter").Text)
                .IsEqual($"Would sell at the counter, not off the shelf: {KnownForecastItemName} ({KnownForecastHeroName}).");
            AssertThat(ui.Shop.FindChild("NobodyWants", recursive: true, owned: false)).IsNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ACustomerWhoHasLeft_IsNotNamedAsTheCounterBuyer()
    {
        var world = KnownBuyerAndItemState();
        var gone = world.Heroes.Values.First(h => h.Name == KnownForecastHeroName);
        var next = world.Heroes.Values.First(h => h.Id != gone.Id);
        var plain = world.Items[KnownForecastItemId.Value] with { Stats = new ItemStats(Attack: 1, Defense: 0, Weight: 3) };
        var ui = MountMainUi(new SimAdapter(world with
        {
            Items = world.Items.SetItem(KnownForecastItemId.Value, plain),
            Heroes = world.Heroes.SetItem(next.Id.Value, next with { Gold = 100, Gear = GearSet.Empty }),
            Counter = CounterState.Empty with { Queue = ImmutableList.Create(next.Id), Active = next.Id },
        }));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Label>(ui.Shop, "SellsAtTheCounter").Text)
                .Contains($"({next.Name})")
                .NotContains(KnownForecastHeroName);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>The name follows the sim's answer: price it out of everyone's reach and it goes.</summary>
    [TestCase]
    public void AnItemPricedOutOfReach_LosesItsBuyer_AndIsListedAsUnwanted()
    {
        var ui = MountMainUi(new SimAdapter(KnownBuyerAndItemState()));
        try
        {
            ui.OpenPanel("Shop");
            Find<PriceTag>(ui.Shop, $"Price_{KnownForecastItemId.Value}").Value = 99999;

            AssertThat(Find<Label>(ui.Shop, $"Buyer_{KnownForecastItemId.Value}").Text).IsEmpty();
            AssertThat(ui.Shop.FindChild($"WouldBuy_{KnownForecastItemId.Value}", recursive: true, owned: false)).IsNull();
            AssertThat(Find<Label>(ui.Shop, "NobodyWants").Text)
                .IsEqual($"As the shelf stands, nobody would buy: {KnownForecastItemName}.");
        }
        finally
        {
            Unmount(ui);
        }
    }

    private const string KnownForecastHeroName = "Torvald the Forecast Buyer";
    private const string KnownForecastItemName = "Sunfire Blade";
    private static readonly ItemId KnownForecastItemId = new(93011);

    /// <summary>One hero (empty gear, plentiful gold, weapon-eligible class), one shelf item
    /// (affordable, and better than anything the rival restocks before the heroes shop) —
    /// same shape as <c>HeroForecastTests.Forecast_PredictsTheExactItemTheRealSystemThenBuys</c>
    /// (sim/GameSim.Tests/Heroes/HeroForecastTests.cs), so the forecast is guaranteed a Buy verdict
    /// rather than hoping the default roster happens to want this item.</summary>
    private static GameState KnownBuyerAndItemState()
    {
        var baseState = GameComposition.NewCampaign(9301);
        var item = new Item(
            KnownForecastItemId, "test-forecast-sword", KnownForecastItemName, ItemSlot.Weapon,
            QualityGrade.Common, new ItemStats(Attack: 40, Defense: 0, Weight: 3),
            new MakersMark("You", 1), ImmutableList<ItemHistoryEntry>.Empty);

        var buyer = baseState.Heroes.Values.First();
        var heroes = baseState.Heroes.SetItem(
            buyer.Id.Value,
            buyer with
            {
                Name = KnownForecastHeroName,
                ClassId = "vanguard",
                Gold = 100,
                Gear = GearSet.Empty,
                DeepestFloorReached = 0,
            });

        return baseState with
        {
            Heroes = heroes,
            RivalShelf = ImmutableList<ShelfEntry>.Empty,
            Items = baseState.Items.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, 20)) },
        };
    }

    // ── U7 (proof-the-player-never-sees plan): rival card art ─────────────────────────────────

    /// <summary>Same fixture shape as <c>LayoutTests.RivalShelfWorld</c> (a fresh campaign's
    /// RivalShelf starts empty — RivalRestockSystem only fills it over several real days), seeded
    /// here directly with one entry per ItemSlot so all three rival category icons are exercised
    /// in a single mount.</summary>
    private static GameState RivalShelfAllCategoriesWorld()
    {
        var weapon = GameSim.Economy.RivalCatalog.Entries.First(e => e.Slot == ItemSlot.Weapon);
        var shield = GameSim.Economy.RivalCatalog.Entries.First(e => e.Slot == ItemSlot.Shield);
        var armor = GameSim.Economy.RivalCatalog.Entries.First(e => e.Slot == ItemSlot.Armor);
        var items = new[]
            {
                GameSim.Economy.RivalCatalog.Mint(new ItemId(900), weapon),
                GameSim.Economy.RivalCatalog.Mint(new ItemId(901), shield),
                GameSim.Economy.RivalCatalog.Mint(new ItemId(902), armor),
            }
            .ToImmutableSortedDictionary(i => i.Id.Value, i => i);
        var shelf = ImmutableList.Create(
            new ShelfEntry(new ItemId(900), weapon.Price),
            new ShelfEntry(new ItemId(901), shield.Price),
            new ShelfEntry(new ItemId(902), armor.Price));

        return GameComposition.NewCampaign(9302) with { Items = items, RivalShelf = shelf };
    }

    /// <summary>
    /// U7 (proof-the-player-never-sees plan): before this unit, every rival card's ArtRect hit
    /// UiKit's no-manifest-hit placeholder branch (ArtRectFallback — a bordered box with the raw
    /// id as its caption) because AssetCatalog.ItemIconId(item.RecipeId) composed a synthetic id
    /// ("item-rival-blade-2") no PNG has ever existed for. IconRegistry.RivalCategoryArtId now
    /// resolves each rival item to one of three committed category icons instead. This proves the
    /// real-art branch (ArtRectCaptioned) renders for all three slots, and the placeholder never
    /// does — a card-level assertion, not just the id-resolution census in
    /// AssetResolutionCensusTests/ArtWiringCoverageTests.
    /// </summary>
    [TestCase]
    public async Task RivalCards_EveryCategory_RenderRealArt_NeverThePlaceholderBox()
    {
        var ui = MountMainUi(new SimAdapter(RivalShelfAllCategoriesWorld()));
        try
        {
            ui.OpenPanel("Shop");
            await SettleLayout(ui);

            foreach (var itemId in new[] { 900, 901, 902 })
            {
                var card = Find<PanelContainer>(ui.Shop, $"RivalCard_{itemId}");
                AssertThat(card.FindChild("ArtRectFallback", recursive: true, owned: false))
                    .OverrideFailureMessage(
                        $"RivalCard_{itemId} rendered the generic slot placeholder instead of its "
                        + "category icon — see IconRegistry.RivalCategoryArtId.")
                    .IsNull();
                AssertThat(card.FindChild("ArtRectCaptioned", recursive: true, owned: false))
                    .IsNotNull();
            }
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── U8 (§11.12 plan, "shop counters identical and redundant — condense") ────────────────────

    private static readonly ItemId CondensedShelfItemId = new(9401);

    /// <summary>One shelved item, one hero already promoted to Active at the counter — the exact
    /// state under which Present/Suggest must appear ON the shelf card (see <see
    /// cref="ShelvedItem_AppearsInExactlyOneRow_NotTwo"/>/<see
    /// cref="PresentAndSuggest_RenderOnlyWhileACustomerIsActive"/>).</summary>
    private static GameState ShelfWithActiveCustomerState()
    {
        var baseState = GameComposition.NewCampaign(9401);
        var item = new Item(
            CondensedShelfItemId, "test-recipe", "Test Blade", ItemSlot.Weapon, QualityGrade.Common,
            new ItemStats(Attack: 5, Defense: 0, Weight: 2), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty);
        var heroId = baseState.Heroes.Values.First().Id;

        return baseState with
        {
            Items = baseState.Items.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, 10)) },
            Counter = new CounterState(
                Queue: ImmutableList.Create(heroId),
                Active: heroId,
                Round: 0,
                InterestPermille: 0,
                PatienceRounds: 3,
                GoodwillPermille: 0,
                Presented: null,
                StandingOfferGold: null,
                Served: ImmutableSortedSet<int>.Empty,
                Closed: false),
        };
    }

    /// <summary>Same shelf, but the counter has never been opened (<c>Counter</c> is null) — the
    /// "no active customer" half of the same scenario.</summary>
    private static GameState ShelfWithNoActiveCustomerState()
    {
        var baseState = GameComposition.NewCampaign(9401);
        var item = new Item(
            CondensedShelfItemId, "test-recipe", "Test Blade", ItemSlot.Weapon, QualityGrade.Common,
            new ItemStats(Attack: 5, Defense: 0, Weight: 2), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty);

        return baseState with
        {
            Items = baseState.Items.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, 10)) },
        };
    }

    // ── U1 (§11.11, "tomorrow's asks, in front of tonight's shelf"): the persistent shelf header ──

    /// <summary>Test scenario 7: proves no drift the structural way — the header names whichever
    /// hero <see cref="CounterForecast.Queue"/> projects to the front, then a REAL
    /// <see cref="OpenCounterAction"/> tick is driven and its <see cref="CustomerApproached"/> event
    /// is checked against the SAME hero. Both reads go through the identical projection
    /// (<c>ShopPanel.BuildCounterHeaderSection</c> / <c>CounterHandlers.ApplyOpen</c>), so this can
    /// only fail if that extraction itself regresses.</summary>
    [TestCase]
    public void CounterHeader_NamesTheSameHeroTheCounterThenSeats()
    {
        var ui = MountMainUi(new SimAdapter(GapWorldForCounterHeader(9501)));
        try
        {
            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(DayPhase.Morning);
            ui.OpenPanel("Shop");

            var expectedFirst = CounterForecast.Queue(ui.Adapter.CurrentState)[0];
            var expectedHero = ui.Adapter.CurrentState.Heroes[expectedFirst.Hero.Value];

            var header = Find<Label>(ui.Shop, "CounterHeader");
            AssertThat(RenderedText(header)).Contains("First at the counter");
            AssertThat(RenderedText(header)).Contains(expectedHero.Name);

            // Prove it structurally: actually opening the counter must seat the SAME hero.
            ui.Adapter.Queue(new OpenCounterAction());
            ui.Adapter.AdvancePhase();
            var approached = ui.Adapter.LastEvents.OfType<CustomerApproached>().Single();
            AssertThat(approached.Hero).IsEqual(expectedFirst.Hero);
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Test scenario 8: mirrors <c>ActionLegality</c>'s own <c>OpenCounterAction</c> gate
    /// (sim/GameSim/Advisor/ActionLegality.cs:67, <c>phase == DayPhase.Morning</c>) rather than
    /// asserting an independently invented Morning-only rule.</summary>
    [TestCase]
    public void CounterHeader_IsAbsentOutsideMorning()
    {
        var ui = MountMainUi(new SimAdapter(GapWorldForCounterHeader(9502)));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(Find<Label>(ui.Shop, "CounterHeader")).IsNotNull(); // sanity: present at Morning

            AdvanceToPhase(ui, DayPhase.Evening);
            ui.OpenPanel("Shop"); // RefreshAll only refreshes the open drawer — re-open post-tick

            AssertThat(ui.Shop.FindChild("CounterHeader", recursive: true, owned: false))
                .OverrideFailureMessage("CounterHeader must be ABSENT outside Morning, not merely stale.")
                .IsNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>A fresh campaign with its lowest-HeroId hero's gear cleared — every starting hero
    /// shares the Stranger band, so ties break on HeroId ascending (<see cref="CounterForecast.Queue"/>'s
    /// own comparator), guaranteeing this hero heads the projected queue.</summary>
    private static GameState GapWorldForCounterHeader(ulong seed)
    {
        var baseState = GameComposition.NewCampaign(seed);
        var hero = baseState.Heroes.Values.First();
        var bare = hero with { Gear = GearSet.Empty };
        return baseState with { Heroes = baseState.Heroes.SetItem(bare.Id.Value, bare) };
    }

    /// <summary>Recursive descendant count by <see cref="Node.Name"/> — <see
    /// cref="UiTestSupport.Find{T}"/> only ever returns the FIRST match, which cannot by itself
    /// prove a name is unique. Local to this suite: no other test file needs a duplicate-detector.</summary>
    private static int CountDescendantsNamed(Node root, string name)
    {
        var count = 0;
        foreach (var child in root.GetChildren())
        {
            if (child.Name == name)
            {
                count++;
            }

            count += CountDescendantsNamed(child, name);
        }

        return count;
    }

    /// <summary>
    /// The pin for the whole unit (test scenario 1 of the plan): before this unit,
    /// <c>CounterPanel.BuildShelfActions</c> ("Present / Suggest") rendered a SECOND full card for
    /// every shelved item directly above this same list, in the same scroll — same item, same
    /// icon, same name/quality/price shape. That section is deleted outright, not merely emptied.
    /// </summary>
    [TestCase]
    public void ShelvedItem_AppearsInExactlyOneRow_NotTwo()
    {
        var ui = MountMainUi(new SimAdapter(ShelfWithActiveCustomerState()));
        try
        {
            ui.OpenPanel("Shop");

            AssertThat(CountDescendantsNamed(ui.Shop, $"ShelfCard_{CondensedShelfItemId.Value}"))
                .OverrideFailureMessage(
                    "A shelved item must render in exactly one card — the counter's old duplicate " +
                    "shelf list must be gone, not just hidden.")
                .IsEqual(1);

            AssertThat(RenderedText(ui.Shop).Contains("Present / Suggest"))
                .OverrideFailureMessage("The old 'Present / Suggest' section header still renders somewhere.")
                .IsFalse();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Test scenario 3: Present/Suggest are genuinely ABSENT with no active customer —
    /// never a disabled-and-present button (which would still cost a look-then-discard on every
    /// shelf item) — and present, enabled, on the SAME card once a customer is active.</summary>
    [TestCase]
    public void PresentAndSuggest_RenderOnlyWhileACustomerIsActive()
    {
        var uiNoCustomer = MountMainUi(new SimAdapter(ShelfWithNoActiveCustomerState()));
        try
        {
            uiNoCustomer.OpenPanel("Shop");

            AssertThat(uiNoCustomer.Shop.FindChild($"Present_{CondensedShelfItemId.Value}", recursive: true, owned: false))
                .OverrideFailureMessage("Present must be ABSENT with no active customer, not merely disabled.")
                .IsNull();
            AssertThat(uiNoCustomer.Shop.FindChild($"Suggest_{CondensedShelfItemId.Value}", recursive: true, owned: false))
                .OverrideFailureMessage("Suggest must be ABSENT with no active customer, not merely disabled.")
                .IsNull();
        }
        finally
        {
            Unmount(uiNoCustomer);
        }

        var uiWithCustomer = MountMainUi(new SimAdapter(ShelfWithActiveCustomerState()));
        try
        {
            uiWithCustomer.OpenPanel("Shop");

            var present = Find<Button>(uiWithCustomer.Shop, $"Present_{CondensedShelfItemId.Value}");
            var suggest = Find<Button>(uiWithCustomer.Shop, $"Suggest_{CondensedShelfItemId.Value}");
            AssertThat(present.Disabled).IsFalse();
            AssertThat(suggest.Disabled).IsFalse();

            PressEnabled(uiWithCustomer.Shop, $"Present_{CondensedShelfItemId.Value}");
            AssertThat(uiWithCustomer.Adapter.AppliedThisPhase.OfType<PresentItemAction>().Single().Item)
                .IsEqual(CondensedShelfItemId);
        }
        finally
        {
            Unmount(uiWithCustomer);
        }
    }

    /// <summary>Test scenario 2, enumerated (not sampled): every shelf/counter verb reachable
    /// before this unit is still reachable after it, under the same <see cref="Node.Name"/>s
    /// existing tests already press by.</summary>
    [TestCase]
    public void EveryShelfAndCounterVerb_IsStillReachable_ByTheSameName()
    {
        var ui = MountMainUi(new SimAdapter(ShelfWithActiveCustomerState()));
        try
        {
            ui.OpenPanel("Shop");

            foreach (var name in new[]
                     {
                         $"Unstock_{CondensedShelfItemId.Value}", "PriceDown", "PriceUp",
                         $"Provenance_{CondensedShelfItemId.Value}", $"Present_{CondensedShelfItemId.Value}",
                         $"Suggest_{CondensedShelfItemId.Value}", "CloseCounter",
                     })
            {
                AssertThat(Find<Button>(ui.Shop, name))
                    .OverrideFailureMessage($"'{name}' is no longer reachable after condensing the shelf lists.")
                    .IsNotNull();
            }

            // The three answers exist once there is an offer to answer.
            PressEnabled(ui.Shop, $"Present_{CondensedShelfItemId.Value}");
            foreach (var name in new[] { "Accept", "HoldFirm", "Counter" })
            {
                AssertThat(Find<Button>(ui.Shop, name).Disabled).IsFalse();
            }
        }
        finally
        {
            Unmount(ui);
        }

        var uiClosed = MountMainUi();
        try
        {
            uiClosed.OpenPanel("Shop");
            AssertThat(Find<Button>(uiClosed.Shop, "OpenCounter")).IsNotNull();
        }
        finally
        {
            Unmount(uiClosed);
        }
    }

    /// <summary>Test scenario 7: a reflective orphan guard over the WHOLE <c>godot/scripts</c> and
    /// <c>godot/tests</c> trees — walks the real filesystem (mirrors <c>AudioTests
    /// .EveryCue_HasAtLeastOneProductionReference</c>'s <c>ProjectSettings.GlobalizePath</c> +
    /// <c>Directory.GetFiles</c> idiom) rather than a hand-listed set of known-good ids, so the
    /// NEXT deletion (a script/test file removed without its Godot-generated <c>.cs.uid</c>
    /// sidecar) cannot leave the same class of litter this unit found and deleted
    /// (<c>ShopStage.cs.uid</c>/<c>ShopStageTests.cs.uid</c>/<c>MonsterView3D.cs.uid</c>).</summary>
    [TestCase]
    public void NoUidSidecar_ExistsWithoutItsMatchingCsFile()
    {
        foreach (var resRoot in new[] { "res://scripts", "res://tests" })
        {
            var dir = ProjectSettings.GlobalizePath(resRoot);
            var uidFiles = System.IO.Directory.GetFiles(dir, "*.cs.uid", System.IO.SearchOption.AllDirectories);

            AssertThat(uidFiles.Length)
                .OverrideFailureMessage($"Found no .cs.uid files under {dir} — did the folder move?")
                .IsGreater(0);

            foreach (var uidFile in uidFiles)
            {
                var csFile = uidFile[..^".uid".Length];
                AssertThat(System.IO.File.Exists(csFile))
                    .OverrideFailureMessage($"'{uidFile}' has no matching '{csFile}' — an orphaned Godot sidecar left behind by a deleted script.")
                    .IsTrue();
            }
        }
    }

    // ── P2-HONEST-16: ConsumableEffect.Magnitude gets a client reader ──────────────────────────
    // SuggestedPrice.For(item), a few lines below the chip row, already prices this consumable
    // off Magnitude, and ExpeditionResolver spends it healing a hero mid-run — but no
    // godot/scripts file read it before this, so the player pricing a potion could not see the
    // number their own price depended on. Driven off the fixture's OWN Magnitude constant (never
    // a hardcoded literal), so retuning the fixture moves this assertion's target with it.

    private static readonly ItemId ConsumableTestItemId = new(9601);
    private const int ConsumableTestMagnitude = 17;

    private static GameState UnshelvedConsumableState()
    {
        var baseState = GameFactory.NewGame(9601);
        var item = new Item(
            ConsumableTestItemId, "test-consumable", "Test Salve", ItemSlot.Consumable,
            QualityGrade.Common, new ItemStats(Attack: 0, Defense: 0, Weight: 0),
            new MakersMark("You", 1), ImmutableList<ItemHistoryEntry>.Empty,
            new ConsumableEffect(ConsumableKind.Heal, Magnitude: ConsumableTestMagnitude));

        return baseState with { Items = baseState.Items.Add(item.Id.Value, item) };
    }

    [TestCase]
    public void UnshelvedConsumableCraft_ShowsItsRealHealAmount_ReadFromTheItemsOwnMagnitude()
    {
        var ui = MountMainUi(new SimAdapter(UnshelvedConsumableState()));
        try
        {
            var card = Find<Control>(ui.Shop, "PickedItemCard");
            var cardText = RenderedText(card);
            AssertThat(cardText).Contains("Heals");
            AssertThat(cardText).Contains(ConsumableTestMagnitude.ToString());
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>The negative half: a gear craft (no <see cref="Item.Effect"/> at all) must render
    /// no heal amount — proves the reader is gated on real data, not always-on copy that would
    /// still read green if the magnitude silently stopped rendering for consumables.</summary>
    [TestCase]
    public void UnshelvedGearCraft_WithNoConsumableEffect_RendersNoHealAmount()
    {
        var ui = MountMainUi();
        try
        {
            var itemId = CraftDagger(ui);
            AssertThat(ui.Adapter.CurrentState.Items[itemId.Value].Effect).IsNull(); // fixture assumption
            var card = Find<Control>(ui.Shop, "PickedItemCard");
            AssertThat(RenderedText(card)).NotContains("Heals");
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── P2-HONEST-17: GameState.RivalMarketSharePermille gets a client reader on the Rival Shelf ──
    // Before this unit the idle-day cost the rival collects (MarketShareSystem, Evening) and spends
    // discounting its own next-morning stock (RivalRestockSystem) had no godot/scripts reader at
    // all — an idle day's price was invisible. ShopPanel.RivalEdgeGradient bands it into a phrase;
    // these guards drive that production list generically (TavernPanelTests' own
    // ConfidenceBand_RendersItsOwnRoomLine_ForEveryBandInTheGradient shape), plus the explicit
    // regression this unit exists to prevent: the raw permille never reaching the screen.

    private static GameState WorldAtRivalShare(int permille) =>
        GameComposition.NewCampaign(9701) with { RivalMarketSharePermille = permille };

    [TestCase]
    public void RivalEdgeChip_RendersItsOwnPhrase_ForEveryBandInTheGradient()
    {
        // The guard: iterates ShopPanel.RivalEdgeGradient.Bands itself — production's own list —
        // rather than one hand-copied literal assertion per band. A band added to that list later
        // is exercised by this same loop with no test-file edit.
        foreach (var band in ShopPanel.RivalEdgeGradient.Bands)
        {
            var sample = band.UpperBoundExclusive == int.MaxValue ? 1000 : band.UpperBoundExclusive - 1;
            var ui = MountMainUi(new SimAdapter(WorldAtRivalShare(sample)));
            try
            {
                ui.OpenPanel("Shop");
                var shopText = RenderedText(ui.Shop);
                AssertThat(shopText).Contains(band.Phrase);

                foreach (var other in ShopPanel.RivalEdgeGradient.Bands)
                {
                    if (other.Kind != band.Kind)
                    {
                        AssertThat(shopText).NotContains(other.Phrase);
                    }
                }
            }
            finally
            {
                Unmount(ui);
            }
        }
    }

    [TestCase]
    public void RivalEdgeChip_NeverRendersTheRawPermilleNumber()
    {
        // The exact regression this unit guards against: a permille (or the formula that produces
        // it) leaking onto the player's screen instead of the band phrase it maps to. Scoped to the
        // Rival Shelf section's own chip (not the whole panel) — the panel's other numbers (gold
        // prices, item ids) are real and unrelated; only THIS chip's text is under test.
        foreach (var permille in new[] { 0, 1, 150, 249, 250, 400, 599, 600, 749, 750, 913, 1000 })
        {
            var ui = MountMainUi(new SimAdapter(WorldAtRivalShare(permille)));
            try
            {
                ui.OpenPanel("Shop");
                var rivalSection = Find<Control>(ui.Shop, UiKit.SectionName("Rival Shelf"));
                var chip = Find<Control>(rivalSection, "StatChip"); // ours: added before the per-item loop
                var chipText = RenderedText(chip);
                AssertThat(chipText)
                    .OverrideFailureMessage($"Rival Edge chip rendered the raw permille ({permille}) instead of a band phrase.")
                    .NotContains(permille.ToString());
            }
            finally
            {
                Unmount(ui);
            }
        }
    }

    // ── P2-PEOPLE-17 ("stocking a piece names the morning queue that will reach it first") ────────
    // decision 1: sell the good one, or hold it for the hero who needs it. ShopPanel.QueueForecastLine
    // reads GameSim.Heroes.CommissionHandlers.ForecastQueueFor — the sim's own commission-match
    // predicate and its own Morning shopping order, never re-derived client-side (the sim-side
    // CommissionQueueForecastTests / CommissionQueuePredicateCopyCensusTests pin that half); these
    // scenarios prove the RENDER: the line actually reaches the screen, names nothing when there is
    // nothing to name, and never slides into advice (law 12, "influence never orders").

    private static Hero QueueForecastHero(int id, string name, int gold) => new(
        new HeroId(id), name, ClassRegistry.VanguardId, Level: 1, MaxHp: 25, Gold: gold,
        GearSet.Empty, ImmutableList<ItemMemory>.Empty,
        Alive: true, DeepestFloorReached: 0, DiedOnDay: null);

    private static Item QueueForecastWeapon(int id, string name) => new(
        new ItemId(id), "test-recipe", name, ItemSlot.Weapon, QualityGrade.Common,
        new ItemStats(1, 1, 1), Mark: null, ImmutableList<ItemHistoryEntry>.Empty);

    private static GameState QueueForecastWorld(
        ImmutableSortedDictionary<int, Hero> heroes, Item item, int shelfPrice, Commission? commission)
    {
        var baseState = GameFactory.NewGame(9801) with { Heroes = heroes };
        return baseState with
        {
            Items = ImmutableSortedDictionary<int, Item>.Empty.Add(item.Id.Value, item),
            Player = baseState.Player with { Shelf = ImmutableList.Create(new ShelfEntry(item.Id, shelfPrice)) },
            Commissions = commission is null ? ImmutableList<Commission>.Empty : ImmutableList.Create(commission),
        };
    }

    [TestCase]
    public void ShelvedPiece_MatchingAcceptedCommission_NamesTheAskAndEveryoneAheadInQueue()
    {
        // Torvald(1) and Brunhilde(2) shop before Kael(3) in the real Morning order — the exact
        // "Fills Kael's ask (+40g). Torvald, Brunhilde shop before Kael does." shape from the unit's
        // own spec.
        var torvald = QueueForecastHero(1, "Torvald", gold: 5);
        var brunhilde = QueueForecastHero(2, "Brunhilde", gold: 5);
        var kael = QueueForecastHero(3, "Kael", gold: 5);
        var sword = QueueForecastWeapon(1, "Iron Sword");
        var commission = new Commission(kael.Id, ItemSlot.Weapon, QualityGrade.Common, DeadlineDay: 99, PremiumGold: 40)
        {
            Accepted = true,
        };

        var heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(1, torvald).Add(2, brunhilde).Add(3, kael);
        var state = QueueForecastWorld(heroes, sword, shelfPrice: 20, commission);

        var ui = MountMainUi(new SimAdapter(state));
        try
        {
            ui.OpenPanel("Shop");
            var line = Find<Label>(ui.Shop, $"QueueForecast_{sword.Id.Value}");
            AssertThat(line.Text).IsEqual("Fills Kael's ask (+40g). Torvald, Brunhilde shop before Kael does.");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ShelvedPiece_MatchingAcceptedCommission_WithNoOneAhead_NamesNoOneShopsBeforeThem()
    {
        var kael = QueueForecastHero(1, "Kael", gold: 5); // first in queue — nobody shops before him
        var sword = QueueForecastWeapon(1, "Iron Sword");
        var commission = new Commission(kael.Id, ItemSlot.Weapon, QualityGrade.Common, DeadlineDay: 99, PremiumGold: 40)
        {
            Accepted = true,
        };

        var heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(1, kael);
        var state = QueueForecastWorld(heroes, sword, shelfPrice: 20, commission);

        var ui = MountMainUi(new SimAdapter(state));
        try
        {
            ui.OpenPanel("Shop");
            var line = Find<Label>(ui.Shop, $"QueueForecast_{sword.Id.Value}");
            AssertThat(line.Text).IsEqual("Fills Kael's ask (+40g). No one shops before Kael does.");
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ShelvedPiece_MatchingNoCommission_RendersNoQueueLine_NeverAnInventedOne()
    {
        var torvald = QueueForecastHero(1, "Torvald", gold: 5);
        var sword = QueueForecastWeapon(1, "Iron Sword");
        // No commission at all — the piece cannot fill anyone's ask.
        var heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(1, torvald);
        var state = QueueForecastWorld(heroes, sword, shelfPrice: 20, commission: null);

        var ui = MountMainUi(new SimAdapter(state));
        try
        {
            ui.OpenPanel("Shop");
            AssertThat(ui.Shop.FindChild($"QueueForecast_{sword.Id.Value}", recursive: true, owned: false)).IsNull();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>
    /// Law 12, "influence never orders": the queue line states a fact about POSITION — who shops
    /// before whom — and must never slide into telling the player what to do about it. Iterates
    /// several queue shapes (0, 1, 2, and 3 heroes ahead) rather than trusting one hand-typed
    /// scenario, and checks a DENY-LIST of command phrasings against the rendered line rather than
    /// one literal string, so a future rewrite of the copy still has to clear the same bar.
    /// </summary>
    [TestCase]
    public void QueueForecastLine_NeverPhrasesAsAnOrder_AcrossQueueDepths()
    {
        string[] imperativePhrases =
        [
            "you should", "should sell", "should hold", "should price", "hold onto", "hold this",
            "hold it", "sell it", "sell now", "price it", "don't sell", "make sure", "you must",
            "must sell", "must hold", "recommend", "better to sell", "better to hold",
        ];

        for (var aheadCount = 0; aheadCount <= 3; aheadCount++)
        {
            var heroCount = aheadCount + 1;
            var heroes = ImmutableSortedDictionary<int, Hero>.Empty;
            for (var i = 1; i <= heroCount; i++)
            {
                heroes = heroes.Add(i, QueueForecastHero(i, $"Hero{i}", gold: 5));
            }

            var targetHeroId = heroCount; // last in queue — every other hero built above is ahead
            var sword = QueueForecastWeapon(1, "Iron Sword");
            var commission = new Commission(new HeroId(targetHeroId), ItemSlot.Weapon, QualityGrade.Common, DeadlineDay: 99, PremiumGold: 40)
            {
                Accepted = true,
            };
            var state = QueueForecastWorld(heroes, sword, shelfPrice: 20, commission);

            var ui = MountMainUi(new SimAdapter(state));
            try
            {
                ui.OpenPanel("Shop");
                var line = Find<Label>(ui.Shop, $"QueueForecast_{sword.Id.Value}").Text;
                var lowered = line.ToLowerInvariant();
                foreach (var phrase in imperativePhrases)
                {
                    AssertThat(lowered)
                        .OverrideFailureMessage($"Queue forecast line reads as an order (\"{phrase}\") with {aheadCount} ahead: \"{line}\"")
                        .NotContains(phrase);
                }
            }
            finally
            {
                Unmount(ui);
            }
        }
    }
}
#endif
