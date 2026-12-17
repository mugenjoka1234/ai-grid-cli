using System.Text;
using AIGrid.Core.Model;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// Schematic terminal map (owner-chosen option C): cities snap to a coarse lattice that
/// preserves their real geography; each link is routed individually by A* over the char
/// grid so it is one visually continuous line from label to label. Edges never share
/// cells except true perpendicular crossings (┼), and each link cost is embedded inside
/// its own line (──12── on horizontal runs; on vertical runs the digits sit inline —
/// │ above, digits, │ below). A link that
/// cannot be drawn readably is dropped and counted ("+N links not drawn") — a missing
/// line beats a misleading one. City labels are sacred: lines never overwrite them.
/// Colors resolve through Theme.Owner (D1 seam): self/rival ownership, muted area colors
/// for unclaimed cities; a just-connected city flashes the attention color (D2).
/// </summary>
public static class MapGrid
{
    private static string EdgeColor => Render.Theme.MapEdge.Color;
    private static string CostColor => Render.Theme.MapCost.Color;
    private const int PitchX = 10; // chars per lattice column
    private const int PitchY = 3;  // rows per lattice row

    // A* weights: prefer short, straight, uncrossed corridors.
    private const int StepCost = 2;
    private const int TurnCost = 6;
    private const int CrossCost = 5;

    private const int DirUp = 0, DirRight = 1, DirDown = 2, DirLeft = 3;
    private static readonly int[] Dr = { -1, 0, 1, 0 };
    private static readonly int[] Dc = { 0, 1, 0, -1 };

    private enum Kind : byte
    {
        Empty,  // free space
        Sacred, // label glyphs, label padding, cost digits — impassable, never overwritten
        Horiz,  // a single edge's ─ — crossable by a vertical line (becomes ┼)
        Vert,   // a single edge's │ — crossable by a horizontal line (becomes ┼)
        Solid,  // corners, crossings, cost ticks — impassable
    }

    private sealed class Canvas
    {
        public required char[,] Chars;
        public required string?[,] Colors;
        public required Kind[,] Kinds;
        public required byte[,] Arms;     // bitmask (1 << dir): directions this glyph extends
        public required byte[,] Guard;    // 0 none, 1 vertical-pass-only, 2 horizontal-pass-only, 3 no foreign pass
        public required int[,] GuardCity; // city that owns the guarded attach cell

        public int Rows => Chars.GetLength(0);
        public int Cols => Chars.GetLength(1);
        public bool In(int r, int c) => r >= 0 && r < Rows && c >= 0 && c < Cols;

        /// <summary>True when an already-drawn glyph next to (r, c) has an arm pointing at
        /// it — drawing here would visually fuse two unrelated edges into one path.</summary>
        public bool TouchedByArm(int r, int c)
        {
            for (var d = 0; d < 4; d++)
            {
                int mr = r + Dr[d], mc = c + Dc[d];
                if (In(mr, mc) && (Arms[mr, mc] & (1 << Opposite(d))) != 0)
                    return true;
            }
            return false;
        }
    }

    private sealed record City(int Index, string Id, int Row, int ColStart, int Len)
    {
        public int CenterCol => ColStart + 1;
    }

    private sealed record PlanCell(int R, int C, char Ch, bool Clean);

