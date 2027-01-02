#if GDUNIT_TESTS
using System.Collections.Immutable;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The forge panel's lesson card covers the whole drawer. Found 2027-01-01 by playing with a real
/// mouse: the first quench opened with its lesson on top and the gauge already falling behind it,
/// so a first-time player lost the plunge timing (and the grade) while still reading what the
/// gauge was. The forge waits while the card is up; the quench waits for the player's own ready press.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class LessonHoldsTheMinigameClockTests
{
    [TestCase]
    public void Quench_DoesNotCool_UntilThePlayerSaysGo()
    {
        var quench = new QuenchMinigame();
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
                    $"The quench gauge moved from {startHeat} to {quench.HeatYPermille} before the player "
                    + "pressed to start it. Nothing may cool while they are still reading.")
                .IsEqual(startHeat);

            quench._GuiInput(new InputEventKey { PhysicalKeycode = Key.Space, Pressed = true }); // the ready press
            for (var i = 0; i < 60; i++)
            {
                quench._Process(1.0 / 60.0);
            }

            AssertThat(quench.HeatYPermille != startHeat)
                .OverrideFailureMessage("The quench gauge never started moving after the ready press.")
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
