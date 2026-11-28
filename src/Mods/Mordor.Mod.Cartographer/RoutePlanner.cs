using Mordor.Core;
using Mordor.Modding;

namespace Mordor.Mod.Cartographer;

/// <summary>
/// The squares a route can be told to count extra for, or to keep off: every feature the Automap can draw
/// that does something to a party standing on it. Stairs are a way, not a hazard; a teleporter or a chute
/// moves the party (see <see cref="RoutePlanner"/>); the facing squares are followed exactly.
/// </summary>
public enum Hazard { Pit, Water, Quicksand, Fog, Rotator, Extinguisher, AntiMagic, Stud }

/// <summary>What a route may do and what it counts.</summary>
public sealed class RouteRules
{
    /// <summary>Whether the player's waypoints are taken as ways from their source to their destination.</summary>
    public bool UseWaypoints { get; init; } = true;

    /// <summary>Extra actions counted for stepping onto each hazard; null keeps off it. A hazard not named counts nothing.</summary>
    public IReadOnlyDictionary<Hazard, int?> Penalties { get; init; } = new Dictionary<Hazard, int?>();

    /// <summary>
    /// What one cast of Ethereal Portal counts (the cast and whatever the player reckons it costs), or null:
    /// never cast (the default).
    /// </summary>
    public int? PortalCost { get; init; }

    /// <summary>The Automap bit each hazard is drawn from.</summary>
    public static int Bit(Hazard h) => h switch
    {
        Hazard.Pit => Floor.PIT,
        Hazard.Water => Floor.WATER,
        Hazard.Quicksand => Floor.QUICKSAND,
        Hazard.Fog => Floor.FOG,
        Hazard.Rotator => Floor.ROTATOR,
        Hazard.Extinguisher => Floor.EXTINGUISHER,
        Hazard.AntiMagic => Floor.ANTIMAGIC,
        _ => Floor.STUD,
    };
}

/// <summary>How the party came onto a square of a route.</summary>
public enum RouteMove { Start, Step, Stairs, Waypoint, Portal }

/// <summary>One square of a route, in order, and how the party came onto it (turns stay on a square and make none).</summary>
public sealed record RouteNode(AutomapSquare Square, RouteMove How);

/// <summary>A route found: its squares and what it costs.</summary>
public sealed class Route
{
    public required IReadOnlyList<RouteNode> Nodes { get; init; }
    /// <summary>Everything counted: steps, turns, stairs, the portals' cost and the hazards' extra.</summary>
    public int Actions => Steps + Turns + Stairs + PortalActions + Extra;
    /// <summary>Ethereal Portals cast.</summary>
    public int Portals { get; init; }
    /// <summary>What the portals count, all told.</summary>
    public int PortalActions { get; init; }
    /// <summary>Steps forward (Up).</summary>
    public int Steps { get; init; }
    /// <summary>Turns: left, right or about (each one key).</summary>
    public int Turns { get; init; }
    /// <summary>Stairs (or a waypoint on stairs) taken with t.</summary>
    public int Stairs { get; init; }
    /// <summary>Waypoints passed through (they cost no action of their own).</summary>
    public int Waypoints { get; init; }
    /// <summary>The hazards' extra actions.</summary>
    public int Extra { get; init; }
    /// <summary>The route crosses an edge the map cannot know: between two squares stood on only in fog.</summary>
    public bool ThroughFog { get; init; }
    /// <summary>The destination has never been walked: the route ends one step into the unknown.</summary>
    public bool EndsUnexplored { get; init; }
}

