#if GDUNIT_TESTS
using System;
using System.Collections.Immutable;
using GameSim.Crafting;
using GameSim.Professions;
using GdUnit4;
using GodotClient.Minigames;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// Playtest finding: on a fast display the bellows did nothing. <see cref="ForgeMinigame.Advance"/>
/// rounded each frame's heat change on its own, so at 600 fps the bellows came to under half a
/// permille a frame and rounded to zero every frame, and at 144 fps the drain never moved. One second
/// of play must move the forge's heat the same amount at any frame rate.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ForgeFrameRateTests
{
    private static readonly Recipe DaggerRecipe = ProfessionRegistry.AllRecipes[ScriptedSession.CraftRecipeId];

    private static ForgeMinigame Fresh()
    {
        var act1 = new ForgeMinigame();
        act1.Configure(DaggerRecipe, ScriptedSession.CraftMaterial, ProfessionRegistry.Blacksmith,
            ImmutableSortedSet<string>.Empty, day: 0, demonstratedAccuracyPermille: 500);
        return act1;
    }

    private static void RunOneSecond(ForgeMinigame act1, int fps)
    {
        for (var i = 0; i < fps; i++)
        {
            act1.Advance(1.0 / fps);
        }
    }

    [TestCase(30)]
    [TestCase(144)]
    [TestCase(600)]
    public void OneSecondOfBellows_RaisesTheSameHeat_AtAnyFrameRate(int fps)
    {
        var act1 = Fresh();
        try
        {
            var start = act1.HeatYPermille;
            AssertThat(start <= 1000 - ForgeMinigame.BellowsRaisePermillePerSecond)
                .OverrideFailureMessage($"Setup check: starting heat {start} leaves no room to measure a full second of bellows.")
                .IsTrue();

            act1.BellowsStart();
            RunOneSecond(act1, fps);

            var raised = act1.HeatYPermille - start;
            AssertThat(Math.Abs(raised - ForgeMinigame.BellowsRaisePermillePerSecond) <= 1)
                .OverrideFailureMessage(
                    $"At {fps} fps one second of bellows raised heat by {raised}, expected " +
                    $"{ForgeMinigame.BellowsRaisePermillePerSecond} (±1).")
                .IsTrue();
        }
        finally
        {
            act1.Free();
        }
    }

    [TestCase(30)]
    [TestCase(144)]
    [TestCase(600)]
    public void OneSecondIdle_DrainsTheSameHeat_AtAnyFrameRate(int fps)
    {
        var act1 = Fresh();
        try
        {
            var start = act1.HeatYPermille;
            AssertThat(start >= ForgeMinigame.HeatDrainPermillePerSecond)
                .OverrideFailureMessage($"Setup check: starting heat {start} is too low to measure a full second of drain.")
                .IsTrue();

            RunOneSecond(act1, fps);

            var drained = start - act1.HeatYPermille;
            AssertThat(Math.Abs(drained - ForgeMinigame.HeatDrainPermillePerSecond) <= 1)
                .OverrideFailureMessage(
                    $"At {fps} fps one idle second drained heat by {drained}, expected " +
                    $"{ForgeMinigame.HeatDrainPermillePerSecond} (±1).")
                .IsTrue();
        }
        finally
        {
            act1.Free();
        }
    }
}
#endif
