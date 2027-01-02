using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using GameSim.Professions;
using Godot;

namespace GodotClient.Town2d;

/// <summary>
/// U7 (world-and-interiors plan, docs/plans/2026-08-02-004, KTD-3): the ONE place a profession id
/// becomes the shared workshop's player-facing vocabulary — mirrors <see cref="Ui.PhaseVocab"/>'s
/// idiom exactly. The sim's profession ids (<see cref="ProfessionRegistry"/>) never change; only
/// the rendered nametag/signboard/station-noun and the room's own station dressing resolve here.
///
/// <para><b>KTD-3: one shared workshop shell, never four buildings.</b> The venue key stays
/// <c>"forge"</c> everywhere — <c>MainUi</c> routing, quick-travel, the tutorial's
/// <c>StepBuilding</c>, and every pre-existing test all keep working unchanged. Only the
/// PRESENTATION (this table) swaps by profession. A player holding two professions at once
/// (<c>ProfessionHandlers.MaxSelected</c> = 2) sees BOTH station sets inside the one room — the
/// PRIMARY profession (first selected) supplies the nametag/signboard/station-noun; every
/// SELECTED profession's stations still appear regardless of primary/secondary (see
/// <see cref="InteriorLayout2D.WorkshopRoomFor"/>).</para>
///
/// <para><b>Every profession's stations stand on the back row of the floor (row 8)</b>, the row
/// the painted room draws where the wall meets the floor, left to right roughly in the order they
/// are used. They used to sit on rows of their own (alchemy on 2 and 3, which the room draws as the
/// back wall), so a single non-blacksmith workshop had its furniture floating on the wall. Two
/// selected professions would now share the row, so <see cref="InteriorLayout2D.WorkshopRoomFor"/>
/// moves the SECOND profession's stations to the front row; <c>WorkshopVocabTests</c> pins that no
/// pair ever shares a tile.</para>
/// </summary>
public static class WorkshopVocab
{
    /// <summary>One profession's contribution to the shared workshop shell.
    ///
    /// <para>U2 (tutorial-revamp plan, §11.13): <see cref="MaterialsStationId"/>/<see
    /// cref="CraftStationId"/> are the tutorial's own pointer targets — the lookup-key twins of
    /// <see cref="StationNoun"/> (display text; ids and nouns can differ, e.g. tanning's "scrape
    /// frame" noun vs "scrape-frame" id, engineering's "workbench" noun vs "bench" id). Named
    /// explicitly per profession rather than inferred from <see
    /// cref="InteriorLayout2D.StationSpec.Focus"/>, because before U-T1 blacksmith carried TWO
    /// Focus:"materials" stations (furnace, shelf) with no data-only way to prefer the
    /// shopping-flavored one — the furnace now has its own "foundry" Focus, but this field stays
    /// explicit rather than inferred so a future profession sharing a Focus across two stations
    /// never needs a new inference rule.</para></summary>
    public readonly record struct Vocab(
        string Nametag,
        string StationNoun,
        string SignboardSpriteId,
        string MaterialsStationId,
        string CraftStationId,
        IReadOnlyList<InteriorLayout2D.StationSpec> Stations);

    /// <summary>Fallback profession when the caller has none selected yet (defensive only — every
    /// real campaign always has at least one, per <c>ProfessionHandlers</c>).</summary>
    public const string DefaultProfessionId = ProfessionRegistry.BlacksmithId;

    public static readonly ImmutableSortedDictionary<string, Vocab> ByProfession = BuildTable();

    /// <summary>The workshop's nametag for the given profession — <c>orderedProfessions[0]</c> (the
    /// primary — see <see cref="Town2d.Town2D"/>'s own doc for how that ordering survives the sim's
    /// unordered <c>ImmutableSortedSet</c> state) names the building. Empty input falls back to
    /// <see cref="DefaultProfessionId"/> (defensive only).</summary>
    public static string NametagFor(IReadOnlyList<string> orderedProfessions) =>
        Resolve(orderedProfessions).Nametag;

    /// <summary>The tutorial's craft-station noun ("at the anvil" / "at the cauldron" / ...) for the
    /// primary profession.</summary>
    public static string StationNounFor(IReadOnlyList<string> orderedProfessions) =>
        Resolve(orderedProfessions).StationNoun;

    /// <summary>The exterior signboard overlay sprite id (<c>town2d-sign-{professionId}</c>,
    /// pinned for U8) for the primary profession.</summary>
    public static string SignboardSpriteIdFor(IReadOnlyList<string> orderedProfessions) =>
        Resolve(orderedProfessions).SignboardSpriteId;

