#if GDUNIT_TESTS
using GdUnit4;
using Godot;
using GodotClient.Ui;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// U36 (§11, MAKERS-MARK.md "She has a body and a face", R27): Bryn's banner now carries a
/// portrait alongside her lines — the hero-portrait mechanism (<see cref="UiKit.PortraitFrame"/>/
/// <see cref="UiKit.ArtRect"/>), never a second one invented for her.
///
/// <para><b>Her portrait is committed art now</b> (<c>godot/assets/art/mentor-bryn.png</c>, 56x56,
/// provenance in <c>art/build/mentor-bryn.build.json</c>), so the banner takes <c>ArtRect</c>'s
/// real-texture branch and this suite pins that she has a face. The missing-art branch is still
/// pinned, through the same <see cref="UiKit.PortraitFrame"/> call with an id that can never
/// exist: a loud, captioned placeholder plus the one <see cref="GodotClient.Tools.EngineDistress"/>
/// warning that branch always fires, never a silent gap.</para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MentorBannerPortraitTests
{
    private static MentorBanner Built()
    {
        UiKit.ResetArtMissWarningsForTests();
        GodotClient.Tools.EngineDistress.ResetForTests();

        var banner = new MentorBanner();
        banner.Build();
        return banner;
    }

    [TestCase]
    public void Banner_CarriesAPortraitFrame_ForHerOwnPortraitId()
    {
        var banner = Built();
        try
        {
            var portrait = banner.FindChild("MentorBannerPortrait", recursive: true, owned: false);
            AssertThat(portrait)
                .OverrideFailureMessage("MentorBanner.Build() no longer builds a portrait child — she has lost her face again.")
                .IsNotNull();
        }
        finally { banner.Free(); }
    }

    /// <summary>"At draw size, no runtime scale" — the #471/#487 defect shape, checked directly: no
    /// <see cref="CanvasItem.Scale"/> multiplier anywhere in the portrait's own node chain. Layout
    /// goes through <see cref="Control.CustomMinimumSize"/> + <see
    /// cref="TextureRect.ExpandModeEnum.IgnoreSize"/> alone (the same mechanism every hero portrait
    /// card already uses) — if real art for "mentor-bryn" has landed on this checkout, its own tile
    /// is pinned to exactly <c>MentorPortraitSize</c> (56px) square, whatever the source PNG's
    /// native pixel dimensions are.</summary>
    [TestCase]
    public void Portrait_HasNoRuntimeScaleKnob_AndSizesTheRealArtTileToHerFixedDrawSize()
    {
        var banner = Built();
        try
        {
            var portrait = banner.FindChild("MentorBannerPortrait", recursive: true, owned: false) as Control;
            AssertThat(portrait).IsNotNull();
            AssertThat(portrait!.Scale)
                .OverrideFailureMessage("Her portrait carries a non-identity Scale — that is the exact runtime-scale-knob defect shape (#471/#487), not a size request.")
                .IsEqual(Vector2.One);

            if (portrait.FindChild("ArtRect", recursive: true, owned: false) is TextureRect artRect)
            {
                AssertThat(artRect.CustomMinimumSize).IsEqual(new Vector2(56f, 56f));
                AssertThat(artRect.Scale).IsEqual(Vector2.One);
                AssertThat(artRect.ExpandMode).IsEqual(TextureRect.ExpandModeEnum.IgnoreSize);
            }
        }
        finally { banner.Free(); }
    }

    /// <summary>She has a face: her committed portrait resolves, so the banner draws the real
    /// texture and never the placeholder. A red here means the PNG, its import sidecar or its
    /// manifest row went missing again.</summary>
    [TestCase]
    public void HerCommittedPortrait_DrawsRealArt_NeverThePlaceholder()
    {
        var banner = Built();
        try
        {
            var portrait = banner.FindChild("MentorBannerPortrait", recursive: true, owned: false);
            AssertThat(portrait).IsNotNull();

            AssertThat(portrait!.FindChild("ArtRectFallback", recursive: true, owned: false))
                .OverrideFailureMessage(
                    $"'{MentorVoice.PortraitId}' fell back to the placeholder box — her committed "
                    + "portrait no longer resolves (check the PNG, its .import and art-manifest.json).")
                .IsNull();
            AssertThat(portrait.FindChild("ArtRect", recursive: true, owned: false) as TextureRect)
                .OverrideFailureMessage("Her portrait frame holds no textured ArtRect.")
                .IsNotNull();
        }
        finally { banner.Free(); }
    }

    /// <summary>The missing-asset path must be LOUD, at the draw site — never a silent flat box.
    /// Her own id resolves now, so this drives the identical <see cref="UiKit.PortraitFrame"/> call
    /// the banner makes with an id that has no committed art and never will.</summary>
    [TestCase]
    public void MissingPortraitArt_RendersALoudFallback_AndWarnsOnce()
    {
        const string bogusId = "mentor-nobody-no-such-art";
        UiKit.ResetArtMissWarningsForTests();
        GodotClient.Tools.EngineDistress.ResetForTests();

        var portrait = UiKit.PortraitFrame(bogusId, 56f);
        try
        {
            AssertThat(portrait.FindChild("ArtRectFallback", recursive: true, owned: false))
                .OverrideFailureMessage("A portrait id with no committed art drew no placeholder box.")
                .IsNotNull();

            var warned = false;
            foreach (var message in GodotClient.Tools.EngineDistress.Messages)
            {
                if (message.Contains(bogusId))
                {
                    warned = true;
                    break;
                }
            }

            AssertThat(warned)
                .OverrideFailureMessage(
                    $"No EngineDistress warning named '{bogusId}' — a missing portrait "
                    + "degraded silently instead of announcing itself at the draw site.")
                .IsTrue();
        }
        finally { portrait.Free(); }
    }
}
#endif