/// <summary>
/// The fewest actions from one square to another, reckoned on the Automap alone - what the map draws,
/// never the maze - as the player would walk it: a step forward is one action and so is each turn (left,
/// right or about face, one key each); <c>t</c> on recorded stairs is one, and lands on the same square a
/// level down or up, facing the same way. There is no step back in the game, so there is none here.
///
/// - Only squares the party has stood on (drawn black) are walked through, and a waypoint's destination.
///   The destination may be any square; stepping into one never walked is allowed only as the last step.
/// - An edge blocks when the map shows a wall on it, and the edges of the level are walls. A door, and a
///   secret door once found, does not. Walls are written down from every square stood on out of fog, so
///   the only edges the map cannot know are those between two squares stood on only in fog
///   (<see cref="Route.ThroughFog"/>); they are taken as the map draws them, open.
/// - A recorded facing square turns the party as it does in the game; a rotator leaves it facing any way,
///   counted at its worst - one turn to go on.
/// - A teleporter or a chute the map shows moves the party somewhere the map does not say, so a route
///   never steps onto one unless it is the destination - or it is a waypoint's source.
/// - With <see cref="RouteRules.UseWaypoints"/>, a waypoint is the player's word for where its source
///   leads: stepping onto the source puts the party on the destination at once, facing the same way, as a
///   teleporter does (the destination's own square is then entered: its hazard counted, its facing
///   followed); on recorded stairs it is taken with <c>t</c> instead, as the stairs are. Its source is
///   not otherwise walked across.
/// - A hazard's extra is counted on stepping onto it; one kept off (null) is never stepped onto unless it
///   is the destination, where nothing extra is counted.
/// - With <see cref="RouteRules.PortalCost"/>, Ethereal Portal: one square the way the party faces, whatever
///   is in the way, wrapping round at the level's edge (DungeonNav.StepThrough, MAINMOD2.BAS:1170-1184), the
///   square then entered as a step enters it (the square routine runs, 1209-1210). Only onto a square stood
///   on - one never walked may be rock, which kills the party - so never onto a destination not yet
///   explored; and never cast where the map shows anti-magic or an extinguisher, which refuse it
///   (mdrcharCheckCast).
/// </summary>
public static class RoutePlanner
{
    /// <param name="levelSize">A level's width and height (0 by 0: none).</param>
    /// <param name="deepest">The deepest level the map shows.</param>
    /// <param name="record">What the map has written down about a square.</param>
    /// <param name="waypoints">Each waypoint's destination by its source.</param>
    /// <param name="from">Where to start; <paramref name="facing"/> null starts facing whichever way is best.</param>
    /// <param name="to">Where to go.</param>
    /// <returns>The route, or null when the map knows of none.</returns>
    public static Route? Plan(Func<int, (int Width, int Height)> levelSize, int deepest, Func<AutomapSquare, AutomapRecord> record,
                              IReadOnlyDictionary<AutomapSquare, AutomapSquare> waypoints, RouteRules rules,
                              AutomapSquare from, Facing? facing, AutomapSquare to) =>
        RouteMap.Build(levelSize, deepest, record, waypoints, rules, to)?.From(from, facing);
}

/// <summary>
/// Every route to one destination at once (<see cref="RoutePlanner"/>'s rules): the fewest actions from
/// every square and facing on the map to the destination, worked out backwards from it, and the first move
/// of each. A route from anywhere is then read off move by move, with no search - the party moving along,
/// or anywhere else, asks the same map. It is worked out again only when what it was made from changes:
/// the destination, the rules, the waypoints, or the map itself (<see cref="Matches"/>).
/// </summary>
public sealed class RouteMap
{
    private const int AnyWay = 4;   // the facing after a rotator: unknown
    private const int Facings = 5;

    private enum Via : byte { None, Step, Turn, Stairs, StepWaypoint, StairsWaypoint, Portal, PortalWaypoint }

    /// <summary>One move, kept by the state it arrives at so the search can go backwards.</summary>
    private struct Edge
    {
        public int From, To, Cost, Extra, Src;
        public Via Via;
        public bool Fog;
    }