    /// <summary>U2 (tutorial-revamp plan): the primary profession's own materials-station id — see
    /// <see cref="Vocab"/>'s own doc for why this is a distinct field from <see
    /// cref="StationNounFor"/> rather than derived from it.</summary>
    public static string MaterialsStationIdFor(IReadOnlyList<string> orderedProfessions) =>
        Resolve(orderedProfessions).MaterialsStationId;

    /// <summary>U2 (tutorial-revamp plan): the primary profession's own crafting-station id.</summary>
    public static string CraftStationIdFor(IReadOnlyList<string> orderedProfessions) =>
        Resolve(orderedProfessions).CraftStationId;

    /// <summary>Every station the given profession contributes to the shared shell — the UNION
    /// across every selected profession is what <see cref="InteriorLayout2D.WorkshopRoomFor"/>
    /// builds the room from. Unknown/unregistered ids contribute nothing (defensive only).</summary>
    public static IReadOnlyList<InteriorLayout2D.StationSpec> StationsFor(string professionId) =>
        ByProfession.TryGetValue(professionId, out var vocab) ? vocab.Stations : System.Array.Empty<InteriorLayout2D.StationSpec>();

    private static Vocab Resolve(IReadOnlyList<string> orderedProfessions)
    {
        var primary = orderedProfessions.Count > 0 ? orderedProfessions[0] : DefaultProfessionId;
        return ByProfession.TryGetValue(primary, out var vocab) ? vocab : ByProfession[DefaultProfessionId];
    }

