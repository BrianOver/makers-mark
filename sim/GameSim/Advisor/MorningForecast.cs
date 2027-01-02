using System.Collections.Immutable;
using GameSim.Contracts;

namespace GameSim.Advisor;

/// <summary>One purchase a hero will make this Morning.</summary>
public sealed record MorningPurchase(string ItemName, int Price, bool FromPlayerShelf);

/// <summary>
/// What a hero buys if the player closes the counter and rings the bell now.
///
/// <para>Unlike <see cref="HeroForecast"/>, which asks each hero alone what they would like best, this is
/// the real Morning: the kernel's own tick, run on the immutable state and thrown away. So it counts who
/// shops first, what they take, the rival's restock and accepted commissions, and it cannot disagree with
/// the bell. Pure: the state carries its own RNG position, and nothing here is written back.</para>
/// </summary>
public static class MorningForecast
{
    /// <summary>Null when the hero buys nothing. With more than one purchase, the one from the player's
    /// shelf, since that is the sale the player is deciding about.</summary>
    public static MorningPurchase? IfTheCounterCloses(GameState state, HeroId hero)
    {
        var morning = GameComposition.BuildKernel().Tick(
            state, ImmutableList.Create<PlayerAction>(new CloseCounterAction()));
        var sale = morning.Events.OfType<ItemSold>()
            .Where(s => s.Buyer == hero)
            .OrderByDescending(s => s.FromPlayerShop)
            .FirstOrDefault();

        return sale is null
            ? null
            : new MorningPurchase(morning.NewState.Items[sale.Item.Value].Name, sale.Price, sale.FromPlayerShop);
    }
}
