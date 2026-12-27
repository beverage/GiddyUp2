using System.Collections;
using DevTools;
using DevTools.Testing;
using GiddyUp;
using GiddyUpCore.Tests.Utils;
using GiddyUpRideAndRoll;
using RimWorld;
using Verse;
using Verse.AI;
using static GiddyUp.ExtendedPawnData;
using static GiddyUp.MountUtility;

namespace GiddyUpCore.Tests;

[TestFixture(TestType.Playing)]
public class ModuleRideAndRoll : RiderAndMountTest
{
    protected override Faction FactionOfPawns => Faction.OfPlayer;

    [Test]
    public void RidePermissionByColumn()
    {
        var colonists = new PawnColumnWorker_Mountable_Colonists();
        var slaves = new PawnColumnWorker_Mountable_Slaves();
        var allowedToRide = new PawnColumnWorker_AllowedToRide();

        // All checkboxes
        Expect.IsTrue(colonists.HasCheckbox(_mount));
        Expect.IsTrue(slaves.HasCheckbox(_mount));
        Expect.IsFalse(colonists.HasCheckbox(_rider));
        Expect.IsFalse(slaves.HasCheckbox(_rider));

        // Anyone -> Slaves
        _mountData.automount = Automount.Anyone;
        colonists.SetValue(_mount, false, null!);
        Expect.AreEqual(Automount.Slaves, _mountData.automount);

        // Slaves -> False
        slaves.SetValue(_mount, false, null!);
        Expect.AreEqual(Automount.False, _mountData.automount);

        // False -> Colonists
        colonists.SetValue(_mount, true, null!);
        Expect.AreEqual(Automount.Colonists, _mountData.automount);

        // Colonists -> Anyone
        slaves.SetValue(_mount, true, null!);
        Expect.AreEqual(Automount.Anyone, _mountData.automount);

        // Pawn
        Expect.IsTrue(allowedToRide.HasCheckbox(_rider));
        allowedToRide.SetValue(_rider, false, null!);
        Expect.IsFalse(_rider.CanRide());
        allowedToRide.SetValue(_rider, true, null!);
        Expect.IsTrue(_rider.CanRide());
        allowedToRide.SetValue(_rider, true, null!);
        Expect.IsTrue(_rider.CanRide(), "Setting an enabled checkbox twice must leave it enabled");
    }

    [Test]
    public void Areas()
    {
        var map = Find.CurrentMap;
        var cell = map.Center;
        var dropExpand = new TestableDropExpand();
        var dropClear = new TestableDropClear();
        var noMountExpand = new TestableNoMountExpand();
        var noMountClear = new TestableNoMountClear();

        try
        {
            // Init
            dropExpand.SelectArea();
            dropClear.SelectArea();
            noMountExpand.SelectArea();
            noMountClear.SelectArea();

            // Drop - Designate Cell
            Expect.IsTrue(dropExpand.CanDesignateCell(cell));
            dropExpand.DesignateSingleCell(cell);
            Expect.IsFalse(dropExpand.CanDesignateCell(cell));
            Expect.IsTrue(dropClear.CanDesignateCell(cell));

            map.GetGUAreas(out var noMountArea, out var dropArea);
            Expect.IsNotNull(dropArea);
            Expect.IsTrue(dropArea![cell]);

            // Drop - Clear cell
            dropClear.DesignateSingleCell(cell);
            Expect.IsFalse(dropArea[cell]);

            // No Mount - Designate Cell
            Expect.IsTrue(noMountExpand.CanDesignateCell(cell));
            noMountExpand.DesignateSingleCell(cell);
            Expect.IsTrue(noMountClear.CanDesignateCell(cell));

            map.GetGUAreas(out noMountArea, out _);
            Expect.IsNotNull(noMountArea);
            Expect.IsTrue(noMountArea![cell]);
            Expect.IsFalse(cell.CanRideAt(noMountArea));

            // No Mount - Clear Cell
            noMountClear.DesignateSingleCell(cell);
            Expect.IsTrue(cell.CanRideAt(noMountArea));
            Expect.AreEqual(DrawStyleCategoryDefOf.FilledRectangle, dropClear.DrawStyleCategory);
            Expect.AreEqual(DrawStyleCategoryDefOf.FilledRectangle, noMountClear.DrawStyleCategory);
            Expect.IsTrue(dropClear.DragDrawMeasurements);
            Expect.IsTrue(noMountClear.DragDrawMeasurements);
        }
        finally
        {
            ClearArea(map, ResourceBank.AreaDropMount);
            ClearArea(map, ResourceBank.AreaNoMount);
        }
    }

