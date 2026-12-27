using RimWorld;
using Verse;

namespace GiddyUpCore.Tests.Utils;

/// <summary>
/// Restricts a pawn to part of the map until it is disposed.
/// </summary>
public sealed class TestAllowedArea : IDisposable
{
    private static readonly List<TestAllowedArea> Standing = [];

    private readonly Pawn _pawn;
    private readonly Area_Allowed _area;

    public TestAllowedArea(Pawn pawn, CellRect rect)
    {
        _pawn = pawn;
        if (!pawn.Map.areaManager.TryMakeNewAllowed(out _area))
            throw new InvalidOperationException("The map has no room for another allowed area");
        Standing.Add(this);

        foreach (var cell in rect)
            _area[cell] = true;
        pawn.playerSettings.AreaRestrictionInPawnCurrentMap = _area;
    }

    /// <summary>
    /// Clears the areas of a test that failed. It is cut off before it can dispose them.
    /// </summary>
    public static void DisposeAll() => Standing.ToList().ForEach(area => area.Dispose());

    public void Dispose()
    {
        if (!Standing.Remove(this))
            return;

        if (_pawn.Spawned)
            _pawn.playerSettings.AreaRestrictionInPawnCurrentMap = null;
        _area.Delete();
    }
}
