#if GDUNIT_TESTS
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotClient.Town2d;
using GodotClient.Ui;
using static GdUnit4.Assertions;
using static GodotClient.Tests.UiTestSupport;

namespace GodotClient.Tests;

/// <summary>
/// U1 (painted-interiors plan): the forge room's static geometry — built once at <see
/// cref="Town2D.Build"/> time, off-frame at its island offset (KTD-1), regardless of whether the
/// player has ever entered it. Property-only assertions everywhere except the one that needs a
/// physics step (walls blocking movement); that one disables SubViewport rendering FIRST, per the
/// documented gdUnit headless-hang hazard (standing constraint 4).
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class InteriorRoomTests
{
    /// <summary>The routable action strings <c>MainUi.OnInteriorHotspotActivated</c> actually
    /// knows how to open (the drawer ids <c>OpenPanel</c> accepts, plus the two code-built-modal
    /// special cases it checks first) — mirrors that method's own vocabulary so a station whose
    /// action falls outside it is caught HERE, at room-build time, rather than as a dead click a
    /// player discovers by pressing E and getting nothing (this repo's recurring failure class).</summary>
    private static readonly HashSet<string> KnownStationActions = new()
    {
        "Forge", "Shop", "Tavern", "Bounties", "Depths", "Legends",
        // U1 (world-and-interiors plan): "Watch" is the ONE new action string this unit adds —
        // the gatehouse's "overlook" station, routed to MainUi.OnInteriorHotspotActivated's own
        // Mirror.ShowMirror() case (same shape as Legends above).
        "Watch",
    };

    /// <summary>U3: the section keys <c>ForgePanel.FocusSection</c> actually knows how to
    /// scroll/flash — a station naming any other <c>Focus</c> is caught HERE (table-validation
    /// time), not discovered as "the shelf press opened the panel but never scrolled anywhere."</summary>
    private static readonly HashSet<string> KnownFocusValues = new() { "materials", "foundry", "craft" };

    private static Town2D Mount()
    {
        var town = new Town2D { Name = "Town2D" };
        town.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(town);
        town.Build(new GodotClient.SimAdapter(seed: 2026));
        return town;
    }

    // U1 (world-and-interiors plan): parameterized over all four rooms — proving the off-frame
    // property forge alone used to pin now covers market/tavern/minegate's own island offsets too.
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public void EveryRoom_ExistsAtTownBuildTime_OffTheTownCameraFrame(string venueKey)
    {
        var town = Mount();
        try
        {
            var room = town.FindInteriorRoom(venueKey);

            // KTD-1: the island must sit clear of the town's own camera limits (0..GridWidth*16),
            // so the two are never both in frame at once regardless of camera position.
            AssertThat(room.RoomRect.Position.X)
                .OverrideFailureMessage(
                    $"The '{venueKey}' room's island offset must clear the town's own width "
                    + $"({TownLayout2D.GridWidth * TownLayout2D.TileSize}px) — it is not off-frame.")
                .IsGreaterEqual(TownLayout2D.GridWidth * TownLayout2D.TileSize);
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// U1 (world-and-interiors plan, KTD-1): "distinct island offsets so no camera clamp can ever
    /// see two rooms" is a claim about every PAIR of rooms, not just each room versus the town —
    /// this is the one place that pairwise property is actually checked, rather than trusted from
    /// the four rooms' Y-offsets simply looking spaced out in <see cref="InteriorLayout2D"/>.
    /// </summary>
    [TestCase]
    public void EveryPairOfRooms_HasNonOverlappingIslandRects()
    {
        var town = Mount();
        try
        {
            var rects = InteriorLayout2D.Rooms.Keys.Select(k => (Key: k, Rect: town.FindInteriorRoom(k).RoomRect)).ToArray();

            for (var i = 0; i < rects.Length; i++)
            {
                for (var j = i + 1; j < rects.Length; j++)
                {
                    AssertThat(rects[i].Rect.Intersects(rects[j].Rect))
                        .OverrideFailureMessage(
                            $"Rooms '{rects[i].Key}' and '{rects[j].Key}' have overlapping island "
                            + "rects — a camera clamped to one could see the other. KTD-1 requires "
                            + "every room's island offset to clear every OTHER room's, not just the town's.")
                        .IsFalse();
                }
            }
        }
        finally { town.Free(); }
    }

    [TestCase]
    public void ForgeRoom_StationsSpawnFromTheTable_InDeclaredOrder()
    {
        var town = Mount();
        try
        {
            var spec = InteriorLayout2D.Rooms["forge"];
            var room = town.FindInteriorRoom("forge");

            var expectedIds = spec.Stations.Select(s => s.Id).ToArray();
            var actualIds = room.Stations.Select(s => s.Key).ToArray();

            AssertThat(actualIds)
                .OverrideFailureMessage(
                    "U1 pins these forge station ids, in this order (six blacksmith stations plus "
                    + "Bryn, U-T2-5), so U2 can author art against them in parallel.")
                .IsEqual(expectedIds);
        }
        finally { town.Free(); }
    }

    // U1 (world-and-interiors plan): parameterized over all four rooms — BuildExitZone is shared
    // code (InteriorRoom2D.Build runs it for every RoomSpec identically), so this proves it holds
    // for market/tavern/minegate's own rows too, not just the forge row it originally pinned.
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public void EveryRoom_ExitZonePresent_WithACollisionShape(string venueKey)
    {
        var town = Mount();
        try
        {
            var room = town.FindInteriorRoom(venueKey);

            AssertThat(room.ExitZone).IsNotNull();
            AssertThat(room.ExitZone.GetChildren().OfType<CollisionShape2D>().Any(s => s.Shape is not null))
                .OverrideFailureMessage($"The '{venueKey}' room's exit zone has no collision shape — walking onto the door tile could never trigger it.")
                .IsTrue();
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// Fixed post-review: U2 (a parallel unit) landed real committed art for all seven pinned ids
    /// before this PR merged, so none of <see cref="InteriorLayout2D"/>'s own ids are "missing"
    /// anymore — iterating the live room's stations no longer exercises the placeholder path at
    /// all (every corner pixel is real paint, not magenta). Forcing a deliberately bogus id through
    /// the SAME ladder (<see cref="TownAssets2D.ForStation"/>/<see cref="TownAssets2D.ForShell"/>)
    /// is what actually proves the loud-placeholder MECHANISM, independent of whether any
    /// particular id currently has art — it must keep failing loudly for as long as this game ships
    /// any unresolved id, real ones included.
    /// </summary>
    [TestCase]
    public void MissingStationAndShellArt_RendersLoudPlaceholders_NotSilentBoxes()
    {
        const string bogusStationId = "town2d-station-u1-test-does-not-exist";
        var stationImage = TownAssets2D.ForStation(bogusStationId).GetImage();
        AssertThat(stationImage.GetPixel(0, 0))
            .OverrideFailureMessage(
                $"TownAssets2D.ForStation('{bogusStationId}') did not render a loud "
                + "magenta-bordered placeholder for an unresolved id — corner pixel was not magenta.")
            .IsEqual(new Color(1f, 0f, 1f));

        const string bogusShellId = "town2d-forge-interior-shell-u1-test-does-not-exist";
        var shellImage = TownAssets2D.ForShell(bogusShellId, new Vector2(64, 64)).GetImage();
        AssertThat(shellImage.GetPixel(0, 0))
            .OverrideFailureMessage(
                $"TownAssets2D.ForShell('{bogusShellId}') did not render a loud magenta-bordered "
                + "placeholder for an unresolved id — corner pixel was not magenta.")
            .IsEqual(new Color(1f, 0f, 1f));
    }

    [TestCase]
    public void EveryStationAction_IsARecognizedMainUiRoute_NeverADeadClick()
    {
        foreach (var room in InteriorLayout2D.Rooms.Values)
        {
            foreach (var station in room.Stations)
            {
                if (station.Action is null)
                {
                    // U3: a null Action is only ever legitimate as HONEST FLAVOR (Bellows/Quench)
                    // — never a plain omission. Both lines are mandatory here, or pressing E is a
                    // silent dead click wearing a "this was deliberate" costume.
                    AssertThat(!string.IsNullOrWhiteSpace(station.HoverLine))
                        .OverrideFailureMessage(
                            $"station '{station.Id}' in room '{room.VenueKey}' has no Action (flavor-"
                            + "only) but no HoverLine either — WorldInput2D would fall back to "
                            + "promising 'E · {Label}' for a station with no verb. Never ship a dead click.")
                        .IsTrue();
                    AssertThat(!string.IsNullOrWhiteSpace(station.FlavorLine))
                        .OverrideFailureMessage(
                            $"station '{station.Id}' in room '{room.VenueKey}' has no Action (flavor-"
                            + "only) but no FlavorLine either — pressing E would silently do nothing. "
                            + "Never ship a dead click.")
                        .IsTrue();
                    continue;
                }

                AssertThat(KnownStationActions.Contains(station.Action))
                    .OverrideFailureMessage(
                        $"station '{station.Id}' in room '{room.VenueKey}' routes to action "
                        + $"'{station.Action}', which MainUi.OnInteriorHotspotActivated has no "
                        + "handler for — pressing this station would silently do nothing. Never "
                        + "ship a dead click.")
                    .IsTrue();

                if (station.Focus is not null)
                {
                    AssertThat(KnownFocusValues.Contains(station.Focus))
                        .OverrideFailureMessage(
                            $"station '{station.Id}' in room '{room.VenueKey}' names Focus "
                            + $"'{station.Focus}', which ForgePanel.FocusSection has no section for — "
                            + "the panel would open but never scroll anywhere.")
                        .IsTrue();
                }
            }
        }
    }

    // U12 (world-and-interiors plan, "stations you can read across the room"): a station's
    // Building2D.Tell must exist iff its InteriorLayout2D.StationSpec.Action is non-null (a real
    // verb) — the sight-level cue this unit adds on top of #349's dim-nametag/HoverLine
    // differentiation. Parameterized over all four rooms so a future room row inherits the
    // check for free, same as the dead-click guard above.
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public void EveryRoom_VerbStationsCarryTheTell_FlavorStationsDoNot(string venueKey)
    {
        var town = Mount();
        try
        {
            var spec = InteriorLayout2D.Rooms[venueKey];
            var room = town.FindInteriorRoom(venueKey);

            AssertThat(room.Stations.Count)
                .OverrideFailureMessage($"room '{venueKey}': built station count doesn't match its table — the loop below would silently compare the wrong pairs.")
                .IsEqual(spec.Stations.Length);

            for (var i = 0; i < spec.Stations.Length; i++)
            {
                var stationSpec = spec.Stations[i];
                var building = room.Stations[i];

                AssertThat(building.Key)
                    .OverrideFailureMessage($"room '{venueKey}' station index {i}: table/build order mismatch (expected '{stationSpec.Id}').")
                    .IsEqual(stationSpec.Id);

                if (stationSpec.Action is null)
                {
                    AssertThat(building.Tell)
                        .OverrideFailureMessage(
                            $"flavor station '{stationSpec.Id}' in room '{venueKey}' has a Tell — "
                            + "only a real verb (non-null Action) may carry the sight-level pulse; "
                            + "a flavor station reading as interactive from across the room is worse than the dead-click problem this unit fixes.")
                        .IsNull();
                }
                else
                {
                    AssertThat(building.Tell)
                        .OverrideFailureMessage(
                            $"verb station '{stationSpec.Id}' in room '{venueKey}' (Action='{stationSpec.Action}') "
                            + "has no Tell — it will not read as interactive from across the room before hover/click.")
                        .IsNotNull();
                }
            }
        }
        finally { town.Free(); }
    }

    // The town's own outdoor buildings (Forge/Shop/Tavern/Gate/Noticeboard exteriors) must render
    // byte-for-byte unchanged — Building2D.Configure's showTell flag defaults to false, and
    // Town2D.BuildBuildings' one Configure call site (the only outdoor call site) never passes it.
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    [TestCase("noticeboard")]
    public void OutdoorTownBuildings_NeverCarryATell(string key)
    {
        var town = Mount();
        try
        {
            var building = town.FindBuilding(key);

            AssertThat(building.Tell)
                .OverrideFailureMessage($"outdoor building '{key}' has a Tell node — U12's tell is opt-in for interior stations only; town buildings must be unaffected.")
                .IsNull();
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// The one physics test in this file: proves the perimeter wall actually blocks the player,
    /// rather than merely existing as an unenforced rect. Rendering is disabled BEFORE the first
    /// awaited frame (standing constraint 4) — pumping frames while any SubViewport renders is the
    /// documented gdUnit headless hang.
    ///
    /// <para><b>Fixed post-review:</b> the original version spawned the player at local X=8, which
    /// is INSIDE the left wall's own 0..16 (one tile) footprint, not beside it — the player started
    /// embedded in the wall's collision shape. <c>CharacterBody2D.MoveAndSlide</c> depenetrates an
    /// already-overlapping start position as part of its own recovery step, and for a body starting
    /// dead-center in a symmetric overlap that resolution direction is not something this test can
    /// rely on — combined with the "walk left" input, it reliably pushed the player OUT through the
    /// wall's outer face, which read as "the wall did not block them" for a reason that had nothing
    /// to do with whether the wall actually blocks a real approach. Spawning inside the walkable
    /// interior (tile (5,10), open floor in front of the station row: clear of every station and of the wall itself) and walking INTO the
    /// wall from there is the scenario that actually matters, and is what a real player does.</para>
    /// </summary>
    [TestCase]
    public async System.Threading.Tasks.Task ForgeRoom_PerimeterWalls_BlockThePlayer()
    {
        var town = Mount();
        try
        {
            town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;

            var room = town.FindInteriorRoom("forge");
            var start = room.RoomRect.Position + TownLayout2D.TileToWorld(new Vector2I(5, 10));
            town.Player.SpawnAt(start);
            town.Player.SetDirectInput(Vector2.Left); // walk toward the left wall from clear ground

            var tree = (SceneTree)Engine.GetMainLoop();
            for (var i = 0; i < 90; i++)
            {
                await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
            }

            var finalX = town.Player.GlobalPosition.X;

            // The wall assertion below is meaningless if the player never actually walked toward
            // it — this is the "movement itself works" precondition CameraFollowTests' own doc
            // insists on checking before trusting a downstream position assertion.
            AssertThat(finalX)
                .OverrideFailureMessage(
                    $"The player never walked left at all (at {finalX:0.##}, started at "
                    + $"{start.X:0.##}) — the wall assertion below cannot mean anything until "
                    + "movement itself works.")
                .IsLess(start.X - 20f);

            AssertThat(finalX)
                .OverrideFailureMessage(
                    $"The forge room's left wall did not block the player — they reached "
                    + $"{finalX:0.##}, past the wall's inner face at "
                    + $"{room.RoomRect.Position.X + TownLayout2D.TileSize:0.##}.")
                .IsGreaterEqual(room.RoomRect.Position.X + TownLayout2D.TileSize);
        }
        finally
        {
            town.Player.SetDirectInput(null);
            town.Free();
        }
    }

    /// <summary>
    /// Plan rule for rooms (issue #1011, Wave 3): a room fills the window instead of sitting as a
    /// small picture in a dark frame. <see cref="Town2D.InteriorShrinkFor"/> is the whole rule, so
    /// the ladder is pinned here at the two window sizes every screen change is reviewed at: the
    /// town area of a 1152x648 window (1152x578) and of a 1920x1080 one (1440x740 logical pixels
    /// once the UI has grown with the window).
    /// </summary>
    [TestCase(1152f, 578f, 384f, 224f, 3)] // forge
    [TestCase(1152f, 578f, 320f, 192f, 3)] // market
    [TestCase(1152f, 578f, 352f, 208f, 3)] // tavern
    [TestCase(1152f, 578f, 288f, 176f, 4)] // gatehouse
    [TestCase(1440f, 740f, 384f, 224f, 4)] // forge
    [TestCase(1440f, 740f, 320f, 192f, 4)] // market
    [TestCase(1440f, 740f, 352f, 208f, 4)] // tavern
    [TestCase(1440f, 740f, 288f, 176f, 5)] // gatehouse
    public void InteriorShrink_FillsTheView_AndOverflowsItOnlyALittle(
        float viewWidth, float viewHeight, float roomWidth, float roomHeight, int expected)
    {
        var shrink = Town2D.InteriorShrinkFor(new Vector2(viewWidth, viewHeight), new Vector2(roomWidth, roomHeight));

        AssertThat(shrink).IsEqual(expected);
        AssertThat(roomWidth * shrink)
            .OverrideFailureMessage("More than a tenth of the room's width is off screen at this shrink.")
            .IsLessEqual(viewWidth * 1.1f);
        AssertThat(roomHeight * shrink)
            .OverrideFailureMessage("More than a quarter of the room's height is off screen at this shrink.")
            .IsLessEqual(viewHeight * 1.25f);
        AssertThat(roomWidth * (shrink + 1) > viewWidth * 1.1f || roomHeight * (shrink + 1) > viewHeight * 1.25f)
            .OverrideFailureMessage("One more step would still fit: the room is smaller on screen than it needs to be.")
            .IsTrue();
        AssertThat(shrink)
            .OverrideFailureMessage("Walking indoors zoomed out: a room's shrink must never be below the town's.")
            .IsGreaterEqual(Town2D.ShrinkFor(viewWidth));
    }

    /// <summary>Seen in the running game, 2027-01-02: "Send them off" pressed from inside the shop
    /// showed nothing — the send-off plays at the Mine Gate and the day holds while a room is open.
    /// The press steps the player outside.</summary>
    [TestCase]
    public void PressingSendThemOff_FromInsideARoom_StepsThePlayerOutside()
    {
        var ui = MountMainUi();
        try
        {
            ui.Town.EnterInterior("market");
            AssertThat(ui.Town.InteriorActive).IsTrue();
            AssertThat(ui.Adapter.CurrentState.Phase).IsEqual(GameSim.Contracts.DayPhase.Morning);

            Press(ui, "AdvancePhase");

            AssertThat(ui.Adapter.CurrentState.Phase).IsNotEqual(GameSim.Contracts.DayPhase.Morning);
            AssertThat(ui.Town.InteriorActive)
                .OverrideFailureMessage("The heroes left for the mine and the smith is still standing in the shop, with the day on hold.")
                .IsFalse();
        }
        finally { Unmount(ui); }
    }

    /// <summary>The live half of the rule above: entering a room applies that room's shrink, and
    /// walking out restores the town's.</summary>
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public async Task EnteringARoom_AppliesItsShrink_AndLeavingRestoresTheTowns(string venueKey)
    {
        var town = Mount();
        try
        {
            town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            await SettleLayout(town);
            var townShrink = town.CanvasShrink;

            town.EnterInterior(venueKey);
            await SettleLayout(town);
            var expected = Town2D.InteriorShrinkFor(town.Size, town.FindInteriorRoom(venueKey).RoomRect.Size);
            AssertThat(town.CanvasShrink).IsEqual(expected);
            AssertThat(town.ViewportContainer.StretchShrink).IsEqual(expected);

            town.ExitInterior();
            await SettleLayout(town);
            AssertThat(town.CanvasShrink).IsEqual(townShrink);
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// Plan rule 7 (issue #1011): inside a room a station's nametag shows only when the player is
    /// near it. Standing at one station shows its name and hides the name of the station furthest
    /// away; walking out puts every town nametag back.
    /// </summary>
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public void InsideARoom_AStationsNametagShowsOnlyWhenThePlayerIsNear(string venueKey)
    {
        var town = Mount();
        try
        {
            town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            town.EnterInterior(venueKey);
            var stations = town.FindInteriorRoom(venueKey).Stations;

            var here = stations[0];
            var furthest = stations.OrderByDescending(s => s.GlobalPosition.DistanceTo(here.GlobalPosition)).First();
            AssertThat(furthest.GlobalPosition.DistanceTo(here.GlobalPosition))
                .OverrideFailureMessage($"'{venueKey}' has no two stations further apart than the reveal distance, so this test cannot tell near from far.")
                .IsGreater(WorldInput2D.LabelRevealDistance);

            town.Player.GlobalPosition = here.GlobalPosition;
            town.WorldInputNode.RefreshLabels();

            AssertThat(here.NameLabel.Visible)
                .OverrideFailureMessage($"'{venueKey}': standing at '{here.Key}', its own nametag is hidden.")
                .IsTrue();
            AssertThat(furthest.NameLabel.Visible)
                .OverrideFailureMessage($"'{venueKey}': standing at '{here.Key}', the nametag of '{furthest.Key}' across the room still shows.")
                .IsFalse();

            town.ExitInterior();
            foreach (var station in stations)
            {
                AssertThat(station.NameLabel.Visible)
                    .OverrideFailureMessage($"'{venueKey}': '{station.Key}' was left hidden after the player walked out.")
                    .IsTrue();
            }

            AssertThat(town.FindBuilding("forge").NameLabel.Visible)
                .OverrideFailureMessage("A town building's nametag is hidden after leaving a room: the near-only rule leaked into the town.")
                .IsTrue();
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// P2-SCREEN-21 negative control: <see cref="Town2D.OpenDrawerWidthPx"/> defaults to 0, and
    /// <see cref="Town2D.ApplyDrawerBiasedRoomClamp"/> must no-op at 0 — every room's clamp stays
    /// exactly at its own true right edge, byte-identical to before this unit, when nothing covers
    /// the screen. Parameterized over every room (not just "forge") the same way the island-offset
    /// checks above are.
    /// </summary>
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public async Task NoDrawerOpen_TheRoomClampStaysAtTheRoomsTrueRightEdge(string venueKey)
    {
        var town = Mount();
        try
        {
            town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            town.EnterInterior(venueKey);
            await SettleLayout(town); // let FollowPlayer run at least once with no drawer open

            var trueRight = town.FindInteriorRoom(venueKey).RoomRect.End.X;
            AssertThat((float)town.Cam.LimitRight)
                .OverrideFailureMessage(
                    $"'{venueKey}': with no drawer open, LimitRight drifted from the room's true "
                    + $"right edge ({trueRight}) to {town.Cam.LimitRight} — the drawer bias must be "
                    + "a no-op at OpenDrawerWidthPx == 0.")
                .IsEqual(trueRight);
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// P2-SCREEN-21 (post-fix): the clamp bias never touches <see cref="Camera2D.LimitLeft"/>,
    /// never drops <see cref="Camera2D.LimitRight"/> below the room's own right edge (closing the
    /// bug this unit actually shipped with: shrinking it, capped at that same edge, could never
    /// have worked — bias 0 was already the best case, and it still failed), and never grows it
    /// unboundedly for an adversarial width either: past the room's true edge it is capped at
    /// widening the clamp to exactly <see cref="Town2D.TargetVisibleWorldWidth"/>, the minimum
    /// needed to flip Camera2D's own dominant-side check from right to left (<see
    /// cref="Town2D.ApplyDrawerBiasedRoomClamp"/>'s own doc) — checked against <see
    /// cref="DrawerHost.DrawerWidth"/> (what actually ships) AND an adversarially oversized width,
    /// so a future wider drawer (or a narrower room) cannot silently invert the rect or blow the
    /// clamp out arbitrarily far. Parameterized over every room.
    /// </summary>
    [TestCase("forge")]
    [TestCase("market")]
    [TestCase("tavern")]
    [TestCase("minegate")]
    public async Task DrawerBias_NeverPullsTheClampPastTheRoomsOwnBounds(string venueKey)
    {
        var town = Mount();
        try
        {
            town.WorldViewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled;
            town.EnterInterior(venueKey);
            var room = town.FindInteriorRoom(venueKey);

            foreach (var drawerWidthPx in new[] { DrawerHost.DrawerWidth, 4000f })
            {
                town.OpenDrawerWidthPx = drawerWidthPx;
                await SettleLayout(town);

                AssertThat((float)town.Cam.LimitLeft)
                    .OverrideFailureMessage(
                        $"'{venueKey}' at drawer width {drawerWidthPx}: LimitLeft "
                        + $"({town.Cam.LimitLeft}) fell outside the room's own left edge "
                        + $"({room.RoomRect.Position.X}).")
                    .IsEqual(room.RoomRect.Position.X); // this unit never touches LimitLeft

                AssertThat((float)town.Cam.LimitRight)
                    .OverrideFailureMessage(
                        $"'{venueKey}' at drawer width {drawerWidthPx}: LimitRight "
                        + $"({town.Cam.LimitRight}) fell below the room's own right edge "
                        + $"({room.RoomRect.End.X}) — an open drawer must never SHRINK the clamp; "
                        + "that only ever pins the view further right, deeper under the drawer.")
                    .IsGreaterEqual(room.RoomRect.End.X);

                AssertThat((float)town.Cam.LimitRight)
                    .OverrideFailureMessage(
                        $"'{venueKey}' at drawer width {drawerWidthPx}: LimitRight "
                        + $"({town.Cam.LimitRight}) widened the clamp by more than "
                        + $"{Town2D.TargetVisibleWorldWidth}px past the room's own right edge "
                        + $"({room.RoomRect.End.X}) — an adversarial drawer width must not blow "
                        + "the clamp out arbitrarily far.")
                    .IsLessEqual(room.RoomRect.End.X + Town2D.TargetVisibleWorldWidth);

                AssertThat((float)town.Cam.LimitRight)
                    .OverrideFailureMessage(
                        $"'{venueKey}' at drawer width {drawerWidthPx}: LimitRight "
                        + $"({town.Cam.LimitRight}) fell below LimitLeft ({town.Cam.LimitLeft}) — "
                        + "a degenerate (inverted) clamp rect.")
                    .IsGreaterEqual(town.Cam.LimitLeft);
            }
        }
        finally { town.Free(); }
    }

    /// <summary>
    /// P2-SCREEN-21's own bug: with a drawer open, the player (spawned at every room's horizontal
    /// centre — every <c>RoomSpec.DoorTile</c> is centred) rendered UNDER it, because the room is
    /// narrower than the viewport and Camera2D's own Limit clamp pins the view flush against
    /// <c>LimitRight</c> regardless of player position (see <see
    /// cref="Town2D.ApplyDrawerBiasedRoomClamp"/>'s own doc). Phrased against <see
    /// cref="DrawerHost.RegisteredIds"/> generically — any panel that actually opens this campaign
    /// day — rather than hardcoding "Forge", since every registered panel shares the exact same
    /// <see cref="DrawerHost.DrawerWidth"/> and the property being proven does not depend on which
    /// one is showing.
    /// </summary>
    [TestCase]
    public async Task DrawerOpen_PlayerRendersInsideTheUncoveredRegion_ForAnyRegisteredPanel()
    {
        var ui = MountMainUi();
        try
        {
            ui.Town.EnterInterior("forge");
            await SettleLayout(ui.Town);

            var checkedAnyPanel = false;
            foreach (var id in ui.Drawer.RegisteredIds)
            {
                ui.OpenPanel(id);
                if (ui.Drawer.CurrentPanelId != id)
                {
                    continue; // gated this campaign day (Demand/HeroCards/Progress) — nothing to check
                }

                var uncoveredRight = ui.Town.ViewportScreenRect.Position.X
                    + ui.Town.ViewportScreenRect.Size.X - DrawerHost.DrawerWidth;

                // Waits on the actual property this test exists to prove — not a specific
                // mechanism's own intermediate state (Town2D.ApplyDrawerBiasedRoomClamp fixed this
                // by WIDENING Cam.LimitRight past the room's true edge, not shrinking it — see its
                // own doc — so a LimitRight-direction proxy here would be re-coupled to whichever
                // implementation happens to ship today).
                await SettleUntil(
                    ui.Town,
                    () => ui.Town.WorldToScreen(ui.Town.Player.GlobalPosition).X < uncoveredRight,
                    frameBudget: 5,
                    $"the player to render inside the uncovered region for the open '{id}' drawer");

                var playerScreenX = ui.Town.WorldToScreen(ui.Town.Player.GlobalPosition).X;

                AssertThat(playerScreenX)
                    .OverrideFailureMessage(
                        $"With the '{id}' drawer open the player rendered at screen x="
                        + $"{playerScreenX:0.#}, at or past the drawer's own left edge "
                        + $"({uncoveredRight:0.#}) — the player is standing under the open panel.")
                    .IsLess(uncoveredRight);

                checkedAnyPanel = true;
                ui.OpenPanel("Town");
                await SettleLayout(ui.Town);
            }

            AssertThat(checkedAnyPanel)
                .OverrideFailureMessage(
                    "Every registered drawer panel was gated this campaign day — the property this "
                    + "test exists to check was never actually exercised.")
                .IsTrue();
        }
        finally
        {
            Unmount(ui);
        }
    }
}
#endif