    public static IReadOnlyList<string> Build(GameState state,
        IReadOnlyDictionary<string, (int X, int Y)> coords, string viewerId,
        int width = 68, int height = 24, string? flashRegion = null,
        IReadOnlyDictionary<string, string>? codes = null)
    {
        var onBoard = state.Graph.Regions.Where(r => coords.ContainsKey(r.Id)).ToList();
        if (onBoard.Count == 0)
            return new[] { "(no coordinates available)" };

        var latticeCols = Math.Max(4, width / PitchX);
        var latticeRows = Math.Max(4, height / PitchY);
        var cells = PlaceOnLattice(onBoard, coords, latticeCols, latticeRows);

        var rows = latticeRows * PitchY;
        var cols = latticeCols * PitchX;
        var canvas = new Canvas
        {
            Chars = new char[rows, cols],
            Colors = new string?[rows, cols],
            Kinds = new Kind[rows, cols],
            Arms = new byte[rows, cols],
            Guard = new byte[rows, cols],
            GuardCity = new int[rows, cols],
        };
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            canvas.Chars[r, c] = ' ';

        // 1) City labels — sacred cells (with one padding cell each side). Claimed cities
        //    carry the owner's seat number as a subscript (₂ = seat 2, ₊ = shared) so a
        //    5-player board says WHO owns what (round-2 human feedback).
        var cities = new List<City>();
        foreach (var (id, (lr, lc)) in cells)
        {
            var row = lr * PitchY + PitchY / 2;
            var col = lc * PitchX + (PitchX - 3) / 2;
            var display = codes?.TryGetValue(id, out var curated) == true
                ? curated : id[..Math.Min(3, id.Length)];
            // The owner subscript paints into the (always-sacred) right padding cell, so
            // the label's geometric length — and therefore attach ports, guards, and every
            // A* route — never changes with ownership. Owner round-4 feedback: "the map
            // shouldnt really change in shape, just the color coding should indicate the
            // relavent details."
            var tag = OwnerTag(state, id);
            // D2 addition (owner-ratified): a just-connected city flashes the attention
            // color for the frame(s) after the connect — the pacing hold makes it a pulse.
            var color = id == flashRegion ? Render.Theme.Attention.Color
                : ColorFor(state, id, viewerId);
            cities.Add(new City(cities.Count, id, row, col, display.Length));
            for (var i = -1; i <= display.Length; i++)
            {
                var cc = col + i;
                if (cc < 0 || cc >= cols) continue;
                if (i >= 0 && i < display.Length)
                {
                    canvas.Chars[row, cc] = display[i];
                    canvas.Colors[row, cc] = color;
                }
                else if (i == display.Length && tag.Length != 0)
                {
                    canvas.Chars[row, cc] = tag[0];
                    canvas.Colors[row, cc] = color;
                }
                canvas.Kinds[row, cc] = Kind.Sacred; // includes the padding cells
            }
        }

        // 2) Attach-cell guards: a foreign edge may only pass straight through the cells
        //    where lines attach to a label (perpendicular to the attach direction), so no
        //    stray line ever looks connected to a city it doesn't serve.
        foreach (var city in cities)
        foreach (var (r, c, toward) in Ports(city))
        {
            if (!canvas.In(r, c)) continue;
            var axis = (byte)(Dr[toward] == 0 ? 1 : 2); // side ports: vertical pass; top/bottom: horizontal
            if (canvas.Guard[r, c] == 0)
            {
                canvas.Guard[r, c] = axis;
                canvas.GuardCity[r, c] = city.Index;
            }
            else if (canvas.GuardCity[r, c] != city.Index && canvas.Guard[r, c] != axis)
            {
                canvas.Guard[r, c] = 3;
            }
        }

        // 3) Edges, shortest first (short links have the fewest routing options).
        var byId = cities.ToDictionary(c => c.Id);
        var boardIds = onBoard.Select(r => r.Id).ToHashSet();
        var edges = onBoard
            .SelectMany(a => state.Graph.Neighbors(a.Id)
                .Where(n => string.CompareOrdinal(a.Id, n.RegionId) < 0 && boardIds.Contains(n.RegionId))
                .Select(n => (A: a.Id, B: n.RegionId, n.Cost)))
            .OrderBy(e => Distance((byId[e.A].Row, byId[e.A].CenterCol), (byId[e.B].Row, byId[e.B].CenterCol)))
            .ThenBy(e => e.A, StringComparer.Ordinal).ThenBy(e => e.B, StringComparer.Ordinal)
            .ToList();
        var dropped = 0;
        foreach (var (a, b, cost) in edges)
            if (!TryDrawEdge(canvas, byId[a], byId[b], cost))
                dropped++;

        var lines = Emit(canvas);
        if (dropped > 0)
            lines.Add($"[{CostColor}]+{dropped} links not drawn[/]");
        return lines;
    }

    /// <summary>Attachment points around a label: one per side on the label row (one cell
    /// beyond the padding) and up to three directly above/below the label glyphs. The
    /// toward direction is the arm the attach character must extend at the label.</summary>
    private static IEnumerable<(int R, int C, int Toward)> Ports(City city)
    {
        yield return (city.Row, city.ColStart - 2, DirRight);
        yield return (city.Row, city.ColStart + city.Len + 1, DirLeft);
        foreach (var i in new[] { 1, 0, 2 }) // center column first
        {
            if (i >= city.Len) continue;
            yield return (city.Row - 1, city.ColStart + i, DirDown);
            yield return (city.Row + 1, city.ColStart + i, DirUp);
        }
    }

