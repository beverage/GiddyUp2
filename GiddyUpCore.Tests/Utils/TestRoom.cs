using RimWorld;
using Verse;

namespace GiddyUpCore.Tests.Utils;

/// <summary>
/// A walled and roofed room with a door in one of its walls. Disposing it clears the map again.
/// </summary>
public sealed class TestRoom : IDisposable
{
    private readonly Map _map;
    private readonly CellRect _rect;
    private readonly List<Thing> _things = [];

    public TestRoom(Map map, CellRect rect, IntVec3 door)
    {
        _map = map;
        _rect = rect;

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

    public void Dispose()
    {
        // Roof first, or it collapses along with the walls
        foreach (var cell in _rect)
            _map.roofGrid.SetRoof(cell, null);
        foreach (var thing in _things.Where(thing => !thing.Destroyed))
            thing.Destroy();
    }
}
