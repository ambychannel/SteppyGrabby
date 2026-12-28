using System;
using System.Collections.Generic;
using System.Numerics;
using GrabbySlappy;

/// <summary>Heads made up for the horn finder: a skull, and on it horns of every sort - and what isn't one.</summary>
internal sealed class Made {
    public readonly List<Vector3> Points = new(), Facing = new();
    public readonly List<int> Triangles = new();
    public static readonly Vector3 Head = new(0, 1.45f, .02f);

    private void Grid(int rows, int columns, Func<int, int, Vector3> at, bool closed, bool inside = false) {
        var first = Points.Count;
        var wide = closed ? columns : columns + 1;
        for(var r = 0; r <= rows; r++) for(var c = 0; c < wide; c++) { Points.Add(at(r, c)); Facing.Add(Vector3.Zero); }
        for(var r = 0; r < rows; r++) for(var c = 0; c < columns; c++) {
            int a = first + r * wide + c, b = first + r * wide + (c + 1) % wide, d = a + wide, e = first + (r + 1) * wide + (c + 1) % wide;
            if(!closed) (b, e) = (a + 1, d + 1);
            foreach(var t in inside ? new[] { a, d, b, b, d, e } : new[] { a, b, d, b, e, d }) Triangles.Add(t);
        }
    }

    /// <summary>Which way every point faces, from the triangles on it.</summary>
    public Made Faced() {
        for(var t = 0; t < Triangles.Count; t += 3) {
            int a = Triangles[t], b = Triangles[t + 1], c = Triangles[t + 2];
            if((uint)a >= Points.Count || (uint)b >= Points.Count || (uint)c >= Points.Count) continue;
            var out_ = Vector3.Cross(Points[b] - Points[a], Points[c] - Points[a]);
            Facing[a] += out_; Facing[b] += out_; Facing[c] += out_;
        }
        // (points on the very same spot face the same way: a seam, a pole)
        var same = new Dictionary<(int, int, int), Vector3>();
        static (int, int, int) Key(Vector3 v) => ((int)MathF.Round(v.X * 1e4f), (int)MathF.Round(v.Y * 1e4f), (int)MathF.Round(v.Z * 1e4f));
        for(var i = 0; i < Points.Count; i++) same[Key(Points[i])] = same.GetValueOrDefault(Key(Points[i])) + Facing[i];
        for(var i = 0; i < Points.Count; i++) { var f = same[Key(Points[i])]; Facing[i] = f.LengthSquared() > 1e-16f ? Vector3.Normalize(f) : Vector3.UnitY; }
        return this;
    }

    public Made Skull(int rows = 26, int columns = 36, float size = 1) {
        var half = new Vector3(.078f, .115f, .098f) * size;
        Grid(rows, columns, (r, c) => { float a = MathF.PI * r / rows, b = MathF.Tau * c / columns; return Head + half * new Vector3(MathF.Sin(a) * MathF.Sin(b), MathF.Cos(a), MathF.Sin(a) * MathF.Cos(b)); }, true, true);
        return this;
    }

    /// <summary>Something round along a line: Middle(0) its foot, Middle(1) its tip.</summary>
    public Made Tube(Func<float, Vector3> middle, Func<float, float> round, int rows, int around, float flat = 1f) {
        var up = Vector3.UnitY;
        var frames = new (Vector3 At, Vector3 X, Vector3 Y)[rows + 1];
        for(var r = 0; r <= rows; r++) {
            var t = r / (float)rows;
            var way = Vector3.Normalize(middle(MathF.Min(t + .01f, 1.01f)) - middle(t - .01f));
            var x = up - way * Vector3.Dot(up, way);
            if(x.Length() < .05f) x = Vector3.UnitZ - way * way.Z;
            x = Vector3.Normalize(x); up = x;
            frames[r] = (middle(t), x, Vector3.Cross(way, x));
        }
        Grid(rows, around, (r, c) => { var a = MathF.Tau * c / around; var f = frames[r]; return f.At + (f.X * MathF.Cos(a) + f.Y * (MathF.Sin(a) * flat)) * round(r / (float)rows); }, true);
        return this;
    }