    [Test]
    public void FindClosestDismountSpot()
    {
        using var hitchDistance = new ScopedRollback<int>(ref ModSettings_GiddyUp.autoHitchDistance);
        var map = Find.CurrentMap;
        var destination = map.Center + new IntVec3(8, 0, 0);
        var closestSpot = map.Center + new IntVec3(6, 0, 0);
        var fartherSpot = map.Center + new IntVec3(-6, 0, 0);
        var area = GetOrCreateArea(map, ResourceBank.AreaDropMount);
        area[closestSpot] = true;
        area[fartherSpot] = true;
        ModSettings_GiddyUp.autoHitchDistance = 100;

        try
        {
            var found = _rider.FindPlaceToDismount(area, null, destination, out var location, _mount, out var type);

            Expect.IsTrue(found);
            Expect.AreEqual(DismountLocationType.Spot, type);
            Expect.AreEqual(closestSpot, location);
        }
        finally
        {
            ClearArea(map, ResourceBank.AreaDropMount);
        }
    }

    [Test]
    public void AutohitchPrefersOpenAir()
    {
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        var door = new IntVec3(rect.minX, 0, center.z);
        using var room = new TestRoom(map, rect, door);

        // Inside, just outside the wall, and on the wall itself
        foreach (var destination in new[] { center, new IntVec3(rect.maxX + 2, 0, center.z), new IntVec3(rect.maxX, 0, center.z) })
            for (var i = 0; i < 20; i++)
            {
                var location = FindAutohitch(destination);
                Expect.IsFalse(location.Roofed(map), $"Hitched indoors at {location} when heading to {destination}");
            }

        // The mount would be left behind the closed door if the spot is right next to it
        map.roofGrid.SetRoof(door, null);
        for (var i = 0; i < 50; i++)
        {
            var location = FindAutohitch(door + IntVec3.East);
            Expect.IsFalse(CellRect.CenteredOn(door, 2).Contains(location), $"Hitched next to the door at {location}");
        }
    }

    [Test]
    public void AutohitchStaysOnTheDoorSide()
    {
        // The far wall is right behind the destination, but the only door is at the other end
        var map = Find.CurrentMap;
        var rect = CellRect.FromLimits(map.Center.x + 20, map.Center.z - 3, map.Center.x + 48, map.Center.z + 3);
        var destination = new IntVec3(rect.maxX - 1, 0, map.Center.z);
        var door = new IntVec3(rect.minX, 0, map.Center.z);
        using var room = new TestRoom(map, rect, door);

        for (var i = 0; i < 20; i++)
        {
            var location = FindAutohitch(destination);
            Expect.IsFalse(location.Roofed(map), $"Hitched indoors at {location}");
            Expect.LessThan(location.DistanceTo(door), location.DistanceTo(destination),
                $"Hitched behind the building at {location}");
        }
    }