    private readonly int _deepest;
    private readonly int[] _w, _h, _cells;           // per level: size, and its first square's number
    private readonly bool[] _walked;                 // per square number
    private readonly long[] _flags;
    private readonly int _toCell;
    private readonly AutomapSquare _to;
    private readonly int? _portalCost;
    // per state (square number * Facings + facing): actions to the destination, and the first move there
    private readonly int[] _dist, _next, _extra, _src;
    private readonly Via[] _via;
    private readonly bool[] _fog;

    private RouteMap(int deepest, int[] w, int[] h, int[] cells, bool[] walked, long[] flags, AutomapSquare to, int toCell, int? portalCost)
    {
        _deepest = deepest; _w = w; _h = h; _cells = cells; _walked = walked; _flags = flags;
        _to = to; _toCell = toCell; _portalCost = portalCost;
        int states = cells[deepest + 1] * Facings;
        _dist = new int[states]; _next = new int[states]; _extra = new int[states]; _src = new int[states];
        _via = new Via[states]; _fog = new bool[states];
    }

    private int Cell(int l, int x, int y) => _cells[l] + y * _w[l] + x;
    private bool In(int l, int x, int y) => l >= 1 && l <= _deepest && _w[l] > 0 && x >= 0 && y >= 0 && x < _w[l] && y < _h[l];
    private bool Has(int cell, int bit) => (_flags[cell] & (1L << bit)) != 0;

    private AutomapSquare SquareOf(int cell)
    {
        int l = 1;
        while (_cells[l + 1] <= cell) l++;
        int c = cell - _cells[l];
        return new AutomapSquare(l, c % _w[l], c / _w[l]);
    }

    /// <summary>The map as it was read, for <see cref="Matches"/>.</summary>
    private static (int[] W, int[] H, int[] Cells, bool[] Walked, long[] Flags) Read(Func<int, (int Width, int Height)> levelSize, int deepest,
                                                                                    Func<AutomapSquare, AutomapRecord> record)
    {
        var w = new int[deepest + 1];
        var h = new int[deepest + 1];
        var cells = new int[deepest + 2];
        for (int l = 1; l <= deepest; l++)
        {
            var (lw, lh) = levelSize(l);
            cells[l + 1] = cells[l];
            if (lw <= 0 || lh <= 0) continue;
            w[l] = lw; h[l] = lh;
            cells[l + 1] = cells[l] + lw * lh;
        }
        var walked = new bool[cells[deepest + 1]];
        var flags = new long[cells[deepest + 1]];
        for (int l = 1; l <= deepest; l++)
            for (int y = 0; y < h[l]; y++)
                for (int x = 0; x < w[l]; x++)
                {
                    var r = record(new AutomapSquare(l, x, y));
                    int c = cells[l] + y * w[l] + x;
                    walked[c] = r.Walked;
                    flags[c] = r.Flags;
                }
        return (w, h, cells, walked, flags);
    }

    /// <summary>Whether the map still reads as it did when this was worked out (the other inputs are the caller's to compare).</summary>
    public bool Matches(Func<int, (int Width, int Height)> levelSize, int deepest, Func<AutomapSquare, AutomapRecord> record)
    {
        if (deepest != _deepest) return false;
        for (int l = 1; l <= deepest; l++)
        {
            var (lw, lh) = levelSize(l);
            if (lw <= 0 || lh <= 0) { if (_w[l] != 0) return false; continue; }
            if (lw != _w[l] || lh != _h[l]) return false;
            for (int y = 0; y < lh; y++)
                for (int x = 0; x < lw; x++)
                {
                    var r = record(new AutomapSquare(l, x, y));
                    int c = Cell(l, x, y);
                    if (r.Walked != _walked[c] || r.Flags != _flags[c]) return false;
                }
        }
        return true;
    }

