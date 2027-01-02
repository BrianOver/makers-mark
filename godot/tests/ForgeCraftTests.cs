#if GDUNIT_TESTS
using System;
using System.Collections.Immutable;
using System.Linq;
using GameSim;
using GameSim.Advisor;
using GameSim.Contracts;
using GameSim.Crafting;
using GameSim.Economy;
using GameSim.Materials;
using GameSim.Professions;
using GdUnit4;
using Godot;
using GodotClient.Minigames;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// P007 U5 (R12/R11/R15/KTD5 — resolves OQ4 to click-to-craft cards): the forge rebuilt around
/// <c>UiKit.Card</c>/<c>ArtRect</c>/<c>StatChip</c> — every scenario proves the pre-rethink
/// contract survives (<see cref="ForgePanel.OnCraftPressed"/>'s <see cref="CraftAction"/> queue,
/// <see cref="ForgePanel.OnUnlockPressed"/>'s <see cref="UnlockTalentAction"/> queue, the
/// <c>MaterialSelect</c>/<see cref="ForgePanel.SelectedMaterialOr"/> re-render, and
/// <c>ProfessionDefinition.CanUnlock</c> talent gating) through the real Controls, plus the
/// KTD5 evidence this unit exists to add: the Craft affordance is reachable ONLY through the
/// deterministic <c>Pressed</c> signal (<see cref="PressEnabled"/>), never a drag gesture.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ForgeCraftTests
{
    [TestCase]
    public void AffordableRecipe_EnablesCraftButton_PressedSignalQueuesCraftAction()
    {
        var ui = MountMainUi();
        try
        {
            // Fresh campaign starts with zero materials (GameFactory.NewGame(seed)) — buy the
            // dagger's 2 copper through the adapter, mirroring ShopPanelTests.CraftDagger, so the
            // card's affordability chip lights and the Craft button is a real, clickable path.
            ui.Adapter.Queue(new BuyMaterialAction(ScriptedSession.CraftMaterial, ScriptedSession.CopperNeeded));
            ui.Adapter.AdvancePhase(); // Morning: the buy lands
            ui.OpenPanel("Forge"); // U21: RefreshAll is visibility-gated — open it for a fresh read

            var craft = Find<Button>(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(craft.Disabled).IsFalse();

            // KTD5 evidence: the craft affordance is reachable through the Pressed signal —
            // the deterministic path gdUnit can drive — not a drag gesture.
            PressEnabled(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");

            var pending = ui.Adapter.AppliedThisPhase.OfType<CraftAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].RecipeId).IsEqual(ScriptedSession.CraftRecipeId);
            AssertThat(pending[0].MaterialKey).IsEqual(ScriptedSession.CraftMaterial);
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ZeroMaterials_RendersInsufficientChip_RefusedCraftStaysPressableWithReasonInLabel_NoLayoutCollapse()
    {
        var ui = MountMainUi();
        try
        {
            AssertThat(ui.Adapter.CurrentState.Player.Materials.IsEmpty).IsTrue();

            // P2-SCREEN-09: a refused verb stays PRESSABLE (Disabled=false, so a real click still
            // reaches it) — the blocker lives in the button's own Text, not only a hover tooltip.
            var craft = Find<Button>(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(craft.Disabled).IsFalse();
            AssertThat(craft.TooltipText.Length > 0).IsTrue();
            AssertThat(craft.Text).Contains(craft.TooltipText);

            // Pressing a refused control answers with the fix, never the failure silently
            // swallowed — and never queues the action the kernel would reject.
            Press(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<CraftAction>()).IsEmpty();
            AssertThat(RenderedText(ui.Forge)).Contains(craft.TooltipText);

            // The card itself still stands with real content — never a blank/collapsed panel.
            var forgeText = RenderedText(ui.Forge);
            AssertThat(forgeText).Contains("Dagger");
            AssertThat(ui.Forge.FindChildren($"RecipeCard_{ScriptedSession.CraftRecipeId}", "PanelContainer",
                recursive: true, owned: false).Count > 0).IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ChangingMaterialSelect_RerendersRecipeCards_WithChosenMaterial()
    {
        var ui = MountMainUi();
        try
        {
            AssertThat(RenderedText(ui.Forge)).Contains("copper"); // dagger's recipe default

            var select = Find<OptionButton>(ui.Forge, "MaterialSelect");
            SelectMaterialByKey(select, "iron");

            AssertThat(RenderedText(ui.Forge)).Contains("iron");

            // The dagger's Craft button now gates on iron (zero on hand), proving the
            // re-render actually re-read SelectedMaterialOr rather than caching copper. Refused
            // but still pressable (P2-SCREEN-09) — the reason names iron in both the tooltip and
            // the button's own label.
            var craft = Find<Button>(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(craft.Disabled).IsFalse();
            AssertThat(craft.TooltipText).Contains("iron");
            AssertThat(craft.Text).Contains("iron");
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>P2-SCREEN-09 bug fix: the material chip used to print the RAW
    /// <c>recipe.MaterialQuantity</c> while every craft gate reads the efficiency-adjusted
    /// <c>needed</c> (<c>max(1, quantity - 1)</c> with the talent) — with Material Efficiency
    /// unlocked it read "copper 2x (have 1)" on a craft that was perfectly legal. Stocked to
    /// exactly the REDUCED amount (one less than the recipe's raw quantity) so the raw-quantity
    /// chip and the effective one disagree, and only one of the two strings can be on screen.</summary>
    [TestCase]
    public void MaterialChip_ShowsEffectiveQuantity_NotRawRecipeQuantity_WithMaterialEfficiencyTalent()
    {
        var state = GameComposition.NewCampaign(ScriptedSession.Seed);
        var reduced = ScriptedSession.CopperNeeded - 1;
        var ui = MountMainUi(new SimAdapter(state with
        {
            Player = state.Player with
            {
                Materials = ImmutableSortedDictionary<string, int>.Empty.SetItem(ScriptedSession.CraftMaterial, reduced),
                Talents = state.Player.Talents.SetItem(
                    ProfessionRegistry.BlacksmithId,
                    ImmutableSortedSet.Create(StringComparer.Ordinal, TalentTree.MaterialEfficiency)),
            },
        }));
        try
        {
            ui.OpenPanel("Forge");

            // Scoped to THIS recipe's own card — other recipes sharing copper as their default
            // material legitimately show their OWN effective quantity, which can coincidentally
            // read "2x" too, so a whole-page text search is not a safe proxy for "the dagger's own
            // chip".
            var card = ui.Forge.FindChildren($"RecipeCard_{ScriptedSession.CraftRecipeId}", "PanelContainer",
                recursive: true, owned: false).OfType<Godot.Control>().Single();

            AssertThat(RenderedText(card))
                .OverrideFailureMessage(
                    $"Expected the EFFECTIVE quantity ({reduced}x, have {reduced}) on the dagger's own " +
                    "card — the chip must read the same number the gate below it reads.")
                .Contains($"{reduced}x (have {reduced})");
            AssertThat(RenderedText(card))
                .OverrideFailureMessage(
                    $"The RAW recipe.MaterialQuantity ({ScriptedSession.CopperNeeded}x) rendered on the " +
                    "dagger's own card — the chip regressed back to the pre-fix number, which lies " +
                    "about a legal craft.")
                .NotContains($"{ScriptedSession.CopperNeeded}x (have {reduced})");

            // The craft is legal on the REDUCED stock alone — proving the chip's number is not
            // merely cosmetic but the same one ActionLegality actually gates on.
            var craft = Find<Button>(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(craft.Disabled).IsFalse();
            AssertThat(craft.TooltipText).IsEqual(string.Empty);
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void TalentCard_EnablesUnlockButton_OnlyWhenCanUnlockIsTrue()
    {
        var ui = MountMainUi();
        try
        {
            // keen-eye has no prerequisites — unlockable from a fresh save.
            var unlockable = Find<Button>(ui.Forge, "Unlock_keen-eye");
            AssertThat(unlockable.Disabled).IsFalse();

            // master-touch requires keen-eye, not yet unlocked — refused, but P2-SCREEN-09 keeps
            // it pressable and names the missing prerequisite right in the label.
            var locked = Find<Button>(ui.Forge, "Unlock_master-touch");
            AssertThat(locked.Disabled).IsFalse();
            AssertThat(locked.Text).Contains("keen-eye");
            Press(ui.Forge, "Unlock_master-touch");
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<UnlockTalentAction>()
                .Any(a => a.NodeId == "master-touch")).IsFalse();

            PressEnabled(ui.Forge, "Unlock_keen-eye");
            var pending = ui.Adapter.AppliedThisPhase.OfType<UnlockTalentAction>().ToList();
            AssertThat(pending.Count).IsEqual(1);
            AssertThat(pending[0].NodeId).IsEqual("keen-eye");
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── U3 (painted-interiors plan): FocusSection sibling coverage — the station-driven
    // scroll/flash must never collapse the panel it lands on (mirrors
    // ZeroMaterials_RendersInsufficientChip_DisablesCraftButton_NoLayoutCollapse's own contract,
    // just for the NEW entry point rather than a fresh Refresh) ──────────────────────────────────

    [TestCase]
    public void FocusSection_CraftAndMaterials_NeverCollapsesTheLayout()
    {
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge");

            ui.Forge.FocusSection("craft");
            AssertThat(ui.Forge.LastFocusedSection).IsEqual("craft");
            // The recipe card itself still stands with real content — never a blank/collapsed panel.
            AssertThat(RenderedText(ui.Forge)).Contains("Dagger");
            AssertThat(ui.Forge.FindChildren($"RecipeCard_{ScriptedSession.CraftRecipeId}", "PanelContainer",
                recursive: true, owned: false).Count > 0).IsTrue();

            ui.Forge.FocusSection("materials");
            AssertThat(ui.Forge.LastFocusedSection).IsEqual("materials");
            AssertThat(RenderedText(ui.Forge)).Contains("copper"); // a vendor row for the craft material
        }
        finally
        {
            Unmount(ui);
        }
    }

    /// <summary>Seen in the running game, 2027-01-02: the anvil opened the Craft view scrolled to
    /// its Recipes header, which put the needs row's Buy button above the visible list while the
    /// next-step line said to press it.</summary>
    [TestCase]
    public async System.Threading.Tasks.Task FocusSection_Craft_KeepsTheNeedsRowAndItsBuyButtonInView()
    {
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge");
            ui.Forge.FocusSection("craft");
            await SettleLayout(ui);
            for (var i = 0; i < 40; i++)
            {
                await ui.ToSignal(ui.GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            var scroll = (ScrollContainer)ui.Forge.FindChild("CraftScroll", recursive: true, owned: false)!;
            var needs = (Control)ui.Forge.FindChild("NeedsSection", recursive: true, owned: false)!;
            AssertThat(scroll.ScrollVertical)
                .OverrideFailureMessage($"The Craft view is scrolled {scroll.ScrollVertical}px down after the anvil opened it.")
                .IsEqual(0);
            AssertThat(needs.GetGlobalRect().Position.Y >= scroll.GetGlobalRect().Position.Y)
                .OverrideFailureMessage($"The needs row ({needs.GetGlobalRect()}) is above the visible list ({scroll.GetGlobalRect()}).")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void FocusSection_UnknownSection_IsANoOp_NeverThrows()
    {
        // Table-validation (InteriorRoomTests.KnownFocusValues) is what stops a bogus Focus from
        // ever shipping in InteriorLayout2D — this only proves FocusSection itself degrades
        // quietly rather than throwing if it is ever handed a value outside that table.
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge");
            ui.Forge.FocusSection("not-a-real-section");
            AssertThat(ui.Forge.LastFocusedSection).IsEqual("not-a-real-section");
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── U23d: the Anvil Map overlay opens through the same real Controls (property-level and
    // real-drive Anvil Map coverage itself lives in ForgeMinigameTests) ──────────────────────────

    [TestCase]
    public void WorkForgeButton_OpensAnvilMapOverlay()
    {
        var ui = MountMainUi();
        try
        {
            ui.Adapter.Queue(new BuyMaterialAction(ScriptedSession.CraftMaterial, ScriptedSession.CopperNeeded));
            ui.Adapter.AdvancePhase();
            ui.OpenPanel("Forge");

            PressEnabled(ui.Forge, $"WorkForge_{ScriptedSession.CraftRecipeId}");
            var overlay = Find<ForgeMinigame>(ui.Forge, "ForgeMinigame");

            AssertThat(overlay.Visible).IsTrue();
            AssertThat(overlay.RecipeId).IsEqual(ScriptedSession.CraftRecipeId);
            AssertThat(overlay.Path.Count).IsGreaterEqual(4);
        }
        finally
        {
            Unmount(ui);
        }
    }

    // ── U3 (the Foundry): forge-tier chip, coal/flux stock chips, UpgradeForgeAction (bell-rider),
    // BuyForgeSupplyAction (immediate) — the two Morning sinks that were fully sim-implemented and
    // console-reachable but had no button in the shipped client. ──────────────────────────────────

    /// <summary>Default seed-2026 campaign with gold/copper/forge-tier/coal/flux overridden —
    /// mirrors <c>RejectionUxTests.CampaignWith</c>'s override shape, widened for the Foundry's
    /// own reserved-key state (<see cref="ForgeTierHandlers.ForgeTierKey"/>, <see
    /// cref="ForgeSupplyHandlers.Coal"/>/<see cref="ForgeSupplyHandlers.Flux"/>). U4 (P6b) adds
    /// <paramref name="commissionsUsed"/> for <see cref="LegendaryCommissionHandlers.CommissionsUsedKey"/> —
    /// additive, default 0, so every existing call site is unaffected.</summary>
    private static SimAdapter FoundryCampaign(int gold, int copper = 0, int tierIndex = 0, int coal = 0, int flux = 0, int commissionsUsed = 0)
    {
        var state = GameComposition.NewCampaign(ScriptedSession.Seed);
        var materials = ImmutableSortedDictionary<string, int>.Empty;
        if (copper > 0) materials = materials.SetItem(MaterialRegistry.Copper, copper);
        if (tierIndex > 0) materials = materials.SetItem(ForgeTierHandlers.ForgeTierKey, tierIndex);
        if (coal > 0) materials = materials.SetItem(ForgeSupplyHandlers.Coal, coal);
        if (flux > 0) materials = materials.SetItem(ForgeSupplyHandlers.Flux, flux);
        if (commissionsUsed > 0) materials = materials.SetItem(LegendaryCommissionHandlers.CommissionsUsedKey, commissionsUsed);

        return new SimAdapter(state with { Player = state.Player with { Gold = gold, Materials = materials } });
    }

    // ── U4 (P6b): the two last dead verbs — MasterworkAttemptAction (a purchased GUARANTEE,
    // resolves immediately) and CommissionLegendaryWorkAction (capped at 4/campaign, a bell-rider)
    // — both sim-complete since Phase D, both now buttons on every recipe card beside whichever
    // craft path that card already offers. ──────────────────────────────────────────────────────

    [TestCase]
    public void BelowForgeTierTwo_MasterworkRowDisabled_ReasonNamesTheTierGate_TierChipShowsCurrentTier()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 999_999, copper: 100, coal: 10, flux: 10)); // tierIndex defaults to 0 (Forge I)
        try
        {
            ui.OpenPanel("Forge");

            AssertThat(RenderedText(ui.Forge)).Contains("Forge I");

            var masterwork = Find<Button>(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");
            var state = ui.Adapter.CurrentState;
            AssertThat(ActionLegality.IsLegal(state, new MasterworkAttemptAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial), state.Phase)).IsFalse();
            // P2-SCREEN-09: refused stays pressable — the blocker lives in the label, not just a
            // tooltip only a hover can see.
            AssertThat(masterwork.Disabled).IsFalse();
            // Assert the NUMBER, not just the words. The gate opens at Forge Tier II
            // (RequiredForgeTierIndex 1, display tier index + 1), and the handler's own rejection
            // says the same. A `Contains("Forge Tier")` assertion passed while this string
            // advertised Tier III, which is exactly how the off-by-one shipped.
            AssertThat(masterwork.TooltipText)
                .Contains($"Forge Tier {MasterworkAttemptHandlers.RequiredForgeTierIndex + 1} or higher");
            AssertThat(masterwork.TooltipText).NotContains(
                $"Forge Tier {MasterworkAttemptHandlers.RequiredForgeTierIndex + 2}");
            AssertThat(masterwork.Text).Contains(masterwork.TooltipText);
            // "(guaranteed)" never renders on a refused control without its blocker alongside it.
            AssertThat(masterwork.Text).Contains("(guaranteed)");
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void AtForgeTierTwo_Affordable_MasterworkAttemptSucceeds_ConsumesExactCoalFluxAndSurcharge_MintsPlayerCraftedItem()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 500, copper: 10, tierIndex: 1, coal: 3, flux: 1));
        try
        {
            ui.OpenPanel("Forge");

            var state = ui.Adapter.CurrentState;
            AssertThat(ActionLegality.IsLegal(state, new MasterworkAttemptAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial), state.Phase)).IsTrue();
            var masterwork = Find<Button>(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");
            AssertThat(masterwork.Disabled).IsFalse();

            // KTD5 evidence: a real Pressed signal, not a hand-built action.
            PressEnabled(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");

            var after = ui.Adapter.CurrentState;
            AssertThat(after.Player.Gold).IsEqual(300); // 500 - 100*(1+1) = 200 surcharge at Tier II
            AssertThat(after.Player.Materials[ForgeSupplyHandlers.Coal]).IsEqual(0);
            AssertThat(after.Player.Materials[ForgeSupplyHandlers.Flux]).IsEqual(0);
            AssertThat(after.Player.Materials[MaterialRegistry.Copper]).IsEqual(8); // 10 - 2 (dagger's MaterialQuantity)

            var minted = after.Items.Values.Single(i => i.RecipeId == ScriptedSession.CraftRecipeId);
            AssertThat(minted.Quality == QualityGrade.Superior || minted.Quality == QualityGrade.Masterwork).IsTrue();
            // "A purchased masterwork still earns attribution beats" — the mint-time half of that
            // proof (the full end-to-end beat is proven at the sim level in
            // MasterworkAttemptHandlersTests, which does not need a Godot runtime to exercise).
            AssertThat(minted.PlayerCrafted).IsTrue();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void MissingFlux_MasterworkRowDisabled_QueueingAnywayRejectsWithNoPartialConsumption()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 500, copper: 10, tierIndex: 1, coal: 3, flux: 0));
        try
        {
            ui.OpenPanel("Forge");

            var masterwork = Find<Button>(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");
            // P2-SCREEN-09: refused but pressable — a press answers with the fix, never a queued
            // action the kernel would reject.
            AssertThat(masterwork.Disabled).IsFalse();
            AssertThat(masterwork.TooltipText).Contains("flux");
            AssertThat(masterwork.Text).Contains("flux");
            Press(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<MasterworkAttemptAction>()).IsEmpty();

            // Also prove the KERNEL itself refuses it with NO partial consumption if some future
            // edit ever queues it anyway, same style as BuyingCoal_WithInsufficientGold_Rejects...
            // above — a stale-enabled row must still cost nothing.
            ui.Adapter.Queue(new MasterworkAttemptAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial));

            AssertThat(ui.Adapter.LastRejections.Count).IsEqual(1);
            AssertThat(ui.Adapter.CurrentState.Player.Gold).IsEqual(500);
            AssertThat(ui.Adapter.CurrentState.Player.Materials[ForgeSupplyHandlers.Coal]).IsEqual(3);
            AssertThat(ui.Adapter.CurrentState.Player.Materials.ContainsKey(ForgeSupplyHandlers.Flux)).IsFalse();
            AssertThat(ui.Adapter.CurrentState.Player.Materials[MaterialRegistry.Copper]).IsEqual(10);
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void LegendaryCommission_AtCap_RowDisabled_ReasonNamesTheCap_CounterReadsZeroRemaining()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 999_999, copper: 100, commissionsUsed: LegendaryCommissionHandlers.MaxPerCampaign));
        try
        {
            ui.OpenPanel("Forge");

            var state = ui.Adapter.CurrentState;
            AssertThat(ActionLegality.IsLegal(state, new CommissionLegendaryWorkAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial), state.Phase)).IsFalse();
            var commission = Find<Button>(ui.Forge, $"Commission_{ScriptedSession.CraftRecipeId}");
            // P2-SCREEN-09: refused but pressable, and the blocker rides alongside the "(N of 4
            // left)" qualifier in the SAME label — that count never renders standing alone as if
            // the control were available.
            AssertThat(commission.Disabled).IsFalse();
            AssertThat(commission.TooltipText).Contains("already spoken for");
            AssertThat(commission.Text).Contains($"0 of {LegendaryCommissionHandlers.MaxPerCampaign}");
            AssertThat(commission.Text).Contains("already spoken for");
            Press(ui.Forge, $"Commission_{ScriptedSession.CraftRecipeId}");
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<CommissionLegendaryWorkAction>()).IsEmpty();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void LegendaryCommission_Affordable_QueuesAsBellRider_TrayShowsVocabString()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 999_999, copper: 100));
        try
        {
            ui.OpenPanel("Forge");

            var state = ui.Adapter.CurrentState;
            AssertThat(ActionLegality.IsLegal(state, new CommissionLegendaryWorkAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial), state.Phase)).IsTrue();
            var commission = Find<Button>(ui.Forge, $"Commission_{ScriptedSession.CraftRecipeId}");
            AssertThat(commission.Disabled).IsFalse();

            // KTD5 evidence: a real Pressed signal.
            PressEnabled(ui.Forge, $"Commission_{ScriptedSession.CraftRecipeId}");

            var queuedAction = new CommissionLegendaryWorkAction(ScriptedSession.CraftRecipeId, ScriptedSession.CraftMaterial);
            AssertThat(ui.Adapter.PendingActions.OfType<CommissionLegendaryWorkAction>().Count()).IsEqual(1);
            var chip = Find<HBoxContainer>(ui, "BellTray").GetChild(0);
            AssertThat(Find<Label>(chip, "Verb").Text).IsEqual(PendingVerbVocab.DisplayName(queuedAction));
        }
        finally { Unmount(ui); }
    }

    // ── P2-SCREEN-23, revised 2027-01-01: a fresh forge stacked full-width refusal walls per recipe
    // card. Masterwork and Commission now show only once available, and a locked one shows nothing.
    // The recipe's own core verb (Craft/Work the forge) is never hidden: it is the day-1 loop the
    // tutorial itself points at. ─────────────────────────────────────────────────────────────────

    /// <summary>Playtest decision, 2027-01-01 (reversible): a locked Masterwork/Commission shows
    /// nothing on the card — no button, no "Not yet on this recipe" line. Swept over every rendered
    /// pair, so a future recipe is covered the day it ships.</summary>
    [TestCase]
    public void DayOne_LockedMasterworkAndCommission_ShowNothingOnTheCard()
    {
        // Tier I (Masterwork always refused) and zero gold (Commission always refused).
        var ui = MountMainUi(FoundryCampaign(gold: 0));
        try
        {
            ui.OpenPanel("Forge");

            var masterworks = AllButtons(ui.Forge)
                .Where(b => b.Name.ToString().StartsWith("Masterwork_", StringComparison.Ordinal))
                .ToList();
            AssertThat(masterworks.Count > 0)
                .OverrideFailureMessage("Swept zero Masterwork buttons - fixture is vacuous.")
                .IsTrue();

            foreach (var masterwork in masterworks)
            {
                var recipeId = masterwork.Name.ToString()["Masterwork_".Length..];
                var commission = Find<Button>(ui.Forge, $"Commission_{recipeId}");

                AssertThat(masterwork.Visible)
                    .OverrideFailureMessage($"{recipeId}: a locked Masterwork Attempt still shows on the card.")
                    .IsFalse();
                AssertThat(commission.Visible)
                    .OverrideFailureMessage($"{recipeId}: a locked Commission Legendary still shows on the card.")
                    .IsFalse();
                AssertThat(RenderedText(ui.Forge))
                    .OverrideFailureMessage($"{recipeId}: the card still explains a locked option.")
                    .NotContains("Not yet on this recipe");
            }
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void EachAdvancedVerb_ShowsOnlyOnceItIsAvailable()
    {
        // Tier I (Masterwork refused) but gold-rich (Commission affordable).
        var ui = MountMainUi(FoundryCampaign(gold: 999_999, copper: 100, coal: 10, flux: 10));
        try
        {
            ui.OpenPanel("Forge");

            var masterwork = Find<Button>(ui.Forge, $"Masterwork_{ScriptedSession.CraftRecipeId}");
            var commission = Find<Button>(ui.Forge, $"Commission_{ScriptedSession.CraftRecipeId}");
            AssertThat(masterwork.Visible)
                .OverrideFailureMessage("A Masterwork Attempt the workshop cannot make yet still shows.")
                .IsFalse();
            AssertThat(commission.Visible)
                .OverrideFailureMessage("An affordable Commission Legendary is hidden.")
                .IsTrue();
        }
        finally { Unmount(ui); }
    }

    /// <summary>Negative control (the ask's own): the recipe's OWN core verb must never be swept
    /// into the Masterwork/Commission collapse above, even on a fresh, otherwise all-refused
    /// forge.</summary>
    [TestCase]
    public void AffordableCraftOnDayOne_NeverFoldedIntoTheAdvancedSummary_StaysDirectlyPressable()
    {
        var ui = MountMainUi();
        try
        {
            ui.Adapter.Queue(new BuyMaterialAction(ScriptedSession.CraftMaterial, ScriptedSession.CopperNeeded));
            ui.Adapter.AdvancePhase();
            ui.OpenPanel("Forge");

            var craft = Find<Button>(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(craft.Visible).IsTrue();
            PressEnabled(ui.Forge, $"Craft_{ScriptedSession.CraftRecipeId}");
            AssertThat(ui.Adapter.AppliedThisPhase.OfType<CraftAction>().Count()).IsEqual(1);
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void FreshSave_TierChipReadsForgeI_UpgradeRowDisabled_ReasonNamesMissingCopper()
    {
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge"); // fresh default campaign: zero copper, Morning day 1

            AssertThat(RenderedText(ui.Forge)).Contains("Forge I");

            var upgrade = Find<Button>(ui.Forge, "UpgradeForge");
            var state = ui.Adapter.CurrentState;
            var legal = ActionLegality.IsLegal(state, new UpgradeForgeAction(), state.Phase);
            AssertThat(legal).IsFalse(); // sanity: the scenario really is illegal, not a stale mirror
            AssertThat(upgrade.Disabled).IsEqual(!legal);
            AssertThat(upgrade.TooltipText).Contains("copper");
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void AffordableUpgrade_InMorning_EnablesRow_PressQueuesBellRider_TrayShowsDisplayName()
    {
        var ui = MountMainUi(FoundryCampaign(gold: ForgeTierHandlers.GoldCost[0], copper: ForgeTierHandlers.OreQuantity));
        try
        {
            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(DayPhase.Morning);
            ui.OpenPanel("Forge");

            var state = ui.Adapter.CurrentState;
            var legal = ActionLegality.IsLegal(state, new UpgradeForgeAction(), state.Phase);
            AssertThat(legal).IsTrue(); // sanity: the scenario really is legal
            var upgrade = Find<Button>(ui.Forge, "UpgradeForge");
            AssertThat(upgrade.Disabled).IsFalse();

            PressEnabled(ui.Forge, "UpgradeForge");

            AssertThat(ui.Adapter.PendingActions.OfType<UpgradeForgeAction>().Count()).IsEqual(1);
            var chip = Find<HBoxContainer>(ui, "BellTray").GetChild(0);
            AssertThat(Find<Label>(chip, "Verb").Text).IsEqual(PendingVerbVocab.DisplayName(new UpgradeForgeAction()));
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void SameAffordableState_InEvening_DisablesRow_ReasonNamesThePhase()
    {
        var ui = MountMainUi(FoundryCampaign(gold: ForgeTierHandlers.GoldCost[0], copper: ForgeTierHandlers.OreQuantity));
        try
        {
            AdvanceToPhase(ui, DayPhase.Evening);
            ui.OpenPanel("Forge");

            var state = ui.Adapter.CurrentState;
            var legal = ActionLegality.IsLegal(state, new UpgradeForgeAction(), state.Phase);
            AssertThat(legal).IsFalse(); // sanity: Morning-only, and it is Evening now

            var upgrade = Find<Button>(ui.Forge, "UpgradeForge");
            AssertThat(upgrade.Disabled).IsTrue();
            AssertThat(upgrade.TooltipText).Contains("Morning");
        }
        finally { Unmount(ui); }
    }

    /// <summary>The <c>BuySupply_*</c> row carries no quantity stepper — only the ore vendor rows
    /// (<c>BuyMat_*</c>/<c>BuyMatQty_*</c>, U8c) do — so every press buys exactly 1 unit AND spends
    /// one of the day's <see cref="ActionBudget.SlotsPerDay"/> (5) action slots, same as any other
    /// real-work handler (<see cref="ForgeSupplyHandlers.Apply"/> guard 5, checked last). This
    /// pins the honest ceiling for a single Morning — five presses succeed, the sixth is correctly
    /// disabled — rather than the ten-presses-in-one-day premise the previous version of this test
    /// assumed (which no stepper ever made true).</summary>
    [TestCase]
    public void BuyingCoal_FiveTimesInOneDay_SpendsTheWholeActionBudget_SixthRowIsDisabled()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 100));
        try
        {
            ui.OpenPanel("Forge");
            var startingGold = ui.Adapter.CurrentState.Player.Gold;

            for (var i = 0; i < ActionBudget.SlotsPerDay; i++)
            {
                PressEnabled(ui.Forge, $"BuySupply_{ForgeSupplyHandlers.Coal}");
            }

            AssertThat(ui.Adapter.CurrentState.Player.Gold)
                .IsEqual(startingGold - ActionBudget.SlotsPerDay * ForgeSupplyHandlers.UnitPrice(ForgeSupplyHandlers.Coal));
            AssertThat(ui.Adapter.CurrentState.Player.Materials[ForgeSupplyHandlers.Coal]).IsEqual(ActionBudget.SlotsPerDay);
            AssertThat(ui.Adapter.CurrentState.ActionSlotsRemaining).IsEqual(0);
            AssertThat(RenderedText(ui.Forge)).Contains(ActionBudget.SlotsPerDay.ToString()); // the Coal stat chip's own value

            var sixthRow = Find<Button>(ui.Forge, $"BuySupply_{ForgeSupplyHandlers.Coal}");
            AssertThat(sixthRow.Disabled).IsTrue();
            AssertThat(sixthRow.TooltipText).Contains("No action slots left today");
        }
        finally { Unmount(ui); }
    }

    /// <summary>Flux mirrors coal's row exactly (same handler, different key/price) — this proves
    /// its OWN button is a real, independently-clickable path rather than assuming coal's coverage
    /// carries over.</summary>
    [TestCase]
    public void BuyingFlux_PressEnabled_DropsGoldByUnitPrice_IncrementsFluxChip()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 100));
        try
        {
            ui.OpenPanel("Forge");
            var startingGold = ui.Adapter.CurrentState.Player.Gold;

            PressEnabled(ui.Forge, $"BuySupply_{ForgeSupplyHandlers.Flux}");

            AssertThat(ui.Adapter.CurrentState.Player.Gold).IsEqual(startingGold - ForgeSupplyHandlers.UnitPrice(ForgeSupplyHandlers.Flux));
            AssertThat(ui.Adapter.CurrentState.Player.Materials[ForgeSupplyHandlers.Flux]).IsEqual(1);
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void BuyingCoal_WithInsufficientGold_RejectsWithNoStateChange()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 0));
        try
        {
            ui.OpenPanel("Forge");

            // The row itself renders Disabled for this state (proven by the enable-mirror tests
            // above) — the insufficient-gold path is exercised the same way RejectionUxTests does,
            // queuing directly to prove the KERNEL still refuses it even if some future edit ever
            // let a stale-enabled row through.
            AssertThat(Find<Button>(ui.Forge, $"BuySupply_{ForgeSupplyHandlers.Coal}").Disabled).IsTrue();

            ui.Adapter.Queue(new BuyForgeSupplyAction(ForgeSupplyHandlers.Coal, 1));

            AssertThat(ui.Adapter.LastRejections.Count).IsEqual(1);
            AssertThat(ui.Adapter.CurrentState.Player.Gold).IsEqual(0);
            AssertThat(ui.Adapter.CurrentState.Player.Materials.ContainsKey(ForgeSupplyHandlers.Coal)).IsFalse();

            // Expected wording comes from MainUi's own mapper, not a literal retyped here
            // (P2-HONEST-10) — it moves with the mapper's copy instead of going stale against it.
            var rejected = ui.Adapter.LastRejections.Single();
            AssertThat(RenderedText(ui)).Contains(MainUi.FriendlyRejection(rejected.Reason, rejected.Action));
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void AtMaxTier_UpgradeRowDisabled_ReasonNamesTheMaximum()
    {
        var maxTierIndex = ForgeTierHandlers.MaxUpgradeIndex + 1; // Forge V — nothing left to buy
        var ui = MountMainUi(FoundryCampaign(gold: 999_999, tierIndex: maxTierIndex));
        try
        {
            ui.OpenPanel("Forge");

            AssertThat(ForgeTierHandlers.CurrentTierIndex(ui.Adapter.CurrentState.Player)).IsEqual(maxTierIndex);
            var state = ui.Adapter.CurrentState;
            var legal = ActionLegality.IsLegal(state, new UpgradeForgeAction(), state.Phase);
            AssertThat(legal).IsFalse();

            var upgrade = Find<Button>(ui.Forge, "UpgradeForge");
            AssertThat(upgrade.Disabled).IsTrue();
            AssertThat(upgrade.TooltipText).Contains("maximum");
            AssertThat(RenderedText(ui.Forge)).Contains("Forge V");
        }
        finally { Unmount(ui); }
    }

    // ── U8c: the buymat quantity stepper — pure friction relief riding this panel's vendor row.
    // It names no ledger line and changes no hero's outcome; the one real hazard is the action
    // budget (BuyMaterialAction must cost ONE slot per LINE, never one slot per unit) — that is
    // what the first test below actually proves. ──────────────────────────────────────────────

    [TestCase]
    public void BuyingTenCopperInOneClick_SpendsExactlyOneActionSlot_DropsGoldByTheFullQuote_StockRisesByTen()
    {
        var fullQuote = MaterialVendorHandlers.QuoteCost(MaterialRegistry.Copper, 10);
        var ui = MountMainUi(FoundryCampaign(gold: fullQuote));
        try
        {
            ui.OpenPanel("Forge");
            // U-T7-1 (register #149): a bare open lands on the CRAFT section now, not the merged
            // panel — the vendor's nineteen priced rows and their steppers live behind the Materials
            // tab. This test is about the vendor row itself, so it presses the tab a player would.
            Press(ui.Forge, "ForgeTab_materials");
            var startingSlots = ui.Adapter.CurrentState.ActionSlotsRemaining;

            var qty = Find<SpinBox>(ui.Forge, $"BuyMatQty_{MaterialRegistry.Copper}");
            qty.Value = 10; // the same SpinBox.Value-drives-ValueChanged idiom ShopPanelTests uses
            AssertThat(qty.Value).IsEqual(10.0); // sanity: the stepper actually took the value

            // The button's own re-paint (wired to the SpinBox) is the client half of the contract
            // this unit adds — proven here alongside the kernel-level assertions below.
            var buy = Find<Button>(ui.Forge, $"BuyMat_{MaterialRegistry.Copper}");
            AssertThat(buy.Text).IsEqual("Buy 10");
            AssertThat(buy.Disabled).IsFalse();

            // KTD5 evidence: a real Pressed signal, not a hand-built action — same idiom as every
            // other PressEnabled call in this file.
            PressEnabled(ui.Forge, $"BuyMat_{MaterialRegistry.Copper}");

            var after = ui.Adapter.CurrentState;
            // THE hazard this unit calls out: one click, one slot — never ten.
            AssertThat(after.ActionSlotsRemaining).IsEqual(startingSlots - 1);
            AssertThat(after.Player.Gold).IsEqual(0); // fullQuote spent, to the gold piece
            AssertThat(after.Player.Materials[MaterialRegistry.Copper]).IsEqual(10);
        }
        finally { Unmount(ui); }
    }

    [TestCase(0)]
    [TestCase(-5)]
    public void NonPositiveQuantity_QueuedDirectly_RejectedWithNoStateChange(int quantity)
    {
        // The SpinBox floors at 1 (MinValue), so a real click can never submit this — same
        // "prove the kernel refuses it even if some future edit ever let a bad value through"
        // idiom as MissingFlux_MasterworkRowDisabled_QueueingAnywayRejectsWithNoPartialConsumption
        // above, for the OTHER end of the same guard (MaterialVendorHandlers.Apply check 1).
        var ui = MountMainUi(FoundryCampaign(gold: 1000));
        try
        {
            ui.OpenPanel("Forge");
            var before = ui.Adapter.CurrentState;

            ui.Adapter.Queue(new BuyMaterialAction(MaterialRegistry.Copper, quantity));

            AssertThat(ui.Adapter.LastRejections.Count).IsEqual(1);
            AssertThat(ui.Adapter.CurrentState.Player.Gold).IsEqual(before.Player.Gold);
            AssertThat(ui.Adapter.CurrentState.Player.Materials.ContainsKey(MaterialRegistry.Copper)).IsFalse();
        }
        finally { Unmount(ui); }
    }

    [TestCase]
    public void BuyMatQtyStepper_DefaultsToOne_UnaffordableQuantity_DisablesTheSameButton()
    {
        // Exactly enough gold for 1 copper, not for 2 — proves the button's initial paint (qty
        // untouched) still gates on the 1-unit default, byte-identical to before this unit, and
        // that dialing the SAME row up to 2 flips the SAME button to Disabled with a live reason.
        var oneQuote = MaterialVendorHandlers.QuoteCost(MaterialRegistry.Copper, 1);
        var ui = MountMainUi(FoundryCampaign(gold: oneQuote));
        try
        {
            ui.OpenPanel("Forge");
            // U-T7-1 (register #149): a bare open lands on the CRAFT section now, not the merged
            // panel — the vendor's nineteen priced rows and their steppers live behind the Materials
            // tab. This test is about the vendor row itself, so it presses the tab a player would.
            Press(ui.Forge, "ForgeTab_materials");

            var buy = Find<Button>(ui.Forge, $"BuyMat_{MaterialRegistry.Copper}");
            AssertThat(buy.Text).IsEqual("Buy 1");
            AssertThat(buy.Disabled).IsFalse();

            Find<SpinBox>(ui.Forge, $"BuyMatQty_{MaterialRegistry.Copper}").Value = 2;

            AssertThat(buy.Text).IsEqual("Buy 2");
            AssertThat(buy.Disabled).IsTrue();
            AssertThat(buy.TooltipText).Contains("can't afford");
        }
        finally { Unmount(ui); }
    }

    /// <summary>P2-SCREEN-27 (owner GPU capture, ForgePanel materials tab): the quantity stepper
    /// used to draw as its own thin row underneath the ListRow it re-gates — a bare "qty:" line
    /// orphaned between one material and the next, with nothing tying it back to the button it
    /// modifies. Phrased against the property, not the instance ("the Copper row" would miss the
    /// other eighteen): every priced material's stepper must share the SAME ListRow ancestor as
    /// its own Buy button, not float in a row of its own.</summary>
    [TestCase]
    public void EveryVendorRow_QuantityStepperSharesItsListRow_WithTheBuyButtonItRegates()
    {
        var ui = MountMainUi(FoundryCampaign(gold: 999_999));
        try
        {
            ui.OpenPanel("Forge");
            Press(ui.Forge, "ForgeTab_materials");

            foreach (var key in MaterialRegistry.PricedPool)
            {
                var buy = Find<Button>(ui.Forge, $"BuyMat_{key}");
                var spin = Find<SpinBox>(ui.Forge, $"BuyMatQty_{key}");

                var buyRow = NearestListRowAbove(buy);
                var spinRow = NearestListRowAbove(spin);

                AssertThat(spinRow)
                    .OverrideFailureMessage($"'{key}' quantity stepper is not inside the same ListRow as its Buy button")
                    .IsEqual(buyRow);
            }
        }
        finally { Unmount(ui); }
    }

    /// <summary>Walks up from <paramref name="node"/> to the <c>UiKit.ListRow</c> row it draws in
    /// — identified by that row's own <c>ListRowContent</c> HBox, not by the outer row node.
    ///
    /// <para><b>Why not the row itself.</b> Every <c>UiKit.ListRow</c> asks to be named "ListRow"
    /// and they are all added to ONE parent, so only the first of the nineteen keeps that name:
    /// <c>AddChild</c> without <c>forceReadableName</c> resolves a sibling collision by rewriting
    /// the name to <c>@&lt;ClassName&gt;@&lt;n&gt;</c> — measured 2026-09-14, and note it is the
    /// CLASS name, so the rewritten name does not contain "ListRow" at all. This test's first
    /// version walked for the literal name and failed on <c>BuyMat_iron</c> with "no ancestor
    /// named 'ListRow'" while the defect it hunts was entirely absent. Each row's content HBox is
    /// an only child of its own row, so no collision ever renames it.</para></summary>
    private static Node NearestListRowAbove(Node node)
    {
        var current = node.GetParent();
        while (current is not null && current.Name.ToString() != "ListRowContent")
        {
            current = current.GetParent();
        }

        AssertThat(current)
            .OverrideFailureMessage($"no UiKit.ListRow ancestor above {node.Name}")
            .IsNotNull();
        return current!;
    }

    /// <summary>Select a <c>MaterialSelect</c> item by its displayed text (never a hardcoded
    /// index — <c>RecipeTable.MaterialGrades</c> is alphabetical, not insertion-order) and emit
    /// the same <c>ItemSelected</c> signal a real dropdown pick fires, driving the panel's
    /// <c>Refresh()</c> exactly as a player's click would.</summary>
    private static void SelectMaterialByKey(OptionButton select, string materialKey)
    {
        for (var i = 0; i < select.ItemCount; i++)
        {
            if (select.GetItemText(i) == materialKey)
            {
                select.Selected = i;
                select.EmitSignal(OptionButton.SignalName.ItemSelected, i);
                return;
            }
        }

        throw new InvalidOperationException($"No MaterialSelect item '{materialKey}'.");
    }

    // ── U-T1-10 (register #157/#149): "an enabled button the sim then rejects stops existing" —
    // sweep every ENABLED craft/work/masterwork/commission button the panel actually renders, and
    // prove ActionLegality (the sim's own mirror) agrees with the rendering. Iterating the RENDERED
    // button set (rather than a hand-maintained id list) means a new verb is covered the day it
    // ships, the same reflection-over-what-exists idiom ActionReachabilityCensusTests and
    // ActionLegalityTests already use on the sim side. ──────────────────────────────────────────

    /// <summary>Generously stocked AND fully talent-unlocked (every blacksmith node, including the
    /// two U-T1-9 Forge-Tier-gated ones) so every tier's Craft/Work-the-forge/Masterwork/Commission
    /// buttons render enabled — the broad sweep this test needs, not just the tier-1 slice a plain
    /// fresh save would offer.</summary>
    private static SimAdapter FullyUnlockedRichSession()
    {
        var state = GameComposition.NewCampaign(ScriptedSession.Seed);
        var materials = ImmutableSortedDictionary<string, int>.Empty
            .SetItem(MaterialRegistry.Copper, 1000)
            .SetItem(MaterialRegistry.Iron, 1000)
            .SetItem(MaterialRegistry.Steel, 1000)
            .SetItem(MaterialRegistry.Mithril, 1000)
            .SetItem(ForgeSupplyHandlers.Coal, 100)
            .SetItem(ForgeSupplyHandlers.Flux, 100)
            .SetItem(ForgeTierHandlers.ForgeTierKey, ForgeTierHandlers.MaxUpgradeIndex);
        var everyBlacksmithTalent = ImmutableSortedSet.CreateRange(StringComparer.Ordinal, TalentTree.Nodes.Keys);

        return new SimAdapter(state with
        {
            Player = state.Player with
            {
                Gold = 999_999,
                Materials = materials,
                Talents = state.Player.Talents.SetItem(ProfessionRegistry.BlacksmithId, everyBlacksmithTalent),
            },
        });
    }

    /// <summary>Rebuilds the <see cref="PlayerAction"/> a button's own <c>Pressed</c> handler would
    /// queue, from nothing but its rendered <c>Name</c> — the recipe id suffix plus the recipe's own
    /// material (this test never touches <c>MaterialSelect</c>, so every card stays on "(recipe
    /// default)", exactly <see cref="ForgePanel.SelectedMaterialOr"/>'s own no-op path). Returns
    /// null for a button name this sweep doesn't cover (Unlock/BuySupply/UpgradeForge/... — covered
    /// by their own dedicated tests elsewhere in this file).</summary>
    private static PlayerAction? RebuildAction(string buttonName)
    {
        (string Prefix, Func<string, string, PlayerAction> Build)[] verbs =
        [
            ("Craft_", (id, mat) => new CraftAction(id, mat)),
            ("WorkForge_", (id, mat) => new CraftAction(id, mat)),
            ("Brew_", (id, mat) => new CraftAction(id, mat)),
            ("Assemble_", (id, mat) => new CraftAction(id, mat)),
            ("Scrape_", (id, mat) => new CraftAction(id, mat)),
            ("Masterwork_", (id, mat) => new MasterworkAttemptAction(id, mat)),
            ("Commission_", (id, mat) => new CommissionLegendaryWorkAction(id, mat)),
        ];

        foreach (var (prefix, build) in verbs)
        {
            if (!buttonName.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var recipeId = buttonName[prefix.Length..];
            if (!ProfessionRegistry.TryGetRecipe(recipeId, out var recipe))
            {
                return null; // not actually a recipe-shaped suffix (defensive; never hit today)
            }

            return build(recipeId, recipe!.MaterialKey);
        }

        return null;
    }

    /// <summary>Every <see cref="Button"/> anywhere under <paramref name="root"/> — same recursive
    /// walk-the-live-tree shape as <c>UiTestSupport.DisableAllRendering</c>, so a button nested
    /// inside any future wrapper container is still found without this test needing to know the
    /// panel's internal layout.</summary>
    private static List<Button> AllButtons(Node root)
    {
        var found = new List<Button>();
        if (root is Button button)
        {
            found.Add(button);
        }

        foreach (var child in root.GetChildren())
        {
            found.AddRange(AllButtons(child));
        }

        return found;
    }

    /// <summary>
    /// P2-SCREEN-09's own enforcement instrument, proven by reflection since the real proof is a
    /// COMPILE error: <c>SimPanel.AddButton</c> must have exactly one overload, and it must take a
    /// verdict. Before this unit the 4-arg (no-verdict) overload existed alongside a 5-arg one —
    /// the easy, unreviewed path that let ~23 hand-rolled <c>.Disabled</c> sites accumulate
    /// instead of going through this seam. A second overload reappearing (even a "compatibility"
    /// one) reopens that exact path, silently, so this fails BY COUNT rather than trusting nobody
    /// ever adds one back.
    /// </summary>
    [TestCase]
    public void AddButton_HasExactlyOneOverload_AndItTakesAVerdict()
    {
        var overloads = typeof(GodotClient.Panels.SimPanel)
            .GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance)
            .Where(m => m.Name == "AddButton")
            .ToList();

        AssertThat(overloads.Count)
            .OverrideFailureMessage(
                $"Found {overloads.Count} AddButton overload(s) on SimPanel — P2-SCREEN-09's whole " +
                "point is that there is exactly ONE way to add a button that submits a sim verb, so a " +
                "second (no-verdict) overload silently reopens the easy, unreviewed path this unit closed.")
            .IsEqual(1);

        var hasVerdictParameter = overloads[0].GetParameters().Any(p => p.ParameterType.Name == "Verdict");
        AssertThat(hasVerdictParameter)
            .OverrideFailureMessage(
                "SimPanel.AddButton no longer takes a Verdict parameter — a button with no verdict must " +
                "be a compile error, and this reflection check is the proof that the parameter is still there.")
            .IsTrue();
    }

    [TestCase]
    public void EveryEnabledCraftButton_IsAnActionTheSimAcceptsToday()
    {
        var ui = MountMainUi(FullyUnlockedRichSession());
        try
        {
            ui.OpenPanel("Forge");
            var state = ui.Adapter.CurrentState;

            // P2-SCREEN-09: every craft/work/masterwork/commission button covered by
            // RebuildAction now stays PRESSABLE (Disabled=false) even when refused — the honest
            // "enabled" signal for THIS sweep's scope is an empty TooltipText (AddButton's own
            // contract: empty when legal, the reason when refused), not Button.Disabled.
            var enabledButtons = AllButtons(ui.Forge).Where(b => string.IsNullOrEmpty(b.TooltipText)).ToList();

            var swept = 0;
            foreach (var button in enabledButtons)
            {
                var action = RebuildAction(button.Name.ToString());
                if (action is null)
                {
                    continue; // a verb outside this sweep's scope (Unlock/BuySupply/UpgradeForge/...)
                }

                swept++;
                var legal = ActionLegality.IsLegal(state, action, state.Phase);
                AssertThat(legal)
                    .OverrideFailureMessage($"{button.Name}: rendered ENABLED but ActionLegality.IsLegal says no for {action}.")
                    .IsTrue();
            }

            // Fixture-assumption guard: a broken sweep (wrong panel, wrong session) would pass
            // vacuously by finding nothing to check.
            AssertThat(swept > 0)
                .OverrideFailureMessage("Swept zero craft/work/masterwork/commission buttons — the fixture is vacuous.")
                .IsTrue();
        }
        finally { Unmount(ui); }
    }

    /// <summary>Every gated verb <see cref="SimPanel.AddButton"/> can name in the Forge — used to
    /// DISCOVER which on-screen buttons this census's label/legality checks apply to, from a
    /// button's own rendered <c>Name</c> prefix rather than a hand-listed recipe/node id array
    /// (P2-KTD3: a literal id array stops covering the family the moment a new recipe or talent
    /// ships).</summary>
    private static readonly string[] GatedVerbPrefixes =
    [
        "Craft_", "WorkForge_", "Brew_", "Assemble_", "Scrape_", "ForgeAnother_",
        "Masterwork_", "Commission_", "Unlock_",
    ];

    /// <summary>
    /// P2-SCREEN-09's own census, over a state that is BOTH out of materials (a fresh save always
    /// is) AND out of action slots (drained here on cost-free talent unlocks, so the check covers
    /// the OTHER refusal shape too — the one <c>affordable</c> alone never used to catch). Every
    /// gated verb rendered on screen — discovered by name prefix, not a hand-written fixture list
    /// — is checked both ways: refused means the button's OWN label names its blocker (never a
    /// tooltip-only secret) and stays pressable; not-refused means <see cref="ActionLegality"/>
    /// (the one legality authority) actually agrees it is legal right now.
    /// </summary>
    [TestCase]
    public void ZeroMaterialsAndZeroSlots_EveryRefusedVerbNamesItsBlockerInItsOwnLabel_EveryOtherOneIsLegal()
    {
        var ui = MountMainUi();
        try
        {
            ui.OpenPanel("Forge");

            // Drain the whole day's action budget on cost-free talent unlocks (no material or
            // gold dependency — KeenEye/MaterialEfficiency need no prerequisite at Forge I, and
            // unlocking either legalizes one more of the remaining three) so the SAME captured
            // screen also exercises "No action slots left today", not only material shortage.
            foreach (var nodeId in new[] { "keen-eye", "material-efficiency", "master-touch", "weapon-specialist", "material-mastery" })
            {
                ui.Adapter.Queue(new UnlockTalentAction(nodeId, ProfessionRegistry.BlacksmithId));
            }

            AssertThat(ui.Adapter.CurrentState.ActionSlotsRemaining).IsEqual(0);
            AssertThat(ui.Adapter.CurrentState.Player.Materials.IsEmpty).IsTrue();
            ui.OpenPanel("Forge"); // fresh read, same idiom FocusSection's own doc uses

            var state = ui.Adapter.CurrentState;
            var checkedRefused = 0;
            var checkedLegal = 0;
            foreach (var button in AllButtons(ui.Forge))
            {
                var name = button.Name.ToString();
                if (!GatedVerbPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
                {
                    continue; // not a gated sim verb — a tab, a close button, a nav shortcut, ...
                }

                if (!string.IsNullOrEmpty(button.TooltipText))
                {
                    checkedRefused++;
                    AssertThat(button.Disabled)
                        .OverrideFailureMessage($"{name}: refused but Disabled=true — a refused Forge verb must stay pressable.")
                        .IsFalse();
                    AssertThat(button.Text)
                        .OverrideFailureMessage($"{name}: refused (reason '{button.TooltipText}') but its own label never names it: '{button.Text}'.")
                        .Contains(button.TooltipText);
                    continue;
                }

                var action = RebuildAction(name);
                if (action is null)
                {
                    continue; // Unlock_ isn't in RebuildAction's scope — its label check above still ran
                }

                checkedLegal++;
                AssertThat(ActionLegality.IsLegal(state, action, state.Phase))
                    .OverrideFailureMessage($"{name}: rendered with no reason (legal) but ActionLegality.IsLegal says no for {action}.")
                    .IsTrue();
            }

            // Fixture-assumption guard: a broken sweep would pass vacuously by finding nothing.
            AssertThat(checkedRefused > 0)
                .OverrideFailureMessage("Swept zero refused verbs — the fixture is vacuous.")
                .IsTrue();
        }
        finally { Unmount(ui); }
    }

    // ── P2-HONEST-16: ConsumableEffect.Magnitude gets a client reader ──────────────────────────
    // SuggestedPrice and ExpeditionResolver both key real math off Magnitude (a potion's heal
    // AMOUNT), but no godot/scripts file read it before this — the recipe card printed "Atk 0,
    // Def 0" for Field Salve and said nothing else. Driven off the recipe's OWN Magnitude (never
    // a hardcoded "6"), so a future retune of Field Salve's heal amount moves this assertion's
    // target with it, not just the production copy.

    [TestCase]
    public void ConsumableRecipeCard_ShowsItsRealHealAmount_ReadFromTheRecipesOwnMagnitude()
    {
        var ui = MountMainUi();
        try
        {
            var recipe = RecipeTable.All["field-salve"];
            var magnitude = recipe.Effect!.Magnitude;

            var card = Find<PanelContainer>(ui.Forge, $"RecipeCard_{recipe.RecipeId}");
            var cardText = RenderedText(card);
            AssertThat(cardText).Contains("Heals");
            AssertThat(cardText).Contains(magnitude.ToString());
        }
        finally { Unmount(ui); }
    }

    /// <summary>The negative half: a gear recipe (no <see cref="Recipe.Effect"/> at all) must
    /// render no heal amount — proves the reader is gated on real data, not always-on copy that
    /// would still read green if the magnitude silently stopped rendering for consumables.</summary>
    [TestCase]
    public void GearRecipeCard_WithNoConsumableEffect_RendersNoHealAmount()
    {
        var ui = MountMainUi();
        try
        {
            AssertThat(RecipeTable.All[ScriptedSession.CraftRecipeId].Effect).IsNull(); // fixture assumption
            var card = Find<PanelContainer>(ui.Forge, $"RecipeCard_{ScriptedSession.CraftRecipeId}");
            AssertThat(RenderedText(card)).NotContains("Heals");
        }
        finally { Unmount(ui); }
    }
}
#endif