    private static ImmutableSortedDictionary<string, Vocab> BuildTable() => new Dictionary<string, Vocab>
    {
        // Byte-identical to the pre-U7 "forge" row (InteriorLayout2D's zero-regression pin): same
        // ids, labels, sprite ids, tiles, and actions/focus as the historical hardcoded six.
        [ProfessionRegistry.BlacksmithId] = new Vocab(
            "Forge", "anvil", "town2d-sign-blacksmith", MaterialsStationId: "shelf", CraftStationId: "anvil",
            new[]
            {
                // U5 (verify-by-playing plan, KTD-D): the reported collision — anvil/furnace both
                // named ("Forge","craft") with nothing else to tell them apart. Own Verb/Copy fixes
                // it without a new ForgePanel section (there are only "materials"/"craft" to land
                // on). CombinesWith wires the owner's "anvil + bellows work together" pairing (R5) —
                // U7 builds the real paired minigame; this unit is the data link plus the shared
                // route the reflective guard is told to allow for a MUTUAL pair only.
                new InteriorLayout2D.StationSpec("anvil", "Anvil", "town2d-station-anvil", new Vector2I(13, 8), "Forge", Focus: "craft",
                    Verb: "Shape", Copy: "You set the glowing bar on the anvil, ready to shape it.", CombinesWith: "bellows"),
                // U-T1 (register #147): the furnace used to share the shelf's "materials" Focus,
                // so stoking it opened the ore vendor — the furnace's own business (coal, flux,
                // the forge-tier upgrade) is the Foundry, ForgePanel's own third section.
                new InteriorLayout2D.StationSpec("furnace", "Furnace", "town2d-station-furnace", new Vector2I(7, 8), "Forge", Focus: "foundry",
                    Verb: "Stoke", Copy: "You stoke the furnace, driving the coals hot for the next heat."),
                // U5: bellows is no longer honest-flavor — it is one half of the anvil's combined
                // act (R5), so it now shares the anvil's own route on purpose (CombinesWith, above
                // and below, is checked MUTUAL by the reflective guard). HoverLine/FlavorLine are
                // flavor-only and are dropped now that Action is real.
                new InteriorLayout2D.StationSpec("bellows", "Bellows", "town2d-station-bellows", new Vector2I(10, 8), "Forge", Focus: "craft",
                    Verb: "Shape", Copy: "You work the bellows, feeding the anvil's heat while you shape.", CombinesWith: "anvil"),
                new InteriorLayout2D.StationSpec("quench", "Quench Trough", "town2d-station-quench", new Vector2I(16, 8), Action: null,
                    HoverLine: "Quench trough — the plunge that finishes what the anvil starts",
                    FlavorLine: "The water sits ready for the plunge. This is the craft's second act — start at the anvil and the quench takes its turn."),
                new InteriorLayout2D.StationSpec("shelf", "Material Shelf", "town2d-station-shelf", new Vector2I(3, 8), "Forge", Focus: "materials",
                    Verb: "Browse", Copy: "You browse the material shelf."),
                new InteriorLayout2D.StationSpec("rack", "Finished Goods", "town2d-station-rack", new Vector2I(20, 8), "Shop",
                    Verb: "Sell Goods", Copy: "You look over the finished-goods rack, ready to sell."),
            }),

        [AlchemyProfession.Id] = new Vocab(
            "Apothecary", "cauldron", "town2d-sign-alchemy", MaterialsStationId: "reagent-shelf", CraftStationId: "cauldron",
            new[]
            {
                // U5 (verify-by-playing plan, KTD-D): the reported collision — cauldron/still both
                // named ("Forge","craft"). Own Verb/Copy differentiates the click; Verbs are also
                // kept globally distinct from every other profession's own set, since up to two
                // professions can be selected at once and their stations union into one room.
                new InteriorLayout2D.StationSpec("cauldron", "Cauldron", "town2d-station-alch-cauldron", new Vector2I(8, 8), "Forge", Focus: "craft",
                    Verb: "Brew", Copy: "You lean over the cauldron, ready to brew."),
                new InteriorLayout2D.StationSpec("still", "Still", "town2d-station-alch-still", new Vector2I(12, 8), "Forge", Focus: "craft",
                    Verb: "Distill", Copy: "You tend the still, coaxing out the essence."),
                new InteriorLayout2D.StationSpec("reagent-shelf", "Reagent Shelf", "town2d-station-alch-shelf", new Vector2I(4, 8), "Forge", Focus: "materials",
                    Verb: "Browse Reagents", Copy: "You browse the reagent shelf."),
                new InteriorLayout2D.StationSpec("potion-rack", "Potion Rack", "town2d-station-alch-rack", new Vector2I(16, 8), "Shop",
                    Verb: "Sell Potions", Copy: "You look over the potion rack, ready to sell."),
                new InteriorLayout2D.StationSpec("herb-bundles", "Herb Bundles", "town2d-station-alch-herbs", new Vector2I(20, 8), Action: null,
                    HoverLine: "Drying herb bundles — the still does the real work",
                    FlavorLine: "Dried herbs, ready for the still. Nothing to craft directly from the bundle."),
            }),

        [EngineeringProfession.Id] = new Vocab(
            "Workbench Hall", "workbench", "town2d-sign-engineering", MaterialsStationId: "gear-rack", CraftStationId: "bench",
            new[]
            {
                new InteriorLayout2D.StationSpec("bench", "Workbench", "town2d-station-eng-bench", new Vector2I(9, 8), "Forge", Focus: "craft",
                    Verb: "Tinker", Copy: "You settle at the workbench, tools in hand."),
                new InteriorLayout2D.StationSpec("gear-rack", "Gear Rack", "town2d-station-eng-gears", new Vector2I(4, 8), "Forge", Focus: "materials",
                    Verb: "Browse Gears", Copy: "You browse the gear rack."),
                new InteriorLayout2D.StationSpec("parts-crate", "Parts Crate", "town2d-station-eng-crate", new Vector2I(19, 8), "Shop",
                    Verb: "Sell Parts", Copy: "You dig through the parts crate, ready to sell."),
                new InteriorLayout2D.StationSpec("flywheel", "Flywheel", "town2d-station-eng-flywheel", new Vector2I(14, 8), Action: null,
                    HoverLine: "An idle flywheel — a curiosity, nothing to work here",
                    FlavorLine: "The flywheel spins down slowly. Nothing to craft from it directly."),
            }),

        [TanningProfession.Id] = new Vocab(
            "Tannery", "scrape frame", "town2d-sign-tanning", MaterialsStationId: "hide-rack", CraftStationId: "scrape-frame",
            new[]
            {
                new InteriorLayout2D.StationSpec("scrape-frame", "Scrape Frame", "town2d-station-tan-frame", new Vector2I(9, 8), "Forge", Focus: "craft",
                    Verb: "Scrape", Copy: "You bend over the scrape frame, hide in hand."),
                new InteriorLayout2D.StationSpec("hide-rack", "Hide Rack", "town2d-station-tan-hides", new Vector2I(4, 8), "Forge", Focus: "materials",
                    Verb: "Browse Hides", Copy: "You browse the hide rack."),
                new InteriorLayout2D.StationSpec("goods-rack", "Goods Rack", "town2d-station-tan-rack", new Vector2I(19, 8), "Shop",
                    Verb: "Sell Leatherwork", Copy: "You look over the tannery's goods rack, ready to sell."),
                new InteriorLayout2D.StationSpec("vats", "Tanning Vats", "town2d-station-tan-vats", new Vector2I(14, 8), Action: null,
                    HoverLine: "Tanning vats — the scrape frame does the real work",
                    FlavorLine: "The vats reek of tannin. Nothing to craft directly from a vat."),
            }),
    }.ToImmutableSortedDictionary(System.StringComparer.Ordinal);
}