    /// <summary>The routes to <paramref name="to"/> from everywhere, or null when it is not on the map.</summary>
    public static RouteMap? Build(Func<int, (int Width, int Height)> levelSize, int deepest, Func<AutomapSquare, AutomapRecord> record,
                                  IReadOnlyDictionary<AutomapSquare, AutomapSquare> waypoints, RouteRules rules, AutomapSquare to)
    {
        if (deepest < 1) return null;
        var (w, h, cells, walked, flags) = Read(levelSize, deepest, record);
        if (to.Level < 1 || to.Level > deepest || w[to.Level] <= 0 || to.X < 0 || to.Y < 0 || to.X >= w[to.Level] || to.Y >= h[to.Level]) return null;
        var map = new RouteMap(deepest, w, h, cells, walked, flags, to, cells[to.Level] + to.Y * w[to.Level] + to.X, rules.PortalCost);
        map.Search(rules, waypoints);
        return map;
    }

    private void Search(RouteRules rules, IReadOnlyDictionary<AutomapSquare, AutomapSquare> waypoints)
    {
        int cellCount = _cells[_deepest + 1];
        int states = cellCount * Facings;

        // each waypoint's destination square by its source's, when both are on the map
        var wp = new Dictionary<int, int>();
        if (rules.UseWaypoints)
            foreach (var (s, d) in waypoints)
                if (In(s.Level, s.X, s.Y) && In(d.Level, d.X, d.Y)) wp[Cell(s.Level, s.X, s.Y)] = Cell(d.Level, d.X, d.Y);

        var penalties = rules.Penalties.Select(p => (Mask: 1L << RouteRules.Bit(p.Key), p.Value)).ToArray();
        int? Penalty(int cell)
        {
            int sum = 0;
            foreach (var (mask, p) in penalties)
            {
                if ((_flags[cell] & mask) == 0) continue;
                if (p == null) return null;
                sum += Math.Max(0, p.Value);
            }
            return sum;
        }

        // the facing squares, in the square routine's order, then the rotator over them (MAZEMOD.BAS:1714-1741)
        int FacingAfter(int cell, int f)
        {
            if (Has(cell, Floor.FACE_NORTH)) f = (int)Facing.North;
            if (Has(cell, Floor.FACE_EAST)) f = (int)Facing.East;
            if (Has(cell, Floor.FACE_SOUTH)) f = (int)Facing.South;
            if (Has(cell, Floor.FACE_WEST)) f = (int)Facing.West;
            if (Has(cell, Floor.ROTATOR)) f = AnyWay;
            return f;
        }

        // a square walked onto at the end of a move (a step's, or a waypoint's landing): -1, it may not be;
        // else the state it leaves the party in, and its extra. A waypoint's destination is the player's word
        // and may be a square never walked (a teleporter leaves a party lost where it lands, and the lost do
        // not map), so it is landed on all the same
        int Enter(int cell, int f, out int extra, bool landing = false)
        {
            extra = 0;
            if (cell == _toCell) return cell * Facings + (f is AnyWay ? 0 : f);
            if (!landing && !_walked[cell]) return -1;
            if (Penalty(cell) is not { } pen) return -1;
            extra = pen;
            return cell * Facings + FacingAfter(cell, f);
        }

        var edges = new List<Edge>(states * 2);
        void Add(int from, int to, int cost, Via via, int extra = 0, int src = -1, bool fog = false) =>
            edges.Add(new Edge { From = from, To = to, Cost = cost, Via = via, Extra = extra, Src = src, Fog = fog });

        for (int l = 1; l <= _deepest; l++)
        {
            int lw = _w[l], lh = _h[l];
            for (int y = 0; y < lh; y++)
                for (int x = 0; x < lw; x++)
                {
                    int here = Cell(l, x, y);
                    if (here == _toCell) continue;   // the search ends there: nothing leaves it
                    bool clearHere = _walked[here] && !Has(here, Floor.FOG);
                    for (int f = 0; f < Facings; f++)
                    {
                        int i = here * Facings + f;

                        // onto the square ahead, by a step or a portal: the square routine as it has it
                        void Arrive(int next, int move, Via plain, Via throughWaypoint, bool fog)
                        {
                            bool moves = Has(next, Floor.TELEPORTER) || Has(next, Floor.CHUTE);
                            bool stairs = Has(next, Floor.STAIRS_UP) || Has(next, Floor.STAIRS_DOWN);
                            if (next == _toCell)
                            {
                                int s = Enter(next, f, out _);
                                if (s >= 0) Add(i, s, move, plain, 0, -1, fog);
                            }
                            else if (wp.TryGetValue(next, out int dest) && !stairs && _walked[next])
                            {
                                // onto a waypoint's source: the party is on its destination at once
                                if (Penalty(next) is { } pen)
                                {
                                    int s = Enter(dest, f, out int e, landing: true);
                                    if (s >= 0) Add(i, s, move + pen + e, throughWaypoint, pen + e, next, fog);
                                }
                            }
                            else if (!moves)
                            {
                                int s = Enter(next, f, out int e);
                                if (s >= 0) Add(i, s, move + e, plain, e, -1, fog);
                            }
                        }

                        if (f == AnyWay) continue;   // from a rotator's, only a turn (made in the search itself)

                        // a step forward
                        bool blocked = (Facing)f switch
                        {
                            Facing.North => y + 1 >= lh || Has(here, Floor.WALL_NORTH),
                            Facing.East => x + 1 >= lw || Has(here, Floor.WALL_EAST),
                            Facing.South => y - 1 < 0 || Has(Cell(l, x, y - 1), Floor.WALL_NORTH),
                            _ => x - 1 < 0 || Has(Cell(l, x - 1, y), Floor.WALL_EAST),
                        };
                        var (dx, dy) = DungeonNav.Delta((Facing)f);
                        if (!blocked)
                        {
                            int next = Cell(l, x + dx, y + dy);
                            bool clearNext = _walked[next] && !Has(next, Floor.FOG);
                            Arrive(next, 1, Via.Step, Via.StepWaypoint, fog: !clearHere && !clearNext);
                        }

                        // Ethereal Portal: the square ahead whatever is between, wrapping at the edge - onto ground stood on
                        if (rules.PortalCost is { } portal && !Has(here, Floor.ANTIMAGIC) && !Has(here, Floor.EXTINGUISHER))
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx >= lw) nx = 0;
                            if (nx < 0) nx = lw - 1;
                            if (ny >= lh) ny = 0;
                            if (ny < 0) ny = lh - 1;
                            int next = Cell(l, nx, ny);
                            if (_walked[next] && !Has(next, Floor.ROCK))
                                Arrive(next, Math.Max(0, portal), Via.Portal, Via.PortalWaypoint, fog: false);
                        }

                        // t on recorded stairs: the same square a level down or up, the same way faced
                        bool onStairs = false;
                        for (int k = 0; k < 2; k++)
                        {
                            int bit = k == 0 ? Floor.STAIRS_DOWN : Floor.STAIRS_UP, ll = l + (k == 0 ? 1 : -1);
                            if (!Has(here, bit)) continue;
                            onStairs = true;
                            if (!In(ll, x, y)) continue;
                            int land = Cell(ll, x, y);
                            if (land != _toCell && !_walked[land]) continue;
                            Add(i, land * Facings + f, 1, Via.Stairs);
                        }
                        if (onStairs && wp.TryGetValue(here, out int wdest))
                        {
                            int s = Enter(wdest, f, out int e, landing: true);
                            if (s >= 0) Add(i, s, 1 + e, Via.StairsWaypoint, e);
                        }
                    }
                }
        }

        // the moves by the state they arrive at (a counting sort), for going backwards
        var start = new int[states + 1];
        foreach (var e in edges) start[e.To + 1]++;
        for (int s = 0; s < states; s++) start[s + 1] += start[s];
        var into = new Edge[edges.Count];
        var fill = (int[])start.Clone();
        foreach (var e in edges) into[fill[e.To]++] = e;

        // Dijkstra from the destination, every way faced on it, backwards along the moves
        Array.Fill(_dist, int.MaxValue);
        Array.Fill(_next, -1);
        var queue = new PriorityQueue<int, int>();
        for (int f = 0; f < Facings; f++) { _dist[_toCell * Facings + f] = 0; queue.Enqueue(_toCell * Facings + f, 0); }

        void Relax(int i, int j, int d, Via via, int extra, int src, bool fog)
        {
            if (d >= _dist[i]) return;
            _dist[i] = d; _next[i] = j; _via[i] = via; _extra[i] = extra; _src[i] = src; _fog[i] = fog;
            queue.Enqueue(i, d);
        }

        while (queue.TryDequeue(out int j, out int dj))
        {
            if (dj != _dist[j]) continue;
            for (int k = start[j]; k < start[j + 1]; k++)
            {
                ref var e = ref into[k];
                Relax(e.From, j, dj + e.Cost, e.Via, e.Extra, e.Src, e.Fog);
            }
            // a turn: left, right or about from a known facing; from a rotator's, the one turn to whichever way
            int cell = j / Facings, g = j % Facings;
            if (g == AnyWay || cell == _toCell) continue;
            for (int f = 0; f < Facings; f++)
                if (f != g) Relax(cell * Facings + f, j, dj + 1, Via.Turn, 0, -1, false);
        }
    }

    /// <summary>The route from <paramref name="from"/>, facing <paramref name="facing"/> (null: whichever way is best), or null when there is none.</summary>
    public Route? From(AutomapSquare from, Facing? facing)
    {
        if (!In(from.Level, from.X, from.Y)) return null;
        int fromCell = Cell(from.Level, from.X, from.Y);
        int i = -1;
        if (facing is { } f0) i = fromCell * Facings + (int)f0;
        else
            for (int f = 0; f < 4; f++)
            {
                int s = fromCell * Facings + f;
                if (i < 0 || _dist[s] < _dist[i]) i = s;
            }
        if (_dist[i] == int.MaxValue) return null;

        var nodes = new List<RouteNode> { new(SquareOf(fromCell), RouteMove.Start) };
        int steps = 0, turns = 0, takes = 0, wps = 0, ext = 0, portals = 0;
        bool throughFog = false;
        while (i / Facings != _toCell)
        {
            int j = _next[i];
            var at = SquareOf(j / Facings);
            ext += _extra[i];
            throughFog |= _fog[i];
            switch (_via[i])
            {
                case Via.Step: steps++; nodes.Add(new RouteNode(at, RouteMove.Step)); break;
                case Via.Turn: turns++; break;
                case Via.Stairs: takes++; nodes.Add(new RouteNode(at, RouteMove.Stairs)); break;
                case Via.StepWaypoint:
                    steps++; wps++;
                    nodes.Add(new RouteNode(SquareOf(_src[i]), RouteMove.Step));
                    nodes.Add(new RouteNode(at, RouteMove.Waypoint));
                    break;
                case Via.StairsWaypoint: takes++; wps++; nodes.Add(new RouteNode(at, RouteMove.Waypoint)); break;
                case Via.Portal: portals++; nodes.Add(new RouteNode(at, RouteMove.Portal)); break;
                case Via.PortalWaypoint:
                    portals++; wps++;
                    nodes.Add(new RouteNode(SquareOf(_src[i]), RouteMove.Portal));
                    nodes.Add(new RouteNode(at, RouteMove.Waypoint));
                    break;
            }
            i = j;
        }
        return new Route
        {
            Nodes = nodes, Steps = steps, Turns = turns, Stairs = takes, Waypoints = wps, Extra = ext,
            Portals = portals, PortalActions = portals * Math.Max(0, _portalCost ?? 0),
            ThroughFog = throughFog,
            EndsUnexplored = from != _to && !_walked[_toCell],
        };
    }
}