    /// <summary>A sheet: a brim, an ear, lashes. Both sides of it, that far apart (0: one side only).</summary>
    public Made Sheet(Func<float, float, Vector3> at, int rows, int columns, float thick) {
        var way = Vector3.Normalize(Vector3.Cross(at(.51f, .5f) - at(.49f, .5f), at(.5f, .51f) - at(.5f, .49f)));
        Grid(rows, columns, (r, c) => at(r / (float)rows, c / (float)columns) - way * thick / 2, false);
        if(thick > 0) Grid(rows, columns, (r, c) => at(r / (float)rows, c / (float)columns) + way * thick / 2, false, true);
        return this;
    }

    /// <summary>A head and a horn in one piece: the skin runs up into it.</summary>
    public Made Grown(Vector3 way, float length, float foot, float curl) {
        way = Vector3.Normalize(way);
        var x = Vector3.Normalize(Vector3.Cross(way, Vector3.UnitZ)); var y = Vector3.Cross(way, x);
        const float skull = .09f;
        var open = MathF.Asin(foot / skull);
        const int up = 14, down = 24, around = 14;
        Grid(up + down, around, (r, c) => {
            var a = MathF.Tau * c / around;
            var side = x * MathF.Cos(a) + y * MathF.Sin(a);
            if(r <= up) {
                var t = 1 - r / (float)up;     // (from the tip down to the foot)
                return Head + way * (skull * MathF.Cos(open) + length * t) + y * (curl * t * t) + side * (foot * (1 - .85f * t) + .002f * (r == 0 ? 0 : 1));
            }
            var b = open + (MathF.PI - open) * (r - up) / down;
            return Head + way * (skull * MathF.Cos(b)) + side * (skull * MathF.Sin(b));
        }, true, true);
        return this;
    }

    public List<HornShape.Horn> Found() => HornShape.Find(Points, Facing, Triangles, Head);
}

