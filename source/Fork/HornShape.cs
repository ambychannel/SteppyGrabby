using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// Horns, found by their shape: round, narrow against their length, their own surface all the way round. Whatever model they're in and however it's put
/// together - a mesh of their own, or grown out of the face's - the surface alone says what's one. No game types, no state: tests/ForkMath runs it.
/// </summary>
internal static class HornShape {
    /// <summary>One horn at rest: its middle from base to tip, how thick it is there (its radius), and which of the points it was found in are on it.</summary>
    internal sealed class Horn {
        public Vector3[] Line = Array.Empty<Vector3>();
        public float[] Round = Array.Empty<float>();
        public int[] Of = Array.Empty<int>();
        public float Length;

        /// <summary>The nearest bit of its middle to a point: how far along that is (m, from the base).</summary>
        internal float Along(Vector3 to) {
            float best = float.MaxValue, at = 0, run = 0;
            for(var i = 1; i < Line.Length; i++) {
                var piece = Line[i] - Line[i - 1];
                var length = piece.Length();
                if(length < 1e-6f) continue;
                var t = Math.Clamp(Vector3.Dot(to - Line[i - 1], piece) / (length * length), 0f, 1f);
                var far = Vector3.DistanceSquared(to, Line[i - 1] + piece * t);
                if(far < best) (best, at) = (far, run + length * t);
                run += length;
            }
            return at;
        }

        /// <summary>That far along it: where, which way it runs, how thick.</summary>
        internal (Vector3 At, Vector3 Way, float Round) At(float along) {
            along = Math.Clamp(along, 0f, Length);
            var run = 0f;
            for(var i = 1; i < Line.Length; i++) {
                var length = Vector3.Distance(Line[i], Line[i - 1]);
                if(run + length >= along || i == Line.Length - 1) {
                    var t = length > 1e-6f ? Math.Clamp((along - run) / length, 0f, 1f) : 0f;
                    // (the way eased from piece to piece: a hand sliding along it doesn't turn in steps)
                    Vector3 Way(int k) => BodyMath.Unit(Line[Math.Min(k + 1, Line.Length - 1)] - Line[Math.Max(k - 1, 0)], Vector3.UnitY);
                    return (Vector3.Lerp(Line[i - 1], Line[i], t), BodyMath.Unit(Vector3.Lerp(Way(i - 1), Way(i), t), Vector3.UnitY), Round[i - 1] + (Round[i] - Round[i - 1]) * t);
                }
                run += length;
            }
            return (Line[0], Vector3.UnitY, Round[0]);
        }
    }

    internal const float Shortest = .045f, Thinnest = .004f, Thickest = .036f;   // (m: its length; its radius, about the middle)
    private const float Fine = .005f, Link = .0125f, Deep = .075f, Slice = .008f;
    private const int DotsMost = 14000;

    private readonly record struct Dot(Vector3 At, Vector3 Out, int Of);

    /// <summary>The horns among some surfaces. Head: about the middle of the head (which end is the base).</summary>
    internal static List<Horn> Find(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> facing, IReadOnlyList<int> triangles, Vector3 head) {
        var found = new List<Horn>();
        var dots = Dots(points, facing, triangles);
        if(dots.Count is < 24 or > DotsMost) return found;
        var narrow = Narrow(dots);
        if(narrow.Count < 24) return found;
        foreach(var group in Groups(dots, narrow)) {
            // (a horn with a second prong: the longest way first, then what's left of it)
            var rest = group;
            for(var prong = 0; prong < 4 && rest.Count >= 24; prong++) {
                Trace(dots, rest, head, found, out var taken);
                if(taken == null || taken.Count == 0) break;
                var left = rest.FindAll(i => !taken.Contains(i));
                if(left.Count < 24) break;
                var most = new List<int>();
                foreach(var part in Groups(dots, left)) if(part.Count > most.Count) most = part;
                rest = most;
            }
        }
        return found;
    }

