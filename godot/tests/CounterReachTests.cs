#if GDUNIT_TESTS
using System.Linq;
using GameSim;
using GameSim.Contracts;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Real-click playtest, 2027-01-01: two ways the counter was out of reach.
/// <list type="bullet">
/// <item>"Open Counter" sat behind the Counter section's "More" fold, so on day 1, with customers
/// waiting, the one verb that served them could not be seen.</item>
/// <item>The customer card stated a want, and the only Present buttons were on the shelf rows
/// further down the drawer, twenty wheel notches away.</item>
/// </list>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class CounterReachTests
{
    private static GameState Day1MorningWithAStockedCraft(out ItemId crafted)
    {
        var adapter = new SimAdapter(GameComposition.NewCampaign(ScriptedSession.Seed, GameSim.Professions.ProfessionRegistry.BlacksmithId));
        adapter.Queue(new CraftAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial));
        crafted = ScriptedSession.CraftedItem(adapter.CurrentState);
        adapter.Queue(new StockAction(crafted, 20));
        return adapter.CurrentState;
    }

    [TestCase]
    public void OpenCounter_IsOnScreen_WithoutUnfoldingMore()
    {
        var ui = MountMainUi(new SimAdapter(Day1MorningWithAStockedCraft(out _)));
        try
        {
            ui.OpenPanel("Shop");
            var open = Find<Button>(ui.Shop, "OpenCounter");

            AssertThat(open.IsVisibleInTree())
                .OverrideFailureMessage("Open Counter is hidden until the Counter section's More is pressed.")
                .IsTrue();
            AssertThat(open.Disabled)
                .OverrideFailureMessage("Setup check: Open Counter is disabled on a Morning.")
                .IsFalse();
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Real-click playtest, 2027-01-01: after Present, Accept sat at y=1012 in a 648px
    /// window. Once an offer stands, the answer row sits right under the customer card.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task AfterPresent_AcceptIsOnScreenWithoutScrolling()
    {
        var ui = MountMainUi(new SimAdapter(Day1MorningWithAStockedCraft(out var crafted)));
        try
        {
            ui.Adapter.Queue(new OpenCounterAction());
            ui.OpenPanel("Shop");
            ui.Shop.Refresh();
            var present = (Button)Find<Control>(ui.Shop, "ActiveCustomerCard").FindChild($"CardPresent_{crafted.Value}", recursive: true, owned: false)!;
            present.EmitSignal(BaseButton.SignalName.Pressed);
            await SettleLayout(ui);

            AssertThat(ui.Adapter.CurrentState.Counter?.StandingOfferGold is not null)
                .OverrideFailureMessage("Setup check: no offer stands after Present.")
                .IsTrue();

            var accept = Find<Button>(ui.Shop, "Accept");
            var window = ui.GetViewport().GetVisibleRect();
            var rect = accept.GetGlobalRect();
            AssertThat(accept.IsVisibleInTree() && window.Encloses(rect))
                .OverrideFailureMessage($"Accept is at {rect}, outside the {window.Size} window; closing a sale needs a scroll.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void TheCustomerCard_OffersPresentForAShelvedItem_AndItPresents()
    {
        var ui = MountMainUi(new SimAdapter(Day1MorningWithAStockedCraft(out var crafted)));
        try
        {
            ui.Adapter.Queue(new OpenCounterAction());
            ui.OpenPanel("Shop");
            AssertThat(ui.Adapter.CurrentState.Counter?.Active)
                .OverrideFailureMessage("Setup check: no customer came to the counter.")
                .IsNotNull();

            var card = Find<Control>(ui.Shop, "ActiveCustomerCard");
            var present = card.FindChild($"CardPresent_{crafted.Value}", recursive: true, owned: false) as Button;
            AssertThat(present)
                .OverrideFailureMessage("The customer card offers no Present button for the shelved craft.")
                .IsNotNull();
            var name = ui.Adapter.CurrentState.Items[crafted.Value].Name;
            AssertThat(present!.Text).IsEqual($"Offer the {name}"); // W1-3 words (#1011)

            present.EmitSignal(BaseButton.SignalName.Pressed);

            AssertThat(ui.Adapter.CurrentState.ActionLog.SelectMany(b => b.Actions).OfType<PresentItemAction>().Any(p => p.Item == crafted))
                .OverrideFailureMessage("Pressing the card's Present did not present the item.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