internal static class Horns {
    internal static void Run(Action<bool, string> Is) {
        void Horn(string what, Made head, int many, Func<float, Vector3>? middle = null, Func<float, float>? round = null, float off = .006f, float longer = .72f) {
            var found = head.Faced().Found();
            Is(found.Count == many, $"{what}: {found.Count} horns, should be {many}");
            foreach(var horn in found) {
                Is(horn.Line.Length == horn.Round.Length && horn.Line.Length >= 3 && horn.Of.Length > 0, $"{what}: whole");
                Is(horn.Length >= HornShape.Shortest, $"{what}: long enough ({horn.Length})");
                Is(Array.TrueForAll(horn.Line, p => float.IsFinite(p.X + p.Y + p.Z)) && Array.TrueForAll(horn.Round, r => r is > 0 and < .06f), $"{what}: sound");
            }
            if(middle == null || found.Count == 0) return;
            var its = found[0];
            foreach(var h in found) if(Best(h.Line[h.Line.Length / 2], middle).Off < Best(its.Line[its.Line.Length / 2], middle).Off) its = h;
            // (along its true middle, as thick as it is there)
            float worst = 0, worstRound = 0, length = 0;
            for(var i = 0; i < 100; i++) length += Vector3.Distance(middle(i / 100f), middle((i + 1) / 100f));
            for(var i = 1; i < its.Line.Length - 1; i++) {
                var (at, away) = Best(its.Line[i], middle);
                worst = MathF.Max(worst, away);
                if(round != null && at is > .1f and < .85f) worstRound = MathF.Max(worstRound, MathF.Abs(its.Round[i] - round(at)) / round(at));
            }
            if(Environment.GetEnvironmentVariable("HORNS") != null) Console.WriteLine($"{what,-16} {its.Length * 100,5:0.0} of {length * 100,5:0.0} cm, {worst * 1000,4:0.0} mm off, thickness {worstRound * 100,3:0}% off, from {Best(its.Line[0], middle).At:0.00} to {Best(its.Line[^1], middle).At:0.00}, foot {its.Round[0] * 1000:0.0} mm, tip {its.Round[^1] * 1000:0.0} mm");
            Is(worst < off, $"{what}: its middle is {worst * 1000:0.0} mm off");
            Is(worstRound < .36f, $"{what}: its thickness is {worstRound * 100:0}% off");
            Is(its.Length > length * longer && its.Length < length * 1.15f, $"{what}: {its.Length * 100:0.0} cm long, should be {length * 100:0.0}");
            Is(Best(its.Line[0], middle).At < Best(its.Line[^1], middle).At, $"{what}: from its foot to its tip");
            // (what a hand asks of it)
            var (mid, way, wide) = its.At(its.Length / 2);
            Is(MathF.Abs(its.Along(mid) - its.Length / 2) < .004f && MathF.Abs(way.Length() - 1) < 1e-3f && wide > 0, $"{what}: found again along it");
            var last = its.At(0).Way;
            for(var t = 0f; t <= its.Length; t += .002f) { var now = its.At(t).Way; Is(Vector3.Dot(now, last) > .97f, $"{what}: turns evenly"); last = now; }
        }
        static (float At, float Off) Best(Vector3 p, Func<float, Vector3> middle) {
            float best = float.MaxValue, at = 0;
            for(var i = -10; i <= 110; i++) { var d = Vector3.Distance(p, middle(i / 100f)); if(d < best) (best, at) = (d, i / 100f); }
            return (at, best);
        }
        var head = Made.Head;
        Vector3 Side(float s, float up, float ahead) => head + new Vector3(.072f * s, up, ahead);

        // (the heads themselves the right way out: a skull inside out has nothing narrow about it whatever's on it)
        foreach(var made in new[] { new Made().Skull(), new Made().Grown(new(1, .3f, -.2f), .11f, .016f, 0f), new Made().Tube(t => head + new Vector3(0, .1f * t, 0), t => .012f, 10, 8) }) {
            made.Faced();
            var out_ = 0;
            for(var i = 0; i < made.Points.Count; i++) { var on = made.Points[i] - head; if(Vector3.Dot(made.Facing[i], on with { Y = MathF.Abs(on.X) + MathF.Abs(on.Z) < .02f ? 0 : on.Y }) > 0) out_++; }
            Is(out_ > made.Points.Count * .85f, $"the right way out: {out_} of {made.Points.Count}");
        }

        // an Au Ra's: from the temple back and down, forward along the jaw, up like a ram's
        foreach(var s in new[] { 1f, -1f }) {
            Func<float, Vector3> back = t => Side(s, .02f - .05f * t * t, -.01f - .12f * t) + new Vector3(s * (.02f * t + .015f * MathF.Sin(t * 3)), 0, 0);
            Horn("swept back", new Made().Skull().Tube(back, t => .014f * (1 - .8f * t), 12, 8), 1, back, t => .014f * (1 - .8f * t));
            Func<float, Vector3> jaw = t => Side(s, .01f - .10f * t, .0f + .055f * MathF.Sin(t * 2.6f)) + new Vector3(s * .022f * MathF.Sin(t * 3f), 0, 0);
            Horn("along the jaw", new Made().Skull().Tube(jaw, t => .012f * (1 - .75f * t), 9, 6), 1, jaw, t => .012f * (1 - .75f * t), .007f);
            Func<float, Vector3> thick = t => Side(s, .03f + .03f * t, -.02f - .13f * t) + new Vector3(s * .03f * t, 0, 0);
            Horn("a man's, thick", new Made().Skull(size: 1.1f).Tube(thick, t => .030f * (1 - .7f * t), 14, 12), 1, null);
            // few points, far apart, as the game's own faces have them
            Horn("few points", new Made().Skull(10, 14).Tube(back, t => .013f * (1 - .7f * t), 5, 6), 1, back, null, .008f, .6f);
            Horn("many points", new Made().Skull(50, 70).Tube(back, t => .013f * (1 - .8f * t), 50, 24), 1, back, t => .013f * (1 - .8f * t));
        }
        // a ram's, wound more than once round
        Func<float, Vector3> ram = t => Side(1, .03f, -.03f) + new Vector3(.01f + .05f * t, .045f * MathF.Sin(t * 7f) * (1 - .4f * t), -.045f + .045f * MathF.Cos(t * 7f) * (1 - .4f * t));
        Horn("wound", new Made().Skull().Tube(ram, t => .011f * (1 - .7f * t), 40, 10), 1, ram, null, .008f, .6f);
        // straight up, one in the middle of the brow
        Func<float, Vector3> brow = t => head + new Vector3(0, .07f + .10f * t, .08f + .08f * t);
        Horn("one on the brow", new Made().Skull().Tube(brow, t => .010f * (1 - .85f * t), 14, 8), 1, brow, t => .010f * (1 - .85f * t));
        // both sides at once; a long thin one; an oval one
        Func<float, float, Vector3> pair = (t, s) => Side(s, .05f + .11f * t, -.02f - .03f * t) + new Vector3(s * .05f * t, 0, 0);
        Horn("a pair", new Made().Skull().Tube(t => pair(t, 1), t => .015f * (1 - .8f * t), 14, 9).Tube(t => pair(t, -1), t => .015f * (1 - .8f * t), 14, 9), 2, t => pair(t, 1), t => .015f * (1 - .8f * t));
        Func<float, Vector3> tall = t => Side(1, .05f + .30f * t, -.02f) + new Vector3(.08f * t * t, 0, -.05f * t);
        Horn("long and thin", new Made().Skull().Tube(tall, t => .009f * (1 - .6f * t), 30, 8), 1, tall, t => .009f * (1 - .6f * t));
        Horn("oval", new Made().Skull().Tube(tall, t => .013f, 24, 12, .6f), 1, tall, null, .007f);
        // forked: both prongs of it
        Func<float, Vector3> prong = t => Side(1, .05f + .16f * t, -.02f), other = t => Side(1, .10f + .05f * t, -.02f + .09f * t);
        var forked = new Made().Skull().Tube(prong, t => .012f * (1 - .5f * t), 16, 8).Tube(other, t => .009f * (1 - .6f * t), 10, 8);
        Horn("forked", forked, 2);
        var both = forked.Found();
        for(var t = .45f; t < .95f; t += .1f) foreach(var spot in new[] { prong(t), other(t) }) Is(both.Exists(h => Vector3.Distance(h.At(h.Along(spot)).At, spot) < .007f), $"forked: held at {t:0.00} of either prong");
        // grown out of the head, the skin and the horn one piece
        foreach(var way in new[] { new Vector3(1, .3f, -.2f), new Vector3(-1, .1f, -.6f), new Vector3(.2f, 1, .4f) }) Horn("grown out of it", new Made().Grown(way, .11f, .016f, .02f), 1);

        // and what isn't
        Horn("a bare head", new Made().Skull(), 0);
        Horn("a nose", new Made().Skull().Tube(t => head + new Vector3(0, .02f - .05f * t, .085f + .018f * t), t => .008f + .006f * t, 8, 10), 0);
        Horn("a hat's brim", new Made().Skull().Sheet((a, b) => head + new Vector3(MathF.Sin(b * MathF.Tau) * (.09f + .07f * a), .05f, MathF.Cos(b * MathF.Tau) * (.10f + .07f * a)), 6, 40, .004f), 0);
        Horn("a leaf, a feather", new Made().Skull().Sheet((a, b) => Side(1, .05f + .16f * a, -.02f + .05f * (b - .5f)), 12, 5, .003f), 0);
        Horn("lashes", new Made().Skull().Sheet((a, b) => head + new Vector3(-.04f + .03f * a, .02f + .006f * b, .093f + .008f * b), 8, 2, 0f), 0);
        Horn("a stud", new Made().Skull().Tube(t => Side(1, -.02f, 0) + new Vector3(.012f * t, 0, 0), t => .006f, 4, 8), 0);
        Horn("a wire", new Made().Skull().Tube(tall, t => .0016f, 30, 5), 0);
        Horn("nothing", new Made(), 0);
        // (a face made with thirty thousand triangles: read off the game's own threads, but not for long)
        var dense = new Made().Skull(100, 140).Tube(tall, t => .012f * (1 - .5f * t), 60, 24).Faced();
        dense.Found();
        var timed = System.Diagnostics.Stopwatch.StartNew();
        Is(dense.Found().Count == 1 && timed.ElapsedMilliseconds < 1500, $"{dense.Triangles.Count / 3} triangles took {timed.ElapsedMilliseconds} ms");
        Console.WriteLine($"horns: {dense.Triangles.Count / 3} triangles in {timed.ElapsedMilliseconds} ms");
        var broken = new Made().Skull(); broken.Points[3] = new(float.NaN); broken.Triangles.Add(99999); broken.Triangles.Add(-1); broken.Triangles.Add(0);
        Horn("a broken mesh", broken, 0);
    }
}
