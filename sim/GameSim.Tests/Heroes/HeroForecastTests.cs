using System.Collections.Immutable;
using GameSim.Advisor;
using GameSim.Contracts;
using GameSim.Economy;
using GameSim.Heroes;
using GameSim.Kernel;

namespace GameSim.Tests.Heroes;

/// <summary>
/// Phase B (B1b, R-B2): the advisor's hero-shopping forecast. The forecast-exactness contract:
/// "as the shelf stands" must equal what <see cref="HeroShoppingSystem"/> actually does the next
/// time it runs against that same state — proven here by calling the forecast, THEN actually
/// running the real system, and checking they agree (not by construction alone, even though
/// <see cref="HeroForecast"/> shares <see cref="HeroShoppingSystem.EvaluateGearCandidates"/>
/// internally — this test would catch a future edit that broke that sharing).
/// </summary>
public class HeroForecastTests
{
    private static Hero MakeHero(int id, string classId, int gold) => new(
        new HeroId(id), $"Hero{id}", classId, Level: 1, MaxHp: 25, Gold: gold,
        GearSet.Empty, ImmutableList<ItemMemory>.Empty,
        Alive: true, DeepestFloorReached: 0, DiedOnDay: null);

    private static Item MakeItem(int id, ItemSlot slot, int attack, int defense, int weight, string name) => new(
        new ItemId(id), "test-recipe", name, slot, QualityGrade.Common,
        new ItemStats(attack, defense, weight), Mark: null,
        ImmutableList<ItemHistoryEntry>.Empty);

    private static GameState BaseState(Hero hero, params Item[] items) =>
        GameFactory.NewGame(seed: 5) with
        {
            Heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(hero.Id.Value, hero),
            Items = items.ToImmutableSortedDictionary(i => i.Id.Value, i => i),
        };

    [Fact]
    public void Forecast_PredictsTheExactItemTheRealSystemThenBuys()
    {
        var sword = MakeItem(1, ItemSlot.Weapon, attack: 40, defense: 0, weight: 3, name: "Iron Sword"); // beats all the rival sells
        var hero = MakeHero(1, "vanguard", gold: 100);
        var state = BaseState(hero, sword) with
        {
            Player = PlayerState.NewGame(0) with { Shelf = ImmutableList.Create(new ShelfEntry(sword.Id, 20)) },
        };

        var forecast = HeroForecast.ForShelfAsItStands(state, hero.Id);
        Assert.True(forecast.WouldBuy);
        Assert.Equal("Iron Sword", forecast.ItemName);
        Assert.Equal(sword.Id, forecast.Item);   // the exact piece, since two on the shelf can share a name
        Assert.True(forecast.FromPlayerShelf);

        // Now actually run the real systems against the SAME (unmutated) state, in the Morning's own
        // order, and confirm the hero bought exactly what the forecast said they would.
        var restocked = new RivalRestockSystem().Process(
            state with { NextItemId = 100 }, new Pcg32(state.Rng), new TestSink());
        var after = new HeroShoppingSystem().Process(restocked, new Pcg32(state.Rng), new TestSink());
        Assert.Equal(sword.Id, after.Heroes[1].Gear.Weapon);
    }

    /// <summary>The whole Morning, not the shopping system alone: the rival restocks first, and a forecast
    /// that did not know it told the player "Torvald would buy this" about a piece Torvald then passed
    /// over. The first hero in line is the one nobody can beat to a shelf.</summary>
    [Fact]
    public void Forecast_OnAFreshCampaign_NamesWhatTheFirstHeroBuysWhenTheBellRings()
    {
        var fromPlayer = 0;
        var fromRival = 0;
        foreach (var price in new[] { 1, 23, 40 })
        {
            for (var seed = 1UL; seed <= 20; seed++)
            {
                var fresh = GameComposition.NewCampaign(seed);
                var buckler = MakeItem(fresh.NextItemId, ItemSlot.Shield, attack: 0, defense: 8, weight: 2, name: "Buckler")
                    with { Mark = new MakersMark("You", 1) };
                var state = fresh with
                {
                    NextItemId = fresh.NextItemId + 1,
                    Items = fresh.Items.Add(buckler.Id.Value, buckler),
                    Player = fresh.Player with { Shelf = ImmutableList.Create(new ShelfEntry(buckler.Id, price)) },
                };
                var first = state.Heroes.Values.First(h => h.Alive);

                var forecast = HeroForecast.ForShelfAsItStands(state, first.Id);
                var sale = GameComposition.BuildKernel().Tick(state, ImmutableList<PlayerAction>.Empty).NewState.EventLog
                    .OfType<ItemSold>().FirstOrDefault(s => s.Buyer == first.Id);

                Assert.Equal(forecast.WouldBuy, sale is not null);
                Assert.Equal(forecast.Item, sale?.Item);
                Assert.Equal(forecast.FromPlayerShelf, sale?.FromPlayerShop ?? false);
                fromPlayer += forecast.FromPlayerShelf ? 1 : 0;
                fromRival += forecast is { WouldBuy: true, FromPlayerShelf: false } ? 1 : 0;
            }
        }

        // Both answers really come up, so agreement above is not agreement about nothing.
        Assert.True(fromPlayer > 0, "no campaign forecast a sale from the player's shelf");
        Assert.True(fromRival > 0, "no campaign forecast a sale from the rival");
    }

    [Fact]
    public void Forecast_PredictsNoBuy_WhenTheRealSystemAlsoPasses()
    {
        var expensiveSword = MakeItem(1, ItemSlot.Weapon, attack: 8, defense: 0, weight: 3, name: "Iron Sword");
        var hero = MakeHero(1, "vanguard", gold: 5); // can't afford anything
        var state = BaseState(hero, expensiveSword) with
        {
            Player = PlayerState.NewGame(0) with { Shelf = ImmutableList.Create(new ShelfEntry(expensiveSword.Id, 50)) },
        };

        var forecast = HeroForecast.ForShelfAsItStands(state, hero.Id);
        Assert.False(forecast.WouldBuy);

        var after = new HeroShoppingSystem().Process(state, new Pcg32(state.Rng), new TestSink());
        Assert.Null(after.Heroes[1].Gear.Weapon);
    }

    [Fact]
    public void Forecast_MutatesNothing_InTheRealState()
    {
        var sword = MakeItem(1, ItemSlot.Weapon, attack: 8, defense: 0, weight: 3, name: "Iron Sword");
        var hero = MakeHero(1, "vanguard", gold: 100);
        var state = BaseState(hero, sword) with
        {
            Player = PlayerState.NewGame(0) with { Shelf = ImmutableList.Create(new ShelfEntry(sword.Id, 20)) },
        };
        var before = SaveCodec.Serialize(state);

        HeroForecast.ForShelfAsItStands(state, hero.Id);

        Assert.Equal(before, SaveCodec.Serialize(state)); // byte-identical — nothing changed, no event stamped
    }

    [Fact]
    public void Forecast_UnknownOrDeadHero_ReportsNotPresent()
    {
        var hero = MakeHero(1, "vanguard", gold: 100) with { Alive = false, DiedOnDay = 3 };
        var state = BaseState(hero);

        var deadForecast = HeroForecast.ForShelfAsItStands(state, hero.Id);
        Assert.False(deadForecast.WouldBuy);

        var unknownForecast = HeroForecast.ForShelfAsItStands(state, new HeroId(999));
        Assert.False(unknownForecast.WouldBuy);
    }

    private sealed class TestSink : IEventSink
    {
        public void Emit(GameEvent gameEvent)
        {
        }
    }
}
