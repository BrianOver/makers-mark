#if GDUNIT_TESTS
using System;
using System.Linq;
using GdUnit4;
using Godot;
using GodotClient.Audio;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The cues that play a committed sample instead of their synthesized recipe
/// (<see cref="SfxLibrary.SampleDir"/>). The owner's verdict on the synthesized set was that the
/// sounds were bad; these twelve were replaced first because they are the ones heard most, and the bellows
/// pump stroke followed.
///
/// <para>Level is not pinned here. <c>MixBudgetCensusTests.EveryCue_LandsInItsBudgetBand</c> already
/// walks every <see cref="Cue"/> through <see cref="SfxLibrary.Get"/>, so a sample that loaded out of
/// band is a red build there. What this suite pins is the part that census cannot see: that the
/// files are actually the thing being played.</para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SfxSampleTests
{
    private static readonly Cue[] SampledCues =
    {
        Cue.HammerOnBeat, Cue.HammerOffBeat, Cue.Quench, Cue.Coin, Cue.Shelve, Cue.CraftDone,
        Cue.Bell, Cue.BountyPost, Cue.PartyDepart, Cue.Rejected, Cue.PanelOpen, Cue.PanelClose, Cue.Bellows,
    };

    /// <summary>Both directions: a sample that stops resolving silently falls back to the synth
    /// recipe (the loader is null-tolerant by design), and a new file nobody listed would change a
    /// cue with no review. Either is a red build, never a quiet swap.</summary>
    [TestCase]
    public void TheSampledCueSet_IsExactlyThePinnedThirteen()
    {
        var actual = Enum.GetValues<Cue>().Where(SfxLibrary.HasSample).OrderBy(c => c.ToString()).ToArray();
        var expected = SampledCues.OrderBy(c => c.ToString()).ToArray();

        AssertThat(string.Join(", ", actual))
            .OverrideFailureMessage(
                $"Cues with a committed sample are [{string.Join(", ", actual)}], expected "
                + $"[{string.Join(", ", expected)}]. A missing one means its .wav or .import is gone and the "
                + "cue fell back to the synth; an extra one means a file was added without listing it here.")
            .IsEqual(string.Join(", ", expected));
    }

    /// <summary>A file that imports as anything but 16-bit mono PCM at the synth's own rate is
    /// ignored with a warning and the cue is synthesized — which would pass the set test above
    /// (the file exists) while playing the old sound. Godot imports WAV as QOA by default, so a
    /// sidecar regenerated with default settings is exactly how that would happen.</summary>
    [TestCase]
    public void EverySample_ImportsInTheFormatTheLoaderReads()
    {
        foreach (var cue in SampledCues)
        {
            var wav = GD.Load<AudioStreamWav>($"{SfxLibrary.SampleDir}/{cue}.wav");
            AssertThat(wav).OverrideFailureMessage($"{cue}.wav did not load as an AudioStreamWav.").IsNotNull();
            AssertThat(wav!.Format == AudioStreamWav.FormatEnum.Format16Bits && !wav.Stereo && wav.MixRate == Synth.SampleRate)
                .OverrideFailureMessage(
                    $"{cue}.wav imported as {wav.Format}, stereo={wav.Stereo}, {wav.MixRate} Hz — the loader "
                    + $"reads 16-bit mono at {Synth.SampleRate} Hz only and will synthesize this cue instead. "
                    + "Set compress/mode=0 in its .import and reimport.")
                .IsTrue();
        }
    }
}
#endif