    [Test]
    public void AutohitchUsesTheNearSideOfAnOuterWall()
    {
        // The wall can be reached from the open ground right next to it, and the door is far away
        var map = Find.CurrentMap;
        var rect = CellRect.FromLimits(map.Center.x + 20, map.Center.z - 3, map.Center.x + 48, map.Center.z + 3);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, map.Center.z));

        foreach (var destination in new[] { new IntVec3(rect.maxX - 4, 0, rect.maxZ), new IntVec3(rect.maxX - 4, 0, rect.minZ) })
            for (var i = 0; i < 20; i++)
            {
                var location = FindAutohitch(destination);
                Expect.LessThan(location.DistanceTo(destination), 10f, $"Hitched at {location} for the wall at {destination}");
            }
    }

    [Test]
    public void AutohitchDoesNotCrossWalls()
    {
        // A long wall runs past the door, three cells out from a long building
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.FromLimits(center.x - 6, center.z - 15, center.x + 6, center.z + 15);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));
        var wall = rect.minX - 4;
        for (var z = center.z - 30; z <= center.z + 30; z++)
            room.Add(ThingDefOf.Wall, new IntVec3(wall, 0, z));

        for (var i = 0; i < 50; i++)
        {
            var location = FindAutohitch(center);
            Expect.IsTrue(location.x > wall, $"Hitched on the far side of the wall at {location}");
        }
    }

    [Test]
    public void AutohitchIsNoFartherThanTheMountSpot()
    {
        using var hitchDistance = new ScopedRollback<int>(ref ModSettings_GiddyUp.autoHitchDistance);
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));
        var dropMount = GetOrCreateArea(map, ResourceBank.AreaDropMount);
        var noMount = GetOrCreateArea(map, ResourceBank.AreaNoMount);
        ModSettings_GiddyUp.autoHitchDistance = 5;

        try
        {
            // Too far by the setting, and the only open air left is farther still
            const float spotDistance = 8f;
            dropMount[center + new IntVec3(0, 0, (int)spotDistance)] = true;
            foreach (var cell in map.AllCells)
                noMount[cell] = !rect.Contains(cell) && cell.DistanceTo(center) <= spotDistance;

            for (var i = 0; i < 20; i++)
            {
                var location = FindAutohitch(center, noMount, dropMount);
                Expect.IsTrue(location.DistanceTo(center) <= spotDistance, $"Hitched farther out at {location}");
            }
        }
        finally
        {
            ClearArea(map, ResourceBank.AreaDropMount);
            ClearArea(map, ResourceBank.AreaNoMount);
        }
    }

    [Test]
    public void AutohitchKeepsOutOfToxicFallout()
    {
        var map = Find.CurrentMap;
        var fallout = GameConditionMaker.MakeCondition(GameConditionDefOf.ToxicFallout, GenDate.TicksPerDay);
        map.gameConditionManager.RegisterCondition(fallout);

        try
        {
            ExpectNoHitchingOutdoors(map);
        }
        finally
        {
            fallout.End();
        }
    }

    [Test]
    public void AutohitchKeepsOutOfToxicWeather()
    {
        // Only Odyssey has one
        var toxicWeather = DefDatabase<WeatherDef>.AllDefs.FirstOrDefault(def => def.doToxicBuildup);
        if (toxicWeather == null)
            return;

        var map = Find.CurrentMap;
        var weather = map.weatherManager.curWeather;
        map.weatherManager.curWeather = toxicWeather;

        try
        {
            ExpectNoHitchingOutdoors(map);
        }
        finally
        {
            map.weatherManager.curWeather = weather;
        }
    }

    private void ExpectNoHitchingOutdoors(Map map)
    {
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));

        for (var i = 0; i < 20; i++)
        {
            var location = FindAutohitch(center);
            Expect.IsTrue(location.Roofed(map), $"Led out from under the roof to {location}");
        }

        // With a job outdoors, a barn farther off isn't worth the walk back
        room.Add(ThingDef.Named("AnimalSleepingBox"), center + new IntVec3(3, 0, 3));
        Expect.AreEqual(ResourceBank.RoomRoleDefOf.Barn, center.GetRoom(map).Role);
        var destination = new IntVec3(rect.minX - 15, 0, center.z);
        for (var i = 0; i < 20; i++)
        {
            var location = FindAutohitch(destination);
            Expect.LessThan(location.DistanceTo(destination), 10f, $"Sent off to {location} from {destination}");
        }
    }

    [Test]
    public void AutohitchAllowsBarns()
    {
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));
        room.Add(ThingDef.Named("AnimalSleepingBox"), center + new IntVec3(3, 0, 3));
        Expect.AreEqual(ResourceBank.RoomRoleDefOf.Barn, center.GetRoom(map).Role);

        for (var i = 0; i < 20; i++)
        {
            var location = FindAutohitch(center);
            Expect.AreEqual(center.GetRoom(map), location.GetRoom(map), $"Left the barn to hitch at {location}");
        }
    }

    [Test]
    public void AutohitchFallsBackToIndoors()
    {
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));
        var noMount = GetOrCreateArea(map, ResourceBank.AreaNoMount);

        try
        {
            foreach (var cell in map.AllCells)
                noMount[cell] = !rect.Contains(cell);

            var location = FindAutohitch(center, noMount);
            Expect.IsTrue(rect.Contains(location), $"Hitched in the forbid riding area at {location}");
        }
        finally
        {
            ClearArea(map, ResourceBank.AreaNoMount);
        }
    }

    [Test]
    public IEnumerator RiderHitchesOutsideAndWalksIn()
    {
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));

        _rider.GoMount(_mount, GiveJobMethod.Instant);
        ValidateIsMounted("setup");
        OrderMeal(room.Add(ThingDefOf.MealSimple, center));

        yield return new WaitUntilTimeout(() => !_rider.IsMounted(), GenDate.TicksPerHour);
        ExpectHitchedOutdoors();

        // The rider still gets to what they came for
        yield return new WaitUntilTimeout(() => rect.Contains(_rider.Position), GenDate.TicksPerHour);
        Expect.IsFalse(_rider.IsMounted(), "Rider got back on");
        ExpectHitchedOutdoors();
    }

    [Test]
    public IEnumerator RiderAlreadyIndoorsHitchesOutside()
    {
        var map = Find.CurrentMap;
        var center = map.Center + new IntVec3(40, 0, 0);
        var rect = CellRect.CenteredOn(center, 6);
        using var room = new TestRoom(map, rect, new IntVec3(rect.minX, 0, center.z));

        _rider.Position = center + new IntVec3(3, 0, 3);
        _rider.Notify_Teleported();
        _rider.GoMount(_mount, GiveJobMethod.Instant);
        ValidateIsMounted("setup");
        OrderMeal(room.Add(ThingDefOf.MealSimple, center));

        yield return new WaitUntilTimeout(() => !_rider.IsMounted(), GenDate.TicksPerHour);
        ExpectHitchedOutdoors();

        yield return new WaitUntilTimeout(() => rect.Contains(_rider.Position), GenDate.TicksPerHour);
        Expect.IsFalse(_rider.IsMounted(), "Rider got back on");
        ExpectHitchedOutdoors();
    }

    private void ExpectHitchedOutdoors()
    {
        Expect.IsTrue(_mount.IsRoped(), "Mount was not hitched");
        var spot = _mount.roping.RopedToSpot;
        Expect.IsFalse(spot.Roofed(_mount.Map), $"Mount was hitched indoors at {spot}");
        Expect.IsFalse(_mount.Position.Roofed(_mount.Map), $"Mount went indoors to {_mount.Position}");
    }

    private void OrderMeal(Thing meal)
    {
        var job = JobMaker.MakeJob(JobDefOf.Ingest, meal);
        job.count = 1;
        _rider.jobs.TryTakeOrderedJob(job);
    }

    private IntVec3 FindAutohitch(IntVec3 destination, Area? noMount = null, Area? dropMount = null)
    {
        Expect.IsTrue(_rider.FindPlaceToDismount(dropMount, noMount, destination, out var location, _mount, out var type));
        Expect.AreEqual(DismountLocationType.Auto, type);
        return location;
    }

    [Test]
    public IEnumerator AnimalWaitsWhenDismounted()
    {
        // Setup
        _rider.GoMount(_mount, GiveJobMethod.Instant);
        yield return new WaitTicks(1);
        ValidateIsMounted("setup", checkReservations: true);

        // Wait for Rider
        _rider.Dismount(_mount, _riderData, ropeIfNeeded: false);
        yield return _mount.WaitJob(ResourceBank.JobDefOf.WaitForRider, waitJobType: WaitJobType.StartsJob);

        ValidateIsNotMounted("waiting");
        Expect.AreEqual(_rider, _mountData.ReservedBy);
        Expect.AreEqual(_mount, _riderData.ReservedMount);
        Expect.AreEqual(_rider, _mount.CurJob.targetA.Thing);

        // Has Gizmo
        var leaveRiderLabel = "GU_RR_Gizmo_LeaveRider_Label".Translate();
        var command = _mount.GetGizmos().OfType<Command_Action>()
            .FirstOrDefault(gizmo => gizmo.defaultLabel == leaveRiderLabel);
        Expect.IsNotNull(command, "Waiting mounts should expose a Leave rider gizmo");

        // End Wait for Rider
        command!.action();
        yield return new WaitTicks(1);
        
        Expect.AreNotEqual(ResourceBank.JobDefOf.WaitForRider, _mount.CurJobDef);
        Expect.IsNull(_mountData.ReservedBy);
        Expect.IsNull(_riderData.ReservedMount);
        Expect.All(_mount.GetGizmos().OfType<Command_Action>(), gizmo => gizmo.defaultLabel != leaveRiderLabel);
    }

    [Test]
    public IEnumerator AnimalWaitsUntilHungry()
    {
        _rider.GoMount(_mount, GiveJobMethod.Instant);
        yield return new WaitTicks(1);
        _rider.Dismount(_mount, _riderData, ropeIfNeeded: false);
        yield return _mount.WaitJob(ResourceBank.JobDefOf.WaitForRider, waitJobType: WaitJobType.StartsJob);
        
        _mount.needs.food.CurLevel = 0f;
        yield return new WaitTicks(31);
        Expect.AreNotEqual(ResourceBank.JobDefOf.WaitForRider, _mount.CurJobDef);
        Expect.IsNull(_mountData.ReservedBy);
        Expect.IsNull(_riderData.ReservedMount);
    }

    [Test]
    public void Areas_Alert()
    {
        var map = Find.CurrentMap;
        var noMount = GetOrCreateArea(map, ResourceBank.AreaNoMount);
        var dropMount = GetOrCreateArea(map, ResourceBank.AreaDropMount);
        var alert = new Alert_NoDropAnimal();
        var cell = map.Center;

        try
        {
            noMount[cell] = false;
            dropMount[cell] = false;
            using (new MockGameTicks(20))
                Expect.IsFalse(alert.GetReport().active);

            noMount[cell] = true;
            using (new MockGameTicks(40))
                Expect.IsFalse(alert.GetReport().active,
                    "A rope-managed animal alone must not trigger the missing mount spot warning");
        }
        finally
        {
            ClearArea(map, ResourceBank.AreaNoMount);
            ClearArea(map, ResourceBank.AreaDropMount);
        }
    }

    private static Area GetOrCreateArea(Map map, string label)
    {
        var area = map.areaManager.GetLabeled(label);
        if (area != null)
            return area;

        switch (label)
        {
            case ResourceBank.AreaDropMount:
                new TestableDropExpand().SelectArea();
                break;
            case ResourceBank.AreaNoMount:
                new TestableNoMountExpand().SelectArea();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(label), label, "Unknown Ride-and-Roll area label");
        }

        return map.areaManager.GetLabeled(label)!;
    }

    private static void ClearArea(Map map, string label)
    {
        var area = map.areaManager.GetLabeled(label);
        if (area == null)
            return;

        foreach (var cell in map.AllCells)
            area[cell] = false;
        map.UpdateAreaCache();
    }

    private sealed class TestableDropExpand : Designator_GU_DropAnimal_Expand
    {
        public void SelectArea() => SetSelectedArea();
    }

    private sealed class TestableDropClear : Designator_GU_DropAnimal_Clear
    {
        public void SelectArea() => SetSelectedArea();
    }

    private sealed class TestableNoMountExpand : Designator_GU_NoMount_Expand
    {
        public void SelectArea() => SetSelectedArea();
    }

    private sealed class TestableNoMountClear : Designator_GU_NoMount_Clear
    {
        public void SelectArea() => SetSelectedArea();
    }
}