    /// <summary>Geography-preserving lattice placement: coordinates scale to lattice cells;
    /// collisions spiral out to the nearest free cell.</summary>
    private static Dictionary<string, (int Row, int Col)> PlaceOnLattice(
        List<Region> regions, IReadOnlyDictionary<string, (int X, int Y)> coords,
        int latticeCols, int latticeRows)
    {
        var minX = regions.Min(r => coords[r.Id].X);
        var maxX = Math.Max(minX + 1, regions.Max(r => coords[r.Id].X));
        var minY = regions.Min(r => coords[r.Id].Y);
        var maxY = Math.Max(minY + 1, regions.Max(r => coords[r.Id].Y));

        var taken = new HashSet<(int, int)>();
        var placed = new Dictionary<string, (int, int)>();
        foreach (var region in regions.OrderBy(r => r.Id, StringComparer.Ordinal))
        {
            var (x, y) = coords[region.Id];
            var col = (int)((x - minX) / (double)(maxX - minX) * (latticeCols - 1));
            var row = (int)((y - minY) / (double)(maxY - minY) * (latticeRows - 1));
            var (fr, fc) = NearestFree(row, col, latticeRows, latticeCols, taken);
            taken.Add((fr, fc));
            placed[region.Id] = (fr, fc);
        }
        return placed;
    }

    private static (int Row, int Col) NearestFree(int row, int col, int rows, int cols,
        HashSet<(int, int)> taken)
    {
        for (var radius = 0; radius < rows + cols; radius++)
        for (var dr = -radius; dr <= radius; dr++)
        for (var dc = -radius; dc <= radius; dc++)
        {
            if (Math.Abs(dr) + Math.Abs(dc) != radius) continue;
            int r = row + dr, c = col + dc;
            if (r >= 0 && r < rows && c >= 0 && c < cols && !taken.Contains((r, c)))
                return (r, c);
        }
        return (row, col); // lattice full — overlap beats crashing
    }

    private static int Distance((int Row, int Col) a, (int Row, int Col) b) =>
        Math.Abs(a.Row - b.Row) + Math.Abs(a.Col - b.Col);

