#if GDUNIT_TESTS
using System;
using System.Linq;
using GameSim;
using GameSim.Contracts;
using GameSim.Professions;
using GdUnit4;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// The regression this bug fix exists to add: Brian's playtest, verbatim — "The tutorial says
/// buckler but there is none in the forge? cannot continue (think its because i may have picked
/// alchemist)" — had to restart the game entirely. Every OTHER tutorial suite in this repo
/// (<see cref="TutorialFlowTests"/>, <see cref="TutorialKeepsUpTests"/>) drives the chain through
/// <see cref="ScriptedSession"/>'s hardcoded blacksmith "dagger"/"copper" recipe, so a profession
/// mismatch anywhere in the chain's own text or completion logic had nothing to catch it.
///
/// <para>This suite starts a campaign as EACH of the four registered professions
/// (<see cref="ProfessionRegistry.All"/> — add a fifth profession and it is covered here for
/// free), resolves every recipe from THAT profession's own table (never a literal id), and walks
/// the whole chain to <see cref="TutorialFlow.Completed"/>, asserting the card is never left
/// showing a blank/empty instruction while still <see cref="TutorialFlow.Active"/> — the exact
/// shape of "cannot continue".</para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TutorialAllProfessionsTests
{
    [TestCase("blacksmith")]
    [TestCase("tanning")]
    [TestCase("engineering")]
    [TestCase("alchemy")]
    public void WalkTheTutorialToCompletion_ResolvingEveryStepFromTheChosenProfessionsOwnRecipes(string professionId)
    {
        var campaign = GameComposition.NewCampaign(ScriptedSession.Seed, professionId);
        var ui = MountMainUi(new SimAdapter(campaign));
        try
        {
            AssertThat(ui.Tutorial.Active).IsTrue();
            AssertThat(ui.Tutorial.Step).IsEqual(TutorialStep.BuyMaterial);
            AssertThat(ui.Adapter.CurrentState.Player.SelectedProfessions).IsEqual(
                System.Collections.Immutable.ImmutableSortedSet.Create(professionId));

            // Never a literal id (the exact bug: "buckler" is the BLACKSMITH's tier-1 shield; an
            // alchemist's own forge never carries it) — resolve THIS profession's own cheapest
            // tier-1 recipe from its own table, mirroring NewCampaignSeedingTests.CheapestTier1.
            var recipe = ProfessionRegistry.All[professionId].Recipes.Values
                .Where(r => r.Tier == 1)
                .OrderBy(r => r.MaterialQuantity)
                .ThenBy(r => r.RecipeId, StringComparer.Ordinal)
                .First();

            var openingText = ui.Tutorial.TopSlotText(ui.Adapter.CurrentState);
            AssertThat(openingText)
                .OverrideFailureMessage($"{professionId}: no tutorial text at all on a fresh campaign.")
                .IsNotNull();

            // Craft straight off the shared starter-copper seeding (GameFactory.StarterCopper
            // covers every profession's cheapest tier-1 recipe — NewCampaignSeedingTests pins this
            // for all four) — the direct reproduction of "picked alchemist, crafted the starter
            // item".
            ui.Adapter.Queue(new CraftAction(recipe.RecipeId, recipe.MaterialKey));
            AssertThat(ui.Adapter.LastRejections.Count)
                .OverrideFailureMessage(
                    $"{professionId}'s own cheapest tier-1 recipe '{recipe.RecipeId}' was rejected on day 1 " +
                    "— the starter kit does not actually cover this profession, which is exactly the dead " +
                    "end this suite exists to catch.")
                .IsEqual(0);
            AssertThat(ui.Tutorial.Step)
                .OverrideFailureMessage($"{professionId}: crafting its own recipe did not move the chain off step 1.")
                .IsNotEqual(TutorialStep.BuyMaterial);

            var craftedItem = ui.Adapter.CurrentState.Items.Values.Single(item => item.PlayerCrafted).Id;
            ui.Adapter.Queue(new StockAction(craftedItem, 10));
            // 2027-01-01: the day-3 bounty step is skipped to the send-off on day 1 and held for its
            // own day (TutorialFlow.DeferredSteps), never parked on — and with customers waiting
            // this Morning, the counter lesson is brought forward ahead of the send-off.
            AssertThat(ui.Tutorial.Step).IsEqual(TutorialStep.OpenCounter);
            AssertThat(ui.Tutorial.DeferredSteps.Contains(TutorialStep.PostBounty)).IsTrue();

            ui.Adapter.Queue(new PostBountyAction(1, 1));

            // Drive the day forward — bounded so a real dead end fails the test instead of hanging
            // it — asserting the card is NEVER left blank while still active (the exact shape of
            // "cannot continue") and that the chain actually finishes rather than stalling behind
            // an unsatisfiable step.
            //
            // U7 (tutorial 3-day arc): this suite never opens the Scrying Mirror, the counter, a
            // camped party, a hero panel, or a commission — none of the day-2/3 lessons it never
            // performs. It only reaches Completed at all via TutorialFlow's own ChainBackstopDay
            // (U-T2-2: one day of grace past the pointed chain's own last taught day, now day 8 —
            // was day 4 before the warrant-end/chain-backstop split), which needs real days to
            // elapse — the old bound (two days' worth of ticks) was sized for the one-day chain this
            // suite predates and is nowhere near enough now. Widened generously (six days' worth,
            // comfortably past even the later day-8 backstop) rather than tuned to the exact
            // backstop tick, so a future ChainBackstopDay change does not make this bound fragile
            // again.
            var maxTicks = MaxPhasesPerDay * 6;
            for (var tick = 0; tick < maxTicks && !ui.Tutorial.Completed; tick++)
            {
                if (ui.Tutorial.Active)
                {
                    var text = ui.Tutorial.TopSlotText(ui.Adapter.CurrentState);
                    AssertThat(string.IsNullOrWhiteSpace(text))
                        .OverrideFailureMessage(
                            $"{professionId}: tutorial still active on tick {tick} but showing no instruction " +
                            "— a player would have nothing readable to act on.")
                        .IsFalse();

                    // U5 (loop-legibility plan): every one of the four professions walking this
                    // same chain must always have something concrete to point at — never
                    // TutorialAnchorKind.None while still active, on any tick, for any profession.
                    // U2 (tutorial-revamp plan, §11.13) made step 1's own anchor profession-DEPENDENT
                    // (Station, resolved to each profession's own materials/craft station via
                    // CurrentAnchor) rather than the profession-independent Building it used to be —
                    // this assertion still holds regardless, since a Station anchor is never None
                    // either, and Registry_EveryStationAnchor_ResolvesAgainstARealRoomStation/
                    // CurrentAnchor_ResolvesTheLiveProfessionsOwnStation_ForEveryStartingProfession
                    // (TutorialRegistryConformanceTests) own the "resolves to something real" claim
                    // per profession specifically.
                    AssertThat(ui.Tutorial.CurrentAnchor.Kind)
                        .OverrideFailureMessage(
                            $"{professionId}: tutorial active on tick {tick} ({ui.Tutorial.Step}) but its " +
                            "anchor is None — the overlay would have nothing to point at.")
                        .IsNotEqual(TutorialAnchorKind.None);
                }

                ui.Adapter.AdvancePhase();
            }

            AssertThat(ui.Tutorial.Completed)
                .OverrideFailureMessage(
                    $"{professionId}: the tutorial never completed within {maxTicks} phase ticks — the chain " +
                    "dead-ended, the exact failure this suite exists to catch.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