    private static long Cell(Vector3 at, float size) => Cell((long)MathF.Floor(at.X / size), (long)MathF.Floor(at.Y / size), (long)MathF.Floor(at.Z / size));
    private static long Cell(long x, long y, long z) => (x + (1 << 20) & 0x1FFFFF) << 42 | (y + (1 << 20) & 0x1FFFFF) << 21 | z + (1 << 20) & 0x1FFFFF;

    /// <summary>The surface in evenly spread dots: a mesh's own points can be centimetres apart.</summary>
    private static List<Dot> Dots(IReadOnlyList<Vector3> points, IReadOnlyList<Vector3> facing, IReadOnlyList<int> triangles) {
        var dots = new List<Dot>();
        var taken = new HashSet<(long, int)>();
        void Add(Vector3 at, Vector3 out_, int of) {
            var length = out_.Length();
            if(!(length > 1e-4f) || !float.IsFinite(at.X + at.Y + at.Z)) return;
            out_ /= length;
            // (both sides of something thin: each kept)
            var side = (out_.X > 0 ? 1 : 0) | (out_.Y > 0 ? 2 : 0) | (out_.Z > 0 ? 4 : 0);
            if(taken.Add((Cell(at, Fine), side))) dots.Add(new(at, out_, of));
        }
        var seen = new bool[points.Count];
        for(var t = 0; t + 2 < triangles.Count && dots.Count <= DotsMost; t += 3) {
            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            if((uint)a >= points.Count || (uint)b >= points.Count || (uint)c >= points.Count) continue;
            foreach(var i in stackalloc[] { a, b, c }) if(!seen[i]) { seen[i] = true; Add(points[i], facing[i], i); }
            Vector3 pa = points[a], pb = points[b], pc = points[c];
            var longest = MathF.Sqrt(MathF.Max(Vector3.DistanceSquared(pa, pb), MathF.Max(Vector3.DistanceSquared(pb, pc), Vector3.DistanceSquared(pc, pa))));
            var pieces = Math.Min((int)MathF.Ceiling(longest / (Fine * 1.15f)), 24);
            if(!(pieces > 1)) continue;
            for(var i = 0; i <= pieces; i++)
                for(var j = 0; j <= pieces - i; j++) {
                    float u = i / (float)pieces, v = j / (float)pieces, w = 1 - u - v;
                    Add(pa * w + pb * u + pc * v, facing[a] * w + facing[b] * u + facing[c] * v, w >= u && w >= v ? a : u >= v ? b : c);
                }
        }
        return dots;
    }

    private static Dictionary<long, List<int>> Grid(List<Dot> dots, IEnumerable<int> of, float size) {
        var grid = new Dictionary<long, List<int>>();
        foreach(var i in of) {
            var key = Cell(dots[i].At, size);
            if(!grid.TryGetValue(key, out var there)) grid[key] = there = new();
            there.Add(i);
        }
        return grid;
    }

    /// <summary>The dots with the other side of the same thing close behind them: a horn's, an ear's - not a head's.</summary>
    private static List<int> Narrow(List<Dot> dots) {
        const float size = .025f;
        var all = new int[dots.Count];
        for(var i = 0; i < all.Length; i++) all[i] = i;
        var grid = Grid(dots, all, size);
        var narrow = new List<int>();
        foreach(var i in all) {
            var p = dots[i];
            var in_ = -p.Out;
            Vector3 from = p.At, to = p.At + in_ * Deep, wide = new(.022f);
            var least = Vector3.Min(from, to) - wide;
            var most = Vector3.Max(from, to) + wide;
            var behind = float.MaxValue;
            for(var x = (long)MathF.Floor(least.X / size); x <= (long)MathF.Floor(most.X / size); x++)
                for(var y = (long)MathF.Floor(least.Y / size); y <= (long)MathF.Floor(most.Y / size); y++)
                    for(var z = (long)MathF.Floor(least.Z / size); z <= (long)MathF.Floor(most.Z / size); z++) {
                        if(!grid.TryGetValue(Cell(x, y, z), out var there)) continue;
                        foreach(var j in there) {
                            var q = dots[j];
                            var way = q.At - p.At;
                            var deep = Vector3.Dot(way, in_);
                            if(deep < .003f || deep >= behind || deep > Deep || Vector3.Dot(q.Out, p.Out) > -.35f) continue;
                            var aside = way.LengthSquared() - deep * deep;
                            var allowed = MathF.Max(.006f, deep * .32f);
                            if(aside <= allowed * allowed) behind = deep;
                        }
                    }
            if(behind <= Thickest * 2f) narrow.Add(i);
        }
        return narrow;
    }

