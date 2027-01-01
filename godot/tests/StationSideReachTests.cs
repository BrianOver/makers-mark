#if GDUNIT_TESTS
using System.Linq;
using GdUnit4;
using Godot;
using GodotClient.Town2d;
using static GdUnit4.Assertions;

namespace GodotClient.Tests;

/// <summary>
/// Real-click playtest, 2027-01-01: standing about 20px beside the forge's Material Shelf, E said
/// "Too far from the Material Shelf — move closer." <see cref="Building2D.Interact"/> is exactly the
/// sprite's width, so only a player in FRONT of a station overlapped it. <see
/// cref="Building2D.SideReach"/> lets a body standing beside one reach it too.
///
/// <para>These drive <see cref="WorldInput2D"/> with a plain <see cref="Node2D"/> stand-in for the
/// player: it has no collision body, so physics overlap can never fire and every target found here
/// came through the side-reach geometry alone. The station is the real forge shelf the playtest named,
/// mounted by a real <see cref="Town2D"/>. Nothing awaits a frame, so the town's SubViewport never
/// renders (the headless-hang note in <c>PlayerCanInteractTests</c>).</para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class StationSideReachTests
{
    private static (Town2D Town, Building2D Shelf, float Left, float Right, float Top, float Bottom) MountShelf()
    {
        var town = new Town2D { Name = "Town2D" };
        town.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(town);
        town.Build(new SimAdapter(seed: 2026));

        var shelf = town.FindInteriorRoom("forge").Stations.First(s => s.Key == "shelf");
        var shape = shelf.Interact.GetChild<CollisionShape2D>(0);
        var half = ((RectangleShape2D)shape.Shape).Size / 2f;
        var c = shape.GlobalPosition;
        return (town, shelf, c.X - half.X, c.X + half.X, c.Y - half.Y, c.Y + half.Y);
    }

    /// <summary>Feet position for a body whose nearest edge is <paramref name="gap"/> px right of the
    /// interact rect, standing level with the rect's lower part (where a player walks up to it).</summary>
    private static Vector2 FeetBesideRight(float right, float bottom, float gap) =>
        new(right + PlayerController2D.BodyRadius + gap, bottom - 4f);

    private static Building2D? TargetFor(Building2D station, Vector2 feet)
    {
        var player = new Node2D { Name = "StandInPlayer" };
        var input = new WorldInput2D { Name = "ReachProbe" };
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        try
        {
            root.AddChild(player);
            root.AddChild(input);
            player.GlobalPosition = feet;
            input.Configure(player, new[] { station });
            input._PhysicsProcess(0);
            return input.ActiveTarget;
        }
        finally
        {
            input.Free();
            player.Free();
        }
    }

    [TestCase]
    public void APlayerStandingBesideAStation_GetsItAsTheTarget()
    {
        var (town, shelf, _, right, _, bottom) = MountShelf();
        try
        {
            var feet = FeetBesideRight(right, bottom, gap: 12f);
            AssertThat(TargetFor(shelf, feet) == shelf)
                .OverrideFailureMessage(
                    $"A body 12px beside the Material Shelf (feet {feet}, interact rect right edge {right}) "
                    + "has no target, so E says \"Too far\" to a player standing right next to it.")
                .IsTrue();
        }
        finally { town.Free(); }
    }

    [TestCase]
    public void APlayerWellPastTheSideReach_GetsNoTarget()
    {
        var (town, shelf, _, right, _, bottom) = MountShelf();
        try
        {
            var feet = FeetBesideRight(right, bottom, gap: Building2D.SideReach + 8f);
            AssertThat(TargetFor(shelf, feet) is null)
                .OverrideFailureMessage(
                    $"A body {Building2D.SideReach + 8f}px beside the shelf still targets it — side reach is "
                    + "wider than SideReach says, and E would fire from across the room.")
                .IsTrue();
        }
        finally { town.Free(); }
    }

    /// <summary>Side reach is sideways only: a body above the station (behind it, on screen) gets
    /// nothing, so a neighbour's back wall never becomes a way in.</summary>
    [TestCase]
    public void APlayerAboveAStation_GetsNoTarget_SideReachIsSidewaysOnly()
    {
        var (town, shelf, left, right, top, _) = MountShelf();
        try
        {
            var feet = new Vector2((left + right) / 2f, top - 4f);
            AssertThat(TargetFor(shelf, feet) is null)
                .OverrideFailureMessage(
                    $"A body standing above the shelf (feet {feet}, rect top {top}) targets it — side reach "
                    + "leaked vertically.")
                .IsTrue();
        }
        finally { town.Free(); }
    }
}
#endif
