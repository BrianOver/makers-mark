#if GDUNIT_TESTS
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Contracts;
using GameSim.Kernel;
using GdUnit4;
using Godot;
using GodotClient.Tools;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// Playtest finding: the Shop spoke in sim keys. Stocking a buckler printed
/// "queued: stock I1 — priced at 8g — suggested", and the shelf rows read "I1 Buckler [Poor]".
/// "I1" is an <see cref="ItemId"/>'s debug form and "queued" is the kernel's word, not the
/// player's (SimPanel.Confirm already bans it for the same reason). These pin the plain wording.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ShopFeedbackPlainWordsTests
{
    private static readonly ItemId DaggerId = new(9801);
    private const string DaggerName = "Test Dagger";

    [TestCase]
    public void ShopFeedback_NamesTheItem_NeverItsIdOrTheKernelsWords()
    {
        var ui = MountMainUi(new SimAdapter(WorldWithUnshelvedDagger()));
        try
        {
            var feedback = Find<Label>(ui.Shop, "ShopFeedback");
            // Each press must write its OWN line: the verb it names is the proof the feedback
            // changed, so a press that left the previous line standing fails here.
            var lines = new List<(string Line, string Verb)>();

            ui.Shop.PlaceOnShelf(DaggerId.Value, 8);
            lines.Add((feedback.Text, "Shelved"));
            ui.Shop.Reprice(DaggerId.Value, 9);
            lines.Add((feedback.Text, "Repriced"));
            ui.Shop.Earmark(DaggerId.Value, null);
            lines.Add((feedback.Text, "back on open sale"));
            ui.Shop.RemoveFromShelf(DaggerId.Value);
            lines.Add((feedback.Text, "off the shelf"));

            foreach (var (line, verb) in lines)
            {
                AssertThat(line)
                    .OverrideFailureMessage($"Expected this press's own wording ('{verb}'), got '{line}'.")
                    .Contains(verb);
                AssertThat(line)
                    .OverrideFailureMessage($"Shop feedback does not name the item: '{line}'.")
                    .Contains(DaggerName);
                AssertThat(line)
                    .OverrideFailureMessage($"Shop feedback shows the internal item id: '{line}'.")
                    .NotContains(DaggerId.ToString());
                AssertThat(line.ToLowerInvariant())
                    .OverrideFailureMessage($"Shop feedback uses the kernel's word 'queued': '{line}'.")
                    .NotContains("queued");
            }
        }
        finally
        {
            Unmount(ui);
        }
    }

    [TestCase]
    public void ShopRows_ShowTheItemName_WithoutItsId()
    {
        var ui = MountMainUi(new SimAdapter(WorldWithUnshelvedDagger()));
        try
        {
            ui.Shop.Refresh();
            var texts = AllText(ui.Shop).Where(t => t.Contains(DaggerName)).ToList();

            AssertThat(texts.Count > 0)
                .OverrideFailureMessage("Setup check: no Shop row names the unshelved dagger at all.")
                .IsTrue();
            foreach (var text in texts)
            {
                AssertThat(text)
                    .OverrideFailureMessage($"A Shop row shows the internal item id: '{text}'.")
                    .NotContains(DaggerId.ToString());
            }
        }
        finally
        {
            Unmount(ui);
        }
    }

    private static IEnumerable<string> AllText(Node node)
    {
        if (node is Label label)
        {
            yield return label.Text;
        }
        else if (node is Button button)
        {
            yield return button.Text;
        }

        foreach (var child in node.GetChildren())
        {
            foreach (var text in AllText(child))
            {
                yield return text;
            }
        }
    }

    private static GameState WorldWithUnshelvedDagger()
    {
        var baseState = GameFactory.NewGame(98001);
        var item = new Item(
            DaggerId, "test-recipe", DaggerName, ItemSlot.Weapon, QualityGrade.Common,
            new ItemStats(Attack: 3, Defense: 0, Weight: 1), new MakersMark("You", 1),
            ImmutableList<ItemHistoryEntry>.Empty);

        return baseState with
        {
            Items = ImmutableSortedDictionary<int, Item>.Empty.Add(DaggerId.Value, item),
        };
    }
}
#endif