    /// <summary>Route one link and embed its cost; returns false (link dropped) when no
    /// readable drawing exists. Retries with the failed corridor blocked so a link whose
    /// shortest route has no room for its cost can take a longer route that does.</summary>
    private static bool TryDrawEdge(Canvas canvas, City a, City b, int cost)
    {
        var avoid = new HashSet<(int, int)>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var path = FindRoute(canvas, a, b, avoid);
            if (path == null || path.Count < 2)
                return false;
            var plan = PlanChars(canvas, path, a, b);
            if (TryPlanCost(canvas, plan, a, b, cost, out var digits, out var ticks))
            {
                Commit(canvas, plan, digits, ticks);
                return true;
            }
            var interior = path.Skip(1).Take(path.Count - 2).ToList();
            foreach (var cell in interior.Count > 0 ? interior : path)
                avoid.Add(cell);
        }
        return false;
    }

    /// <summary>A* over the character grid, from any free attach cell of a to any free
    /// attach cell of b. Other edges' straight segments may only be crossed
    /// perpendicularly (they render as ┼); everything else drawn is impassable.</summary>
    private static List<(int R, int C)>? FindRoute(Canvas cv, City a, City b,
        HashSet<(int, int)> avoid)
    {
        var goals = new HashSet<(int, int)>();
        foreach (var (r, c, _) in Ports(b))
            if (cv.In(r, c) && cv.Kinds[r, c] == Kind.Empty && !avoid.Contains((r, c))
                && !cv.TouchedByArm(r, c))
                goals.Add((r, c));
        if (goals.Count == 0) return null;

        var open = new PriorityQueue<(int R, int C, int D), int>();
        var best = new Dictionary<(int, int, int), int>();
        var parent = new Dictionary<(int, int, int), (int, int, int)>();

        foreach (var (r, c, toward) in Ports(a))
        {
            if (!cv.In(r, c) || cv.Kinds[r, c] != Kind.Empty || avoid.Contains((r, c))
                || cv.TouchedByArm(r, c)) continue;
            var key = (r, c, Opposite(toward));
            if (best.ContainsKey(key)) continue;
            best[key] = StepCost;
            open.Enqueue(key, StepCost + Heuristic(r, c, b));
        }

        while (open.TryDequeue(out var cur, out var f))
        {
            var (r, c, d) = cur;
            var g = best[cur];
            if (f > g + Heuristic(r, c, b)) continue; // stale queue entry
            if (goals.Contains((r, c)))
                return Reconstruct(parent, cur);

            // Straight-through only when sitting on a crossing or inside a foreign attach zone.
            var straight = cv.Kinds[r, c] is Kind.Horiz or Kind.Vert
                || (cv.Guard[r, c] != 0 && cv.GuardCity[r, c] != a.Index && cv.GuardCity[r, c] != b.Index);
            for (var nd = 0; nd < 4; nd++)
            {
                if (nd == Opposite(d)) continue;
                if (straight && nd != d) continue;
                int nr = r + Dr[nd], nc = c + Dc[nd];
                if (!cv.In(nr, nc) || avoid.Contains((nr, nc))) continue;

                var kind = cv.Kinds[nr, nc];
                var crossing = false;
                if (kind is Kind.Sacred or Kind.Solid) continue;
                if (kind == Kind.Horiz) { if (Dr[nd] == 0) continue; crossing = true; }
                if (kind == Kind.Vert) { if (Dc[nd] == 0) continue; crossing = true; }
                if (!crossing && cv.TouchedByArm(nr, nc)) continue; // would fuse with another edge

                var guard = cv.Guard[nr, nc];
                if (guard != 0 && cv.GuardCity[nr, nc] != a.Index && cv.GuardCity[nr, nc] != b.Index)
                {
                    if (guard == 3) continue;
                    if (guard == 1 && Dr[nd] == 0) continue; // side attach cell: vertical pass only
                    if (guard == 2 && Dc[nd] == 0) continue; // top/bottom attach: horizontal only
                }

                var ng = g + StepCost + (nd != d ? TurnCost : 0) + (crossing ? CrossCost : 0);
                var nkey = (nr, nc, nd);
                if (best.TryGetValue(nkey, out var old) && old <= ng) continue;
                best[nkey] = ng;
                parent[nkey] = cur;
                open.Enqueue(nkey, ng + Heuristic(nr, nc, b));
            }
        }
        return null;
    }

    private static int Heuristic(int r, int c, City b) =>
        2 * Math.Max(0, Math.Abs(r - b.Row) + Math.Abs(c - b.CenterCol) - 8);

    private static int Opposite(int d) => (d + 2) % 4;

    private static List<(int R, int C)> Reconstruct(
        Dictionary<(int, int, int), (int, int, int)> parent, (int, int, int) last)
    {
        var path = new List<(int, int)>();
        var cur = last;
        while (true)
        {
            if (path.Count == 0 || path[^1] != (cur.Item1, cur.Item2))
                path.Add((cur.Item1, cur.Item2));
            if (!parent.TryGetValue(cur, out var prev)) break;
            cur = prev;
        }
        path.Reverse();
        return path;
    }

    /// <summary>Turns the routed cells into line characters. The first and last cells get
    /// an arm pointing at their city label, so every edge visually touches both endpoints.</summary>
    private static List<PlanCell> PlanChars(Canvas cv, List<(int R, int C)> path, City a, City b)
    {
        var plan = new List<PlanCell>(path.Count);
        for (var i = 0; i < path.Count; i++)
        {
            var armPrev = i == 0 ? TowardLabel(a, path[0]) : DirFromTo(path[i], path[i - 1]);
            var armNext = i == path.Count - 1 ? TowardLabel(b, path[^1]) : DirFromTo(path[i], path[i + 1]);
            var ch = CharFor(armPrev, armNext);
            plan.Add(new PlanCell(path[i].R, path[i].C, ch, cv.Kinds[path[i].R, path[i].C] == Kind.Empty));
        }
        return plan;
    }

    private static int TowardLabel(City city, (int R, int C) cell) =>
        cell.R == city.Row
            ? (cell.C < city.ColStart ? DirRight : DirLeft)
            : (cell.R < city.Row ? DirDown : DirUp);

    private static int DirFromTo((int R, int C) from, (int R, int C) to) =>
        to.R < from.R ? DirUp : to.R > from.R ? DirDown : to.C > from.C ? DirRight : DirLeft;

    private static byte ArmsOf(char ch) => ch switch
    {
        '─' => (1 << DirLeft) | (1 << DirRight),
        '│' => (1 << DirUp) | (1 << DirDown),
        '└' => (1 << DirUp) | (1 << DirRight),
        '┘' => (1 << DirUp) | (1 << DirLeft),
        '┌' => (1 << DirDown) | (1 << DirRight),
        '┐' => (1 << DirDown) | (1 << DirLeft),
        _ => 0,
    };

    private static char CharFor(int armA, int armB)
    {
        var (lo, hi) = armA < armB ? (armA, armB) : (armB, armA);
        return (lo, hi) switch
        {
            (DirUp, DirDown) => '│',
            (DirRight, DirLeft) => '─',
            (DirUp, DirRight) => '└',
            (DirUp, DirLeft) => '┘',
            (DirRight, DirDown) => '┌',
            (DirDown, DirLeft) => '┐',
            _ => '│',
        };
    }

    /// <summary>Finds a spot for the cost INSIDE the planned line before anything is drawn:
    /// preferably digits replacing ─ cells with line cells of the same edge on both sides;
    /// otherwise a ─12─ tick badge across a vertical cell. False = no readable spot.</summary>
    private static bool TryPlanCost(Canvas cv, List<PlanCell> plan, City a, City b, int cost,
        out List<(int R, int C, char Ch)> digits, out List<(int R, int C)> ticks)
    {
        var label = cost.ToString();
        var len = label.Length;
        digits = new List<(int, int, char)>();
        ticks = new List<(int, int)>();
        var n = plan.Count;

        // 1) Horizontal: a clean ─ span strictly inside the path, flanked by this edge's
        //    own cells in the same row — the digits always read ──12──.
        var bestK = -1;
        var bestScore = int.MaxValue;
        for (var k = 1; k + len <= n - 1; k++)
        {
            var ok = plan[k - 1].R == plan[k].R && plan[k + len].R == plan[k].R;
            for (var i = k; i < k + len && ok; i++)
                ok = plan[i].Ch == '─' && plan[i].Clean;
            if (!ok) continue;
            var score = Math.Abs(2 * k + len - n); // prefer mid-path
            if (score < bestScore) { bestScore = score; bestK = k; }
        }
        if (bestK >= 0)
        {
            var span = plan.Skip(bestK).Take(len).OrderBy(p => p.C).ToList();
            for (var i = 0; i < len; i++)
                digits.Add((span[i].R, span[i].C, label[i]));
            return true;
        }

        // 2) Vertical inline: the digits sit IN the line — │ above, digits, │ below —
        //    the vertical twin of ──12──. (Owner, 6p US game: the old ─12─ crossing
        //    ticks read as a detached "-12-".)
        foreach (var k in Enumerable.Range(1, Math.Max(0, n - 2)).OrderBy(k => Math.Abs(2 * k - n)))
        {
            var p = plan[k];
            if (p.Ch != '│' || !p.Clean) continue;
            // Straight vertical run: the path cells above and below share the column, so
            // the digits visually continue the line.
            if (plan[k - 1].C != p.C || plan[k + 1].C != p.C) continue;
            var extra = Enumerable.Range(p.C + 1, len - 1).Select(c => (R: p.R, C: c)).ToList();
            var usable = extra.All(x => cv.In(x.R, x.C)
                && cv.Kinds[x.R, x.C] == Kind.Empty
                && !cv.TouchedByArm(x.R, x.C)
                && (cv.Guard[x.R, x.C] == 0
                    || cv.GuardCity[x.R, x.C] == a.Index || cv.GuardCity[x.R, x.C] == b.Index)
                && !plan.Any(pc => pc.R == x.R && pc.C == x.C));
            // The cell right of the run stays open so the digits can't fuse with a
            // neighboring glyph into a false junction.
            var (orr, occ) = (p.R, p.C + len);
            usable = usable && (!cv.In(orr, occ) || cv.Kinds[orr, occ] == Kind.Empty);
            if (!usable) continue;
            for (var i = 0; i < len; i++)
                digits.Add((p.R, p.C + i, label[i]));
            return true; // no ticks: the vertical continuation IS the attachment
        }
        return false;
    }

    private static void Commit(Canvas cv, List<PlanCell> plan,
        List<(int R, int C, char Ch)> digits, List<(int R, int C)> ticks)
    {
        foreach (var p in plan)
        {
            if (!p.Clean) // perpendicular crossing with an earlier edge
            {
                cv.Chars[p.R, p.C] = '┼';
                cv.Kinds[p.R, p.C] = Kind.Solid;
                cv.Arms[p.R, p.C] = 0b1111;
                cv.Colors[p.R, p.C] = EdgeColor;
                continue;
            }
            cv.Chars[p.R, p.C] = p.Ch;
            cv.Kinds[p.R, p.C] = p.Ch switch
            {
                '─' => Kind.Horiz,
                '│' => Kind.Vert,
                _ => Kind.Solid,
            };
            cv.Arms[p.R, p.C] = ArmsOf(p.Ch);
            cv.Colors[p.R, p.C] = EdgeColor;
        }
        foreach (var (r, c) in ticks)
        {
            cv.Chars[r, c] = '─';
            cv.Kinds[r, c] = Kind.Solid;
            cv.Arms[r, c] = ArmsOf('─');
            cv.Colors[r, c] = EdgeColor;
        }
        var verticalBadge = ticks.Count == 0 && digits.Count > 0
            && plan.Any(p => p.Ch == '│');
        for (var i = 0; i < digits.Count; i++)
        {
            var (r, c, ch) = digits[i];
            cv.Chars[r, c] = ch;
            cv.Kinds[r, c] = Kind.Sacred;
            // Horizontal embeds continue their line sideways; a vertical inline badge
            // continues it up/down through its first (line-column) digit only.
            cv.Arms[r, c] = verticalBadge ? (i == 0 ? ArmsOf('│') : (byte)0) : ArmsOf('─');
            cv.Colors[r, c] = CostColor;
        }
    }

    private static List<string> Emit(Canvas canvas)
    {
        var rows = new List<string>();
        for (var r = 0; r < canvas.Rows; r++)
        {
            var sb = new StringBuilder();
            string? open = null;
            for (var c = 0; c < canvas.Cols; c++)
            {
                var color = canvas.Chars[r, c] == ' ' ? null : canvas.Colors[r, c];
                if (color != open)
                {
                    if (open != null) sb.Append("[/]");
                    if (color != null) sb.Append('[').Append(color).Append(']');
                    open = color;
                }
                sb.Append(canvas.Chars[r, c]);
            }
            if (open != null) sb.Append("[/]");
            rows.Add(sb.ToString().TrimEnd());
        }
        while (rows.Count > 0 && rows[0].Length == 0) rows.RemoveAt(0);
        while (rows.Count > 0 && rows[^1].Length == 0) rows.RemoveAt(rows.Count - 1);
        return rows;
    }

    private const string Subscripts = "₁₂₃₄₅₆";

    /// <summary>Seat-number subscript for a claimed city; ₊ when multiple players share it.</summary>
    private static string OwnerTag(GameState state, string regionId)
    {
        var owners = state.Players
            .Select((p, i) => (Player: p, Seat: i))
            .Where(x => x.Player.IsConnectedTo(regionId))
            .ToList();
        return owners.Count switch
        {
            0 => "",
            1 => Subscripts[Math.Min(owners[0].Seat, Subscripts.Length - 1)].ToString(),
            _ => "₊",
        };
    }

    /// <summary>Colored area swatches for the map header, matching the city coloring.</summary>
    public static string AreaLegend(GameState state) =>
        string.Join(" ", state.Graph.Regions
            .Select(r => r.Area)
            .Distinct()
            .OrderBy(a => a)
            .Select(a => Render.Theme.Area(a).Mark($"a{a}")));

    /// <summary>The city's map color — also used wherever city names appear in menus so
    /// the color coding matches the map (round-2 human feedback). Delegates to the Theme
    /// resolver (D1 seam); shared cities are viewer-relative + ₊, never yellow (D2).</summary>
    public static string ColorFor(GameState state, string regionId, string viewerId) =>
        Render.Theme.Owner(state, regionId, viewerId);
}
