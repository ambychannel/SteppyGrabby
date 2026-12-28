using System;
using System.Collections.Generic;
using System.Numerics;
using GrabbySlappy;

/// <summary>The look through the mouse (SkinRay) at made-up skin: a face with a nose on it, a back with its points far apart, an arm in front.</summary>
internal static class Looks {
    private static readonly Vector3 Middle = new(0, 1.6f, 0), Size = new(.078f, .115f, .098f);

    /// <summary>How far out from the middle that face is, that way: an egg with a nose.</summary>
    private static Vector3 Face(Vector3 way) {
        way = Vector3.Normalize(way);
        var out_ = 1f / (way / Size).Length();
        var nose = way - Vector3.Normalize(new Vector3(0, -.05f, 1));
        return Middle + way * (out_ + .024f * MathF.Exp(-(nose.X * nose.X / .012f + nose.Y * nose.Y / .035f)));
    }
    private static Vector3 Facing(Vector3 way) {
        way = Vector3.Normalize(way);
        var a = Vector3.Normalize(Vector3.Cross(way, MathF.Abs(way.Y) < .9f ? Vector3.UnitY : Vector3.UnitX)); var b = Vector3.Cross(way, a);
        var n = Vector3.Normalize(Vector3.Cross(Face(way + a * .01f) - Face(way - a * .01f), Face(way + b * .01f) - Face(way - b * .01f)));
        return Vector3.Dot(n, way) < 0 ? -n : n;
    }

    /// <summary>The skin met from there, that way: gone along it to the first of it.</summary>
    private static Vector3? Meets(Vector3 eye, Vector3 way) {
        for(var t = .02f; t < 4f; t += .0004f) {
            var p = eye + way * t - Middle;
            if(p.LengthSquared() < .04f && p.Length() < (Face(p) - Middle).Length()) return eye + way * t;
        }
        return null;
    }

    public static void Run(Action<bool, string> Is, Random random) {
        var ray = new SkinRay();
        // (its points as the reader leaves them: one to a cube of 12 mm)
        var points = new List<(Vector3 At, Vector3 Out)>();
        var taken = new HashSet<(int, int, int)>();
        for(var i = 0; i < 40000; i++) {
            var z = 2 * (float)random.NextDouble() - 1; var a = MathF.Tau * (float)random.NextDouble(); var r = MathF.Sqrt(1 - z * z);
            var way = new Vector3(r * MathF.Cos(a), z, r * MathF.Sin(a));
            var at = Face(way);
            if(taken.Add(((int)MathF.Floor(at.X / .012f), (int)MathF.Floor(at.Y / .012f), (int)MathF.Floor(at.Z / .012f)))) points.Add((at, Facing(way)));
        }
        void Seen(Vector3 eye, Vector3 way, float size = 1f) {
            ray.Start(eye, way);
            for(var i = 0; i < points.Count; i++) if(ray.Near(points[i].At, size)) ray.Add(i, points[i].At, points[i].Out, false, true, size);
        }
        int looked = 0, right = 0; float worst = 0, sum = 0;
        for(var i = 0; i < 1500; i++) {
            var way = Vector3.Normalize(new Vector3((float)random.NextDouble() * 2 - 1, (float)random.NextDouble() * 1.6f - .8f, (float)random.NextDouble() * 2 - .4f));
            var on = Face(way);
            var aside = Vector3.Normalize(new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f));
            var eye = on + Vector3.Normalize(Facing(way) + aside * .8f) * (.08f + 2.5f * MathF.Pow((float)random.NextDouble(), 3));
            var look = Vector3.Normalize(on - eye);
            if(Meets(eye, look) is not { } there) continue;
            looked++;
            Seen(eye, look);
            if(ray.Look() is not { } hit) continue;
            var off = Vector3.Distance(hit.At, there);
            worst = MathF.Max(worst, off); sum += off;
            if(off < .006f) right++;
        }
        Is(looked > 1000 && right > looked * .97f, $"looks at a face: {right} of {looked} right there, {sum / looked * 1000:0.0} mm off on average, {worst * 1000:0} at most");
        Console.WriteLine($"looks at a face with a nose: {right} of {looked} within 6 mm, {sum / looked * 1000:0.0} mm off on average, {worst * 1000:0} mm at most");
        // moved a hair at a time, what's under it moves a hair at a time
        var last = Vector3.Zero; var jump = 0f;
        for(var i = 0; i <= 600; i++) {
            var on = Middle + new Vector3(-.055f + .11f * i / 600f, -.04f, .2f);
            Seen(on + new Vector3(0, 0, .25f), -Vector3.UnitZ);
            if(ray.Look() is not { } hit) { Is(false, "nothing under it, halfway over a face"); continue; }
            if(last != Vector3.Zero) jump = MathF.Max(jump, Vector3.Distance(hit.At, last));
            last = hit.At;
        }
        Is(jump < .012f, $"over a face in small steps: {jump * 1000:0.0} mm at once at most");
        // points far apart (a back: up to 25 mm)
        points.Clear();
        for(var x = -6; x <= 6; x++) for(var y = -6; y <= 6; y++) points.Add((new Vector3(x * .025f + (y & 1) * .0125f, 1.2f + y * .022f, 0), Vector3.UnitZ));
        for(var i = 0; i < 400; i++) {
            var on = new Vector3((float)random.NextDouble() * .2f - .1f, 1.2f + (float)random.NextDouble() * .2f - .1f, 0);
            var eye = on + new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, .6f) * .5f;
            Seen(eye, on - eye);
            Is(ray.Look() is { } hit && Vector3.Distance(hit.At, on) < .0005f, "a flat back, its points far apart");
        }
        // an arm in front of it is what's met; one that can't be held stands in the way of nobody but itself
        Seen(new(0, 1.2f, 1), -Vector3.UnitZ); ray.Add(1000, new(.002f, 1.2f, .3f), Vector3.UnitZ, false, true, 1f);
        Is(ray.Look() is { Tag: 1000 }, "what's in front");
        Is(ray.Look(tag => tag == 1000) is { Tag: not 1000 }, "...and behind it, that left out");
        Seen(new(0, 1.2f, 1), -Vector3.UnitZ); ray.Add(1000, new(.002f, 1.2f, .3f), Vector3.UnitZ, false, false, 1f);
        Is(ray.Look() == null, "something in front that can't be held: nothing");
        Seen(new(0, 1.2f, 1), -Vector3.UnitZ); ray.Add(1000, new(.002f, 1.2f, .3f), -Vector3.UnitZ, false, true, 1f);
        Is(ray.Look() is { Tag: not 1000 }, "its back's turned: not met"); ray.Add(1001, new(.002f, 1.2f, .3f), -Vector3.UnitZ, true, true, 1f); Is(ray.Look() is { Tag: 1001 }, "...but for a hair card, that has two");
        Seen(new(0, 1.2f, 1), Vector3.UnitZ); Is(ray.Look() == null, "behind the eye: nothing");
        Seen(new(0, 1.2f, float.NaN), -Vector3.UnitZ); Is(ray.Look() == null, "nowhere at all: nothing");
        // arms that get longer: never before they need to, never short, straightening all the way
        var before = 0f; var straight = 0f;
        for(var far = 0f; far < 4f; far += .002f) {
            var by = BodyMath.ArmGrows(far);
            Is(by >= before - 1e-6f && by - before < .0035f && (far >= .9f || by == 0), "longer bit by bit");
            var used = far / (1 + by);
            Is(used <= 1f && used >= straight - 1e-5f, "straighter and straighter, never too short");
            (before, straight) = (by, used);
        }
    }
}
