using GdUnit4;
using Godot;
using GodotClient.Town2d;
using GodotClient.Ui;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// The owner's playtest note: "the bottom text is too small/hard to read". Every size in the theme
/// is a fixed pixel count tuned at 1152x648, so on a large window the text stayed that many pixels
/// tall. <see cref="UiSettings.AutoFitFactor"/> enlarges the whole UI with the window; these tests
/// pin the three things that must stay true of it.
/// </summary>
[TestSuite]
public class UiFitsTheWindowTests
{
    private static readonly Vector2I[] Windows =
    [
        new(1152, 648), new(1280, 720), new(1600, 900), new(1920, 1080), new(2560, 1440), new(3840, 2160),
        new(3440, 1440), new(2560, 1080),
    ];

    [TestCase]
    public void TheDesignSizedWindow_IsNotEnlarged()
    {
        AssertThat(UiSettings.AutoFitFactor(new Vector2I(1152, 648))).IsEqual(1f);
        AssertThat(UiSettings.AutoFitFactor(new Vector2I(1280, 720))).IsEqual(1f);
    }

    [TestCase]
    public void ALargeWindow_IsEnlarged_SoTextDoesNotShrinkWithTheMonitor()
    {
        AssertThat(UiSettings.AutoFitFactor(new Vector2I(1920, 1080)) > 1.2f).IsTrue();
        AssertThat(UiSettings.AutoFitFactor(new Vector2I(2560, 1440)) > 1.5f).IsTrue();
        AssertThat(UiSettings.AutoFitFactor(new Vector2I(3840, 2160)) > 2.4f).IsTrue();
    }

    [TestCase]
    public void TheLayouts_NeverLoseTheirDesignSize()
    {
        foreach (var window in Windows)
        {
            var factor = UiSettings.AutoFitFactor(window);
            AssertThat(window.X / factor >= 1152f && window.Y / factor >= 648f)
                .OverrideFailureMessage(
                    $"At {window.X}x{window.Y} the UI factor {factor:0.###} leaves a logical window of " +
                    $"{window.X / factor:0}x{window.Y / factor:0}, smaller than the 1152x648 the panels are tuned for.")
                .IsTrue();
        }
    }

    [TestCase]
    public void TheTownsPixels_StayWholeScreenPixels()
    {
        foreach (var window in Windows)
        {
            var factor = UiSettings.AutoFitFactor(window);
            var shrink = Town2D.ShrinkFor(window.X / factor);
            var screenPixelsPerWorldPixel = shrink * factor;
            AssertThat(Mathf.Abs(screenPixelsPerWorldPixel - Mathf.Round(screenPixelsPerWorldPixel)) < 0.01f)
                .OverrideFailureMessage(
                    $"At {window.X}x{window.Y}: UI factor {factor:0.###} times town shrink {shrink} draws one " +
                    $"world pixel as {screenPixelsPerWorldPixel:0.###} screen pixels. A fraction makes the pixel art shimmer.")
                .IsTrue();
        }
    }
}