    private static IEnumerable<int> Beside(List<Dot> dots, Dictionary<long, List<int>> grid, int i) {
        var p = dots[i];
        var (x, y, z) = ((long)MathF.Floor(p.At.X / Link), (long)MathF.Floor(p.At.Y / Link), (long)MathF.Floor(p.At.Z / Link));
        for(var dx = -1; dx <= 1; dx++)
            for(var dy = -1; dy <= 1; dy++)
                for(var dz = -1; dz <= 1; dz++)
                    if(grid.TryGetValue(Cell(x + dx, y + dy, z + dz), out var there))
                        foreach(var j in there) if(j != i && Vector3.DistanceSquared(dots[j].At, p.At) <= Link * Link) yield return j;
    }

    private static List<List<int>> Groups(List<Dot> dots, List<int> of) {
        var grid = Grid(dots, of, Link);
        var seen = new HashSet<int>();
        var groups = new List<List<int>>();
        foreach(var start in of) {
            if(!seen.Add(start)) continue;
            var group = new List<int> { start };
            for(var k = 0; k < group.Count; k++) foreach(var j in Beside(dots, grid, group[k])) if(seen.Add(j)) group.Add(j);
            if(group.Count >= 24) groups.Add(group);
        }
        return groups;
    }

    /// <summary>How far each dot is from one of them, over the surface.</summary>
    private static Dictionary<int, float> Over(List<Dot> dots, Dictionary<long, List<int>> grid, int from, out int furthest) {
        var far = new Dictionary<int, float> { [from] = 0 };
        var next = new PriorityQueue<int, float>();
        next.Enqueue(from, 0);
        var done = new HashSet<int>();
        furthest = from;
        while(next.TryDequeue(out var i, out var at)) {
            if(!done.Add(i)) continue;
            furthest = i;
            foreach(var j in Beside(dots, grid, i)) {
                var to = at + Vector3.Distance(dots[i].At, dots[j].At);
                if(far.TryGetValue(j, out var known) && known <= to) continue;
                far[j] = to;
                next.Enqueue(j, to);
            }
        }
        return far;
    }

