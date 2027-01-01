#if GDUNIT_TESTS
using GdUnit4;
using GodotClient.Panels;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// Register #159: "Evening ledger sucks - needs expanded to be actually readable (its tiny)." The
/// modal itself was made full-size, but every card inside it kept a fixed 300px column, so a night
/// with one return showed one narrow strip in a window two-thirds empty. The column now widens
/// when there are only one or two returns to show.
/// </summary>
[TestSuite]
public class LedgerCardWidthTests
{
    [TestCase]
    public void OneReturn_GetsMostOfTheCard_NotAThreeHundredPixelStrip()
    {
        AssertThat(LedgerModal.ColumnWidthFor(1) >= 600f)
            .OverrideFailureMessage($"A single return's column is {LedgerModal.ColumnWidthFor(1)}px — back to a narrow strip in an empty modal.")
            .IsTrue();
    }

    /// <summary>Two must still sit side by side at the design floor: 1152px less the modal's margins
    /// leaves roughly 1000px for the grid.</summary>
    [TestCase]
    public void TwoReturns_AreWiderThanThree_AndStillFitSideBySide()
    {
        var pair = LedgerModal.ColumnWidthFor(2);
        AssertThat(pair > LedgerModal.ColumnWidthFor(3)).IsTrue();
        AssertThat(pair * 2f <= 1000f)
            .OverrideFailureMessage($"Two {pair}px columns no longer fit side by side at the 1152px floor window.")
            .IsTrue();
    }

    /// <summary>Three or more keep the compact column, so six same-night returns still wrap to two
    /// short rows instead of one long scroll.</summary>
    [TestCase]
    public void ThreeOrMoreReturns_KeepTheCompactColumn()
    {
        AssertThat(LedgerModal.ColumnWidthFor(3)).IsEqual(300f);
        AssertThat(LedgerModal.ColumnWidthFor(6)).IsEqual(300f);
        AssertThat(LedgerModal.ColumnWidthFor(3) * 3f <= 1000f).IsTrue();
    }
}
#endif
