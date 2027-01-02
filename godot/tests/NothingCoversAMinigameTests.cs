#if GDUNIT_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GameSim;
using GdUnit4;
using Godot;
using GodotClient.Tools;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// W1-5 (#1011 rule 2, Brian's notes 8 and 11): nothing covers a live minigame. Opens each
/// profession's minigame the way a player does (the Forge drawer, then its hand-craft button), lets
/// whatever lesson the first craft fires come up, and checks every card the HUD can put on screen
/// against the minigame's own rect: the forge's lesson card, Bryn's shared banner, the next-step
/// line, the toast and the "Tomorrow at the Counter" chip.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class NothingCoversAMinigameTests
{
    private static readonly string[] MinigameNames =
        { "ForgeMinigame", "QuenchMinigame", "AlchemyBrewPuzzle", "EngineeringBench", "TanningFrame" };

    private static readonly string[] CoverNames =
        { "ForgeMentorCard", "MentorBannerCard", "ObjectiveTracker", "ToastBanner", "DocketToggle" };

    [TestCase("blacksmith")]
    [TestCase("tanning")]
    [TestCase("engineering")]
    [TestCase("alchemy")]
    public async Task TheFirstCraftsLesson_NeverCoversTheMinigameItTeaches(string professionId)
    {
        var campaign = GameComposition.NewCampaign(ScriptedSession.Seed, professionId);
        var ui = MountMainUi(new SimAdapter(campaign));
        try
        {
            ui.OpenPanel("Forge");
            await SettleLayout(ui);

            var verb = ScreenObservation.ClickableButtons(ui.Forge, ui.GetViewport())
                .FirstOrDefault(b => new[] { "WorkForge_", "Brew_", "Assemble_", "Scrape_" }
                    .Any(p => b.Name.ToString().StartsWith(p, StringComparison.Ordinal)));
            AssertThat(verb)
                .OverrideFailureMessage($"{professionId}: no hand-craft button on screen to open the minigame.")
                .IsNotNull();
            verb!.EmitSignal(BaseButton.SignalName.Pressed);
            for (var i = 0; i < 4; i++)
            {
                await SettleLayout(ui);
            }

            var minigame = MinigameNames
                .Select(n => ui.Forge.FindChild(n, recursive: true, owned: false) as Control)
                .FirstOrDefault(c => c is not null && c.IsVisibleInTree());
            AssertThat(minigame)
                .OverrideFailureMessage($"{professionId}: pressing {verb.Name} opened no minigame.")
                .IsNotNull();

            AssertThat(ui.Forge.LessonIsUp())
                .OverrideFailureMessage($"{professionId}: fixture guard — the first craft should raise its lesson, or this proves nothing.")
                .IsTrue();

            // A card that vanished or slid off screen covers nothing either, so first prove the
            // player can read it and press its button.
            var window = ui.GetViewportRect();
            foreach (var name in new[] { "ForgeMentorCard", "ForgeMentorDismiss" })
            {
                var part = ui.FindChild(name, recursive: true, owned: false) as Control;
                AssertThat(part is not null && part.IsVisibleInTree() && part.Size.X > 0 && window.Encloses(part.GetGlobalRect()))
                    .OverrideFailureMessage($"{professionId}: {name} is not wholly on screen ({part?.GetGlobalRect()} in {window}).")
                    .IsTrue();
            }

            AssertThat(ui.Objective.IsVisibleInTree())
                .OverrideFailureMessage($"{professionId}: the next-step line is still up beside a live minigame, a second prompt.")
                .IsFalse();

            var play = minigame!.GetGlobalRect();
            var covering = new List<string>();
            foreach (var name in CoverNames)
            {
                foreach (var node in ui.FindChildren(name, nameof(Control), recursive: true, owned: false).OfType<Control>())
                {
                    if (node.IsVisibleInTree() && !ReferenceEquals(node, minigame) && !minigame.IsAncestorOf(node)
                        && node.GetGlobalRect().Intersects(play))
                    {
                        covering.Add($"{name} {node.GetGlobalRect()}");
                    }
                }
            }

            ui.RefreshAll();
            ui.Overlay.Tick(0.016);
            var outline = (ColorRect)ui.FindChild("TutorialOverlayTop", recursive: true, owned: false)!;
            if (outline.Visible && outline.GetGlobalRect().Intersects(play))
            {
                covering.Add($"TutorialOverlay outline {outline.GetGlobalRect()}");
            }

            AssertThat(covering.Count)
                .OverrideFailureMessage(
                    $"{professionId}: {string.Join(", ", covering)} covers the open {minigame.Name} ({play}).")
                .IsEqual(0);
        }
        finally { Unmount(ui); }
    }
}
#endif
