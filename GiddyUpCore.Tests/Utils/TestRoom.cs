using RimWorld;
using Verse;

namespace GiddyUpCore.Tests.Utils;

/// <summary>
/// A walled and roofed room with a door in one of its walls. Disposing it clears the map again.
/// </summary>
public sealed class TestRoom : IDisposable
{
    private static readonly List<TestRoom> Standing = [];

    private readonly Map _map;
    private readonly CellRect _rect;
    private readonly List<Thing> _things = [];

    public TestRoom(Map map, CellRect rect, IntVec3 door)
    {
        _map = map;
        _rect = rect;
        Standing.Add(this);

        foreach (var cell in rect.EdgeCells)
            Add(cell == door ? ThingDefOf.Door : ThingDefOf.Wall, cell);
        foreach (var cell in rect)
            map.roofGrid.SetRoof(cell, RoofDefOf.RoofConstructed);
    }

    public Thing Add(ThingDef def, IntVec3 cell)
    {
        var thing = ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def));
        if (def.CanHaveFaction)
            thing.SetFaction(Faction.OfPlayer);
        _things.Add(GenSpawn.Spawn(thing, cell, _map));
        return thing;
    }

    /// <summary>
    /// Clears the rooms of a test that failed. It is cut off before it can dispose them.
    /// </summary>
    public static void DisposeAll() => Standing.ToList().ForEach(room => room.Dispose());

    public void Dispose()
    {
        if (!Standing.Remove(this))
            return;

        // Roof first, or it collapses along with the walls
        foreach (var cell in _rect)
            _map.roofGrid.SetRoof(cell, null);
        foreach (var thing in _things.Where(thing => !thing.Destroyed))
            thing.Destroy();
    }
}