    /// <summary>The horn a group of dots is, if it's one: its middle line found from end to end, and every bit of it asked whether it's round. (A forked
    /// one's line can run down one prong and up the other: a horn each then.) Taken: the dots that belong to that line, horn or not (null: no line in them at all).</summary>
    private static void Trace(List<Dot> dots, List<int> group, Vector3 head, List<Horn> found, out HashSet<int>? taken) {
        taken = null;
        var grid = Grid(dots, group, Link);
        Over(dots, grid, group[0], out var end);
        var far = Over(dots, grid, end, out var other);
        if(far[other] < Shortest * .8f) return;
        // (first as rings over the surface from one end...)
        var rings = new List<Vector3>();
        var count = (int)(far[other] / .012f) + 1;
        var sums = new (Vector3 Sum, int N)[count + 1];
        foreach(var (i, at) in far) { ref var s = ref sums[Math.Min((int)(at / .012f), count)]; s = (s.Sum + dots[i].At, s.N + 1); }
        foreach(var (sum, n) in sums) if(n > 0) rings.Add(sum / n);
        if(rings.Count < 2) return;
        // (...then the line itself, moved to the middle of what's round it, time and again)
        var line = rings;
        var round = Array.Empty<Ring>();
        for(var pass = 0; pass < 7; pass++) {
            line = BodyMath.Even(BodyMath.Eased(line), Slice, 80);
            if(line.Count < 3) return;
            var usual = pass < 2 ? Thickest * 2.2f : Usual(round) * 1.9f + .004f;
            round = Rings(dots, group, line, usual);
            var moved = new List<Vector3>(line.Count);
            for(var k = 0; k < line.Count; k++) if(round[k].N >= 5) moved.Add(round[k].Middle);
            if(moved.Count < 3) return;
            // (as far as it goes, both ways: the ends pull in as it's eased)
            if(pass < 6) {
                var before = BodyMath.Unit(moved[0] - moved[1], Vector3.UnitY);
                var after = BodyMath.Unit(moved[^1] - moved[^2], Vector3.UnitY);
                float back = 0, on = 0;
                foreach(var i in group) {
                    var at = dots[i].At;
                    Reaches(at - moved[0], before, ref back); Reaches(at - moved[^1], after, ref on);
                }
                void Reaches(Vector3 off, Vector3 way, ref float reach) {
                    var by = Vector3.Dot(off, way);
                    if(by > reach && by < .02f && off.LengthSquared() - by * by < usual * usual) reach = by;
                }
                if(back > .002f) moved.Insert(0, moved[0] + before * back);
                if(on > .002f) moved.Add(moved[^1] + after * on);
            }
            line = moved;
        }
        line = BodyMath.Even(line, Slice, 80);
        if(line.Count < 3) return;
        var most = Usual(round) * 1.9f + .004f;
        round = Rings(dots, group, line, most);
        taken = new HashSet<int>();
        foreach(var ring in round) if(ring.On != null) taken.UnionWith(ring.On);
        // (every stretch of it that's round: past its foot it's the head's, at its very tip there's hardly a ring left)
        for(int k = 0, start = -1, end_ = -1; k <= round.Length; k++) {
            if(k < round.Length && round[k].Is) { if(start < 0) start = k; end_ = k; continue; }
            if(start < 0 || k < round.Length && k - end_ <= 1) continue;
            if(end_ - start >= 2 && Piece(dots, line, round, start, end_, head) is { } horn) found.Add(horn);
            start = -1;
        }
    }

    /// <summary>A round stretch of a line: a horn, or too short, thin or thick for one.</summary>
    private static Horn? Piece(List<Dot> dots, List<Vector3> line, Ring[] round, int from, int to, Vector3 head) {
        // (its tip: the rings there are small - on to the end of the line, thinner and thinner)
        int first = from, last = to;
        while(first > 0 && from - first < 3 && round[first - 1].N >= 5 && round[first - 1].Wide < round[first].Wide) first--;
        while(last < round.Length - 1 && last - to < 3 && round[last + 1].N >= 5 && round[last + 1].Wide < round[last].Wide) last++;
        var middle = line.GetRange(first, last - first + 1);
        var thick = new float[middle.Count];
        for(var k = 0; k < thick.Length; k++) thick[k] = Math.Clamp(round[first + k].Wide, .002f, Thickest * 1.4f);
        var long_ = 0f;
        for(var k = 1; k < middle.Count; k++) long_ += Vector3.Distance(middle[k], middle[k - 1]);
        var sorted = (float[])thick.Clone();
        Array.Sort(sorted);
        var typical = sorted[sorted.Length / 2];
        if(long_ < Shortest || typical < Thinnest || typical > Thickest || long_ < typical * 2.6f) return null;
        // (eased, once: a grip's as thick as what's in the hand, not as one ring of it)
        for(var k = 0; k < thick.Length; k++) sorted[k] = (thick[Math.Max(k - 1, 0)] + thick[k] * 2 + thick[Math.Min(k + 1, thick.Length - 1)]) * .25f;
        var of = new HashSet<int>();
        for(var k = first; k <= last; k++) if(round[k].On != null) foreach(var i in round[k].On!) of.Add(dots[i].Of);
        if(Vector3.DistanceSquared(middle[^1], head) < Vector3.DistanceSquared(middle[0], head)) { middle.Reverse(); Array.Reverse(sorted); }
        var points = new int[of.Count];
        of.CopyTo(points);
        Array.Sort(points);
        // (the last wobble out of it: a hand's to go along it)
        var smooth = BodyMath.Eased(BodyMath.Eased(BodyMath.Eased(middle)));
        long_ = 0f;
        for(var k = 1; k < smooth.Length; k++) long_ += Vector3.Distance(smooth[k], smooth[k - 1]);
        return new Horn { Line = smooth, Round = sorted, Of = points, Length = long_ };
    }

