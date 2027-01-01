#if GDUNIT_TESTS
using System.Collections.Immutable;
using GameSim.Professions;
using GdUnit4;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The forge panel's lesson card covers the whole drawer. Found 2027-01-01 by playing with a real
/// mouse: the first quench opened with its lesson on top and the gauge already falling behind it,
/// so a first-time player lost the plunge timing (and the grade) while still reading what the
/// gauge was. The timed minigames now wait while the card is up.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class LessonHoldsTheMinigameClockTests
{
    [TestCase]
    public void Quench_DoesNotCool_WhileTheLessonIsUp_AndDoesOnceItIsDismissed()
    {
        var lessonUp = true;
        var quench = new QuenchMinigame { HoldClock = () => lessonUp };
        try
        {
            var handoff = new ForgeMinigame.ShapingResult(
                ImmutableList<int>.Empty, ImmutableList<int>.Empty, PathSeed: 0, HeatYPermille: 800, StrikesLanded: 0);
            quench.Configure(
                ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
                ScriptedSession.CraftMaterial,
                ProfessionRegistry.Blacksmith,
                ImmutableSortedSet<string>.Empty,
                handoff);
            var startHeat = quench.HeatYPermille;

            for (var i = 0; i < 60; i++)
            {
                quench._Process(1.0 / 60.0);
            }

            AssertThat(quench.HeatYPermille)
                .OverrideFailureMessage(
                    $"The quench gauge moved from {startHeat} to {quench.HeatYPermille} while the lesson card "
                    + "was still covering it. The clock must wait for the player to dismiss the lesson.")
                .IsEqual(startHeat);

            lessonUp = false;
            for (var i = 0; i < 60; i++)
            {
                quench._Process(1.0 / 60.0);
            }

            AssertThat(quench.HeatYPermille != startHeat)
                .OverrideFailureMessage("The quench gauge never started moving after the lesson was dismissed.")
                .IsTrue();
        }
        finally
        {
            quench.Free();
        }
    }

    /// <summary>From review: holding only the clock left the inputs live, so strikes behind the
    /// lesson all landed at time zero. A lesson never blocks play (law), so the first input is
    /// accepted and starts the clock instead.</summary>
    [TestCase]
    public void TheFirstInput_IsAccepted_AndStartsTheClock_EvenWithTheLessonUp()
    {
        var forge = new ForgeMinigame { HoldClock = () => true };
        try
        {
            forge.Configure(
                ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId], ScriptedSession.CraftMaterial,
                ProfessionRegistry.Blacksmith, ImmutableSortedSet<string>.Empty, day: 0);

            forge.ForgeStrike();
            AssertThat(forge.StrikesLanded)
                .OverrideFailureMessage("A strike thrown while the lesson was up did not register; a lesson must never block play.")
                .IsEqual(1);

            var heatAfterStrike = forge.HeatYPermille;
            for (var i = 0; i < 120; i++)
            {
                forge._Process(1.0 / 60.0);
            }

            AssertThat(forge.HeatYPermille < heatAfterStrike)
                .OverrideFailureMessage(
                    $"Heat stayed at {forge.HeatYPermille} for two seconds after a strike with the lesson still up. "
                    + "Once the player starts playing the clock must run, or every later strike is free.")
                .IsTrue();
        }
        finally
        {
            forge.Free();
        }
    }

    [TestCase]
    public void Forge_DoesNotCool_WhileTheLessonIsUp()
    {
        var forge = new ForgeMinigame { HoldClock = () => true };
        try
        {
            forge.Configure(
                ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId],
                ScriptedSession.CraftMaterial,
                ProfessionRegistry.Blacksmith,
                ImmutableSortedSet<string>.Empty,
                day: 0);
            var startHeat = forge.HeatYPermille;

            for (var i = 0; i < 60; i++)
            {
                forge._Process(1.0 / 60.0);
            }

            AssertThat(forge.HeatYPermille)
                .OverrideFailureMessage(
                    $"The billet cooled from {startHeat} to {forge.HeatYPermille} while the lesson card was up.")
                .IsEqual(startHeat);
        }
        finally
        {
            forge.Free();
        }
    }
}
#endif
