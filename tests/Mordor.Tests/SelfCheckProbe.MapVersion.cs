using Mordor.Core;

public static partial class SelfCheckProbe
{
    /// <summary>The shared map's change counter (SharedMap.Version, handed to mods as AutomapView.MapVersion).</summary>
    private static void MapVersionChecks()
    {
        Console.WriteLine("\nthe automap's change counter (SharedMap.Version)");
        var map = new SharedMap();
        long v0 = map.Version;
        Check("two maps never share a number", new SharedMap().Version != v0, true);
        map.Merge(1, new[] { (1, 1), (2, 1) }, 10);
        long v1 = map.Version;
        var list = map.Explored[1];
        map.Merge(1, new[] { (2, 1), (1, 1) }, 10);
        Check("squares walked: changed; walked again, nothing new: unchanged, the level's list kept",
              $"{v1 != v0} {map.Version == v1} {ReferenceEquals(list, map.Explored[1])}", "True True True");
        map.Merge(1, new[] { (3, 1) }, 10);
        long v2 = map.Version;
        map.Record(1, 3, 1, 10, 4);
        long v3 = map.Version;
        map.Record(1, 3, 1, 10, 4);
        Check("a new square: changed; a flag recorded: changed; the same flag again: unchanged",
              $"{v2 != v1} {v3 != v2} {map.Version == v3}", "True True True");
        map.Unrecord(1, 3, 1, 10, 5);
        long v4 = map.Version;
        map.Unrecord(1, 3, 1, 10, 4);
        Check("a flag taken out that was not there: unchanged; one that was: changed",
              $"{v4 == v3} {map.Version != v4} {map.SeenFlags(1, 3, 1, 10)}", "True True 0");
    }
}