    private struct Ring { public Vector3 Middle; public float Wide; public int N; public bool Is; public List<int>? On; }

    private static float Usual(Ring[] rings) {
        var wide = new List<float>();
        foreach(var ring in rings) if(ring.N >= 5 && ring.Wide > 0) wide.Add(ring.Wide);
        if(wide.Count == 0) return Thickest;
        wide.Sort();
        return Math.Clamp(wide[wide.Count / 2], .004f, Thickest * 1.2f);
    }

    /// <summary>What's round each point of a line: the circle those dots and the ways they face lie on, and whether it's one.</summary>
    private static Ring[] Rings(List<Dot> dots, List<int> group, List<Vector3> line, float within) {
        var rings = new Ring[line.Count];
        foreach(var i in group) {
            var at = dots[i].At;
            var best = within * within;
            var on = -1;
            for(var k = 0; k < line.Count; k++) { var d = Vector3.DistanceSquared(at, line[k]); if(d < best) (best, on) = (d, k); }
            // (past an end: not round it)
            if(on == 0 && Vector3.Dot(at - line[0], line[1] - line[0]) < -Slice * .02f || on == line.Count - 1 && Vector3.Dot(at - line[^1], line[^1] - line[^2]) > Slice * .02f) continue;
            if(on >= 0) (rings[on].On ??= new()).Add(i);
        }
        for(var k = 0; k < rings.Length; k++) {
            ref var ring = ref rings[k];
            ring.Middle = line[k];
            if(ring.On is not { Count: >= 5 } of) continue;
            ring.N = of.Count;
            var way = BodyMath.Unit(line[Math.Min(k + 1, line.Count - 1)] - line[Math.Max(k - 1, 0)], Vector3.UnitY);
            Vector3 Flat(Vector3 v) => v - way * Vector3.Dot(v, way);
            Vector3 middle = default, facing = default;
            foreach(var i in of) { middle += Flat(dots[i].At - line[k]); facing += Flat(dots[i].Out); }
            middle /= of.Count; facing /= of.Count;
            // (every dot is the middle plus the same length its own way: the best such middle and length, wherever round it the dots are)
            float with = 0, spread = 0;
            foreach(var i in of) {
                var out_ = Flat(dots[i].Out) - facing;
                with += Vector3.Dot(Flat(dots[i].At - line[k]) - middle, out_);
                spread += out_.LengthSquared();
            }
            if(spread < .15f * of.Count) continue;   // (all facing one way: a side, not a ring)
            var wide = with / spread;
            if(!(wide > .001f)) { continue; }
            ring.Wide = MathF.Min(wide, Thickest * 2f);
            var to = middle - facing * ring.Wide;
            ring.Middle = line[k] + (to.Length() > .02f ? Vector3.Normalize(to) * .02f : to);
            var off = 0f;
            foreach(var i in of) { var by = Flat(dots[i].At - ring.Middle).Length() - ring.Wide; off += by * by; }
            ring.Is = facing.Length() < .42f && MathF.Sqrt(off / of.Count) < ring.Wide * .36f + .0012f && ring.Wide <= Thickest * 1.5f;
        }
        return rings;
    }
}
