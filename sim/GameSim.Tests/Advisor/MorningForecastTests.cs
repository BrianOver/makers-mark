using System.Collections.Immutable;
using GameSim.Advisor;
using GameSim.Contracts;
using GameSim.Kernel;

namespace GameSim.Tests.Advisor;

/// <summary>The bell's question at the counter names what the customer does if the player leaves. Each
/// case here is one where asking that customer alone (<see cref="HeroForecast"/>) gives a wrong answer.</summary>
public class MorningForecastTests
{
    private static readonly HeroId First = new(1);
    private static readonly HeroId Second = new(2);
    private static readonly ItemId Sword = new(1);

    private static Hero Buyer(HeroId id) => new(
        id, $"Hero{id.Value}", "vanguard", Level: 1, MaxHp: 25, Gold: 100,
        GearSet.Empty, ImmutableList<ItemMemory>.Empty,
        Alive: true, DeepestFloorReached: 0, DiedOnDay: null);

    /// <summary>Two buyers, the second at the counter, and one sword better than anything the rival has.</summary>
    private static GameState SecondHeroAtTheCounter() => GameFactory.NewGame(seed: 5) with
    {
        NextHeroId = 3,
        NextItemId = 100,
        Heroes = ImmutableSortedDictionary<int, Hero>.Empty.Add(1, Buyer(First)).Add(2, Buyer(Second)),
        Items = ImmutableSortedDictionary<int, Item>.Empty.Add(Sword.Value, new Item(
            Sword, "test-recipe", "Iron Sword", ItemSlot.Weapon, QualityGrade.Common,
            new ItemStats(Attack: 40, Defense: 0, Weight: 3), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty)),
        Player = PlayerState.NewGame(0) with { Shelf = ImmutableList.Create(new ShelfEntry(Sword, 20)) },
        Counter = CounterState.Empty with { Queue = ImmutableList.Create(Second), Active = Second },
    };

    [Fact]
    public void AnEarlierShopperTakesThePiece_SoTheCustomerIsNotPromisedIt()
    {
        var state = SecondHeroAtTheCounter();
        Assert.Equal(Sword, HeroForecast.ForShelfAsItStands(state, Second).Item); // what they would like best

        Assert.Equal(new MorningPurchase("Iron Sword", 20, FromPlayerShelf: true),
            MorningForecast.IfTheCounterCloses(state, First));
        Assert.False(MorningForecast.IfTheCounterCloses(state, Second)?.FromPlayerShelf ?? false);
    }

    [Fact]
    public void AnAcceptedCommission_IsFilledOffTheShelf_EvenWhenTheRivalHasBetter()
    {
        var state = SecondHeroAtTheCounter();
        state = state with
        {
            Heroes = state.Heroes.Remove(First.Value),
            Items = state.Items.SetItem(Sword.Value,
                state.Items[Sword.Value] with { Stats = new ItemStats(Attack: 1, Defense: 0, Weight: 3) }),
            Commissions = ImmutableList.Create(
                new Commission(Second, ItemSlot.Weapon, QualityGrade.Common, DeadlineDay: 99, PremiumGold: 0) { Accepted = true }),
        };
        Assert.False(HeroForecast.ForShelfAsItStands(state, Second).FromPlayerShelf);

        Assert.True(MorningForecast.IfTheCounterCloses(state, Second)?.FromPlayerShelf);
    }

    [Fact]
    public void AskingChangesNothing()
    {
        var state = SecondHeroAtTheCounter();
        var before = SaveCodec.Serialize(state);

        MorningForecast.IfTheCounterCloses(state, Second);

        Assert.Equal(before, SaveCodec.Serialize(state));
    }
}
