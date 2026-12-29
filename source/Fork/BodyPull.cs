using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// A body taken hold of and pulled: its hips, back, neck and head as weights on springs, each joint as far as it goes, the whole of it on two feet that
/// step after it. What's pulled gives where it's lightest first - the neck, then the back, then the hips - and if that's not enough it comes along.
/// In the body's own model space, sizes in metres of a body of usual size (unit: how long one of those is). No game types: tests/ForkMath runs it.
/// </summary>
internal sealed class BodyPull {
    internal const int Joints = 6;           // the hips (all of it leaning), the back's three, the neck, the head
    internal const int Hips = 0, Chest = 3, Neck = 4, Head = 5, Whole = -1;
    private const int Ways = Joints * 3 + 3;

    // Each joint: how far it goes (degrees: bent ahead, twisted to its left, tipped to its left), how readily it gives, how quick it is.
    // (a head turns by its cheek and a chest by its shoulder far more readily than either leans)
    private static readonly (Vector3 Least, Vector3 Most, Vector3 Gives, float Quick)[] Of = {
        (new(-24, -40, -30), new(92, 40, 30), new(.45f, 3f, .40f), 6.0f),
        (new(-14, -12, -14), new(26, 12, 14), new(.36f, 3f, .36f), 8.5f),
        (new(-14, -15, -14), new(26, 15, 14), new(.36f, 3.5f, .36f), 8.5f),
        (new(-14, -18, -14), new(26, 18, 14), new(.36f, 4f, .36f), 8.5f),
        (new(-34, -34, -28), new(36, 34, 28), new(5f, 16f, 5f), 10f),
        (new(-28, -34, -22), new(30, 34, 22), new(6f, 18f, 5f), 11f),
    };
    private static readonly Vector3 WholeGives = new(.36f, .055f, .36f), WholeQuick = new(3.2f, 5f, 3.2f), WholeBack = new(2.4f, 5f, 2.4f);   // (...and let go of)
    internal const float DownMost = .46f, UpMost = .008f, AlongMost = 3.2f;   // (the hips: down to a deep crouch; how far off its own place a body can be pulled)

    /// <summary>Something that pulls on it. End: the last joint between the hips and what's held (Whole: the hips themselves). Rest: where that is by itself,
    /// To: where it's wanted. Quick: how fast it follows (a heavy one slower). One that's off pulls nothing.</summary>
    internal struct Pull { public int End; public Vector3 Rest, To, ToSpeed; public float Quick; public bool On; }

    private readonly float[] at = new float[Ways], speed = new float[Ways];
    private readonly float[] gives = new float[Ways], stiff = new float[Ways], damp = new float[Ways], least = new float[Ways], most = new float[Ways], from = new float[Ways];
    private readonly Vector3[] place = new Vector3[Joints];
    private readonly Quaternion[] turned = new Quaternion[Joints];
    private Vector3[] ways = Array.Empty<Vector3>();
    private Vector3[] was = Array.Empty<Vector3>();

    /// <summary>How far the whole of it has gone (model units).</summary>
    internal Vector3 Shift { get; private set; }
    internal Vector3 ShiftSpeed => new(speed[Ways - 3], speed[Ways - 2], speed[Ways - 1]);
    /// <summary>How each joint's turned from how it was: on top of its parents', the model's axes.</summary>
    internal Quaternion Turn(int joint) => joint <= 0 ? turned[0] : Quaternion.Normalize(turned[joint] * Quaternion.Inverse(turned[joint - 1]));
    internal bool Still { get; private set; } = true;

    // ---- locked in place (Fork/ForkLock.cs): it stays as it's been put, instead of going back
    internal const int Numbers = Ways;
    private readonly float[] kept = new float[Ways];
    internal bool Locked { get; private set; }
    /// <summary>It stays as it is now.</summary>
    internal void Keep() { Array.Copy(at, kept, Ways); for(var k = 0; k < Ways; k++) speed[k] *= .15f; Locked = true; Still = false; }
    /// <summary>It goes to that, and stays there.</summary>
    internal void Keep(ReadOnlySpan<float> to) { for(var k = 0; k < Ways; k++) kept[k] = to[k]; Locked = true; Still = false; }
    internal void Unlock() { Locked = false; }
    internal ReadOnlySpan<float> Kept => kept;

    internal BodyPull() => Array.Fill(turned, Quaternion.Identity);

    internal void Stop() { Array.Clear(at); Array.Clear(speed); Array.Fill(turned, Quaternion.Identity); Shift = default; Still = true; }

    /// <summary>A place that goes with a joint (Whole: with the hips' own shift only), where it is now.</summary>
    internal Vector3 Now(ReadOnlySpan<Vector3> rest, int joint, Vector3 of) => joint < 0 ? of + Shift : place[joint] + Vector3.Transform(of - rest[joint], turned[joint]);

    /// <summary>A while on. Rest: where its joints are by themselves; faces: which way it does. Loose: 0 stiff .. 1 floppy. Stands: on its feet - else its
    /// hips stay where they are. Over: how far its feet have gone (they're what it leans from, held).</summary>
    internal void Step(float dt, ReadOnlySpan<Vector3> rest, Quaternion faces, Span<Pull> pulls, float unit, float loose, bool stands, Vector3 over = default, bool rooted = false) {
        if(!(dt > 0f) || !(unit > 0f)) { Places(rest, faces); return; }
        var held = false;
        foreach(var p in pulls) held |= p.On;
        loose = Math.Clamp(loose, 0f, 1f);
        // (held, it's led; let go, it springs back by itself - and past it, the more the looser)
        float spring = held ? .85f : .95f - .55f * loose, pace = 1.25f - .5f * loose;
        for(var j = 0; j < Joints; j++) {
            var (low, high, give, quick) = Of[j];
            for(var a = 0; a < 3; a++) {
                var k = j * 3 + a;
                stiff[k] = quick * quick * pace * pace;
                damp[k] = 2f * spring * quick * pace;
                from[k] = Locked ? Math.Clamp(kept[k], low[a] * BodyMath.Deg, high[a] * BodyMath.Deg) : 0f;
                gives[k] = (j == 0 && !stands ? 0f : give[a] * (j > 0 && j < Neck ? .6f + .8f * loose : 1f)) * quick * quick / (unit * unit);
                (least[k], most[k]) = (low[a] * BodyMath.Deg, high[a] * BodyMath.Deg);
            }
        }
        for(var a = 0; a < 3; a++) {
            var k = Ways - 3 + a;
            var quick = held ? WholeQuick[a] : WholeBack[a];
            stiff[k] = quick * quick;
            damp[k] = 2f * quick;
            from[k] = held && a != 1 ? over[a] : Locked ? Math.Clamp(kept[k], a == 1 ? -DownMost * unit : -AlongMost * unit, a == 1 ? UpMost * unit : AlongMost * unit) : 0f;
            gives[k] = stands && (a == 1 || !rooted) ? WholeGives[a] * quick * quick : 0f;   // (rooted: walked along on their own feet - they bend, and aren't slid off their spot)
            if(rooted && a != 1) from[k] = 0f;
            (least[k], most[k]) = a == 1 ? (-DownMost * unit, UpMost * unit) : (-AlongMost * unit, AlongMost * unit);
        }
        if(ways.Length < pulls.Length * Ways) (ways, was) = (new Vector3[pulls.Length * Ways], new Vector3[pulls.Length]);
        var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 24);
        var h = dt / steps;
        for(var s = 0; s < steps; s++) Small(h, rest, faces, pulls);
        Places(rest, faces);
        var moves = 0f;
        for(var k = 0; k < Ways; k++) {
            if(!float.IsFinite(at[k] + speed[k])) { Stop(); Places(rest, faces); return; }
            moves = MathF.Max(moves, MathF.Max(MathF.Abs(at[k]), MathF.Abs(speed[k]) * .2f));
        }
        Still = !held && !Locked && moves < 5e-4f;
        if(Still) { Stop(); Places(rest, faces); }
    }

    private void Small(float h, ReadOnlySpan<Vector3> rest, Quaternion faces, Span<Pull> pulls) {
        Places(rest, faces);
        // (which way each joint's every way takes each thing that's held)
        for(var p = 0; p < pulls.Length; p++) {
            if(!pulls[p].On) continue;
            var of = ways.AsSpan(p * Ways, Ways);
            var there = Now(rest, pulls[p].End, pulls[p].Rest);
            for(var j = 0; j < Joints; j++) {
                if(j > pulls[p].End) { of[j * 3] = of[j * 3 + 1] = of[j * 3 + 2] = Vector3.Zero; continue; }
                var axes = j == 0 ? faces : Quaternion.Normalize(turned[j - 1] * faces);
                var arm = there - place[j];
                of[j * 3] = Vector3.Cross(Vector3.Transform(Vector3.UnitX, axes), arm);
                of[j * 3 + 1] = Vector3.Cross(Vector3.Transform(Vector3.UnitY, axes), arm);
                of[j * 3 + 2] = Vector3.Cross(Vector3.Transform(Vector3.UnitZ, axes), arm);
            }
            (of[Ways - 3], of[Ways - 2], of[Ways - 1]) = (Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);
            // (as fast as it's to go by the end of this: drawn to where it's wanted, not thrown there)
            var goes = Vector3.Zero;
            for(var k = 0; k < Ways; k++) goes += of[k] * speed[k];
            var q = pulls[p].Quick;
            was[p] = goes + ((pulls[p].To - there) * (q * q) + (pulls[p].ToSpeed - goes) * (2f * .9f * q)) * h;
        }
        for(var k = 0; k < Ways; k++) speed[k] = (speed[k] - h * stiff[k] * (at[k] - from[k])) / (1f + h * damp[k]);
        for(var round = 0; round < 3; round++)
            for(var p = 0; p < pulls.Length; p++) if(pulls[p].On) Hold(ways.AsSpan(p * Ways, Ways), was[p]);
        for(var k = 0; k < Ways; k++) {
            at[k] += speed[k] * h;
            if(at[k] < least[k]) { at[k] = least[k]; if(speed[k] < 0) speed[k] = 0; }
            else if(at[k] > most[k]) { at[k] = most[k]; if(speed[k] > 0) speed[k] = 0; }
        }
    }

    /// <summary>The push that has what's held go so, shared out over everything that gives. A joint that's at its end has nothing more to give that way.</summary>
    private void Hold(ReadOnlySpan<Vector3> of, Vector3 wanted) {
        var push = Vector3.Zero;
        for(var look = 0; look < 2; look++) {
            float xx = 0, yy = 0, zz = 0, xy = 0, xz = 0, yz = 0;
            var goes = Vector3.Zero;
            for(var k = 0; k < Ways; k++) {
                var d = of[k];
                goes += d * speed[k];
                var g = Free(k, look == 0 ? 0f : Vector3.Dot(d, push));
                xx += g * d.X * d.X; yy += g * d.Y * d.Y; zz += g * d.Z * d.Z; xy += g * d.X * d.Y; xz += g * d.X * d.Z; yz += g * d.Y * d.Z;
            }
            var little = (xx + yy + zz) * .015f + 1e-4f;
            xx += little; yy += little; zz += little;
            var need = wanted - goes;
            float a = yy * zz - yz * yz, b = xz * yz - xy * zz, c = xy * yz - xz * yy, all = xx * a + xy * b + xz * c;
            if(!(MathF.Abs(all) > 1e-12f)) return;
            push = new Vector3(a * need.X + b * need.Y + c * need.Z, b * need.X + (xx * zz - xz * xz) * need.Y + (xy * xz - xx * yz) * need.Z, c * need.X + (xy * xz - xx * yz) * need.Y + (xx * yy - xy * xy) * need.Z) / all;
        }
        for(var k = 0; k < Ways; k++) { var by = Vector3.Dot(of[k], push); speed[k] += Free(k, by) * by; }
    }
    private float Free(int k, float push) => push > 0 && at[k] >= most[k] - 1e-5f || push < 0 && at[k] <= least[k] + 1e-5f ? 0f : gives[k];

    private void Places(ReadOnlySpan<Vector3> rest, Quaternion faces) {
        Shift = new(at[Ways - 3], at[Ways - 2], at[Ways - 1]);
        var on = Quaternion.Identity;
        var here = rest[0] + Shift;
        for(var j = 0; j < Joints; j++) {
            place[j] = here;
            var by = Vector3.Transform(new Vector3(at[j * 3], at[j * 3 + 1], at[j * 3 + 2]), Quaternion.Normalize(on * faces));
            var angle = by.Length();
            if(angle > 1e-6f) on = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(by / angle, angle) * on);
            turned[j] = on;
            if(j + 1 < Joints) here += Vector3.Transform(rest[j + 1] - rest[j], on);
        }
    }
}

/// <summary>An arm or a leg that's held: the place it's held at, with weight - it lags behind and comes to rest there. Let go, both halves of it fall back to
/// how they were, swinging through.</summary>
internal sealed class LimbPull {
    internal Vector3 At, Speed;                  // (held: where that place has got to)
    internal Vector3 Upper, Bend;                // (how far its upper half's turned from how it'd be, and the lower half on top of that: turn vectors)
    private Vector3 upperSpeed, bendSpeed;
    internal bool On, Held;                      // (Held: a hand has it now)

    // (locked in place: it stays turned like that)
    internal Vector3 KeptUpper, KeptBend;
    internal bool Locked;
    internal void Keep() { (KeptUpper, KeptBend, Locked) = (Upper, Bend, true); upperSpeed *= .15f; bendSpeed *= .15f; }
    internal void Keep(Vector3 upper, Vector3 bend) { if(!On) Start(default); (KeptUpper, KeptBend, Locked) = (upper, bend, true); }
    /// <summary>Locked off the floor, for a leg: turned far enough that it isn't stood on.</summary>
    internal bool Raised => On && Locked && KeptUpper.Length() + KeptBend.Length() > .12f;
    /// <summary>Taken hold of again while it hangs there, or swings back: from where it is.</summary>
    internal void Again(Vector3 at) => (At, Speed) = (at, default);

    internal void Start(Vector3 at) { (At, Speed, On) = (at, default, true); Upper = Bend = upperSpeed = bendSpeed = default; }

    /// <summary>Held, a while on: drawn to where it's wanted.</summary>
    internal void Step(float dt, Vector3 to, Vector3 toSpeed, float quick) {
        if(!On || !(dt > 0f)) return;
        var damp = 1.7f * quick;
        var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 24);
        var h = dt / steps;
        for(var i = 0; i < steps; i++) {
            Speed = (Speed + ((to - At) * (quick * quick) + toSpeed * damp) * h) / (1f + damp * h);
            At += Speed * h;
        }
        if(!float.IsFinite(At.X + At.Y + At.Z + Speed.X + Speed.Y + Speed.Z)) Start(to);
    }

    /// <summary>How it's turned out, held there: what it falls back from.</summary>
    internal void Turned(float dt, Vector3 upper, Vector3 bend) {
        static Vector3 Fast(Vector3 is_, Vector3 was, Vector3 had, float dt) {
            var now = dt > 1e-4f ? (is_ - was) / dt : Vector3.Zero;
            if(!float.IsFinite(now.X + now.Y + now.Z) || (is_ - was).Length() > 1.5f) now = Vector3.Zero;
            var goes = had + (now - had) * .3f;
            return goes.Length() > 9f ? goes * (9f / goes.Length()) : goes;
        }
        (upperSpeed, bendSpeed) = (Fast(upper, Upper, upperSpeed, dt), Fast(bend, Bend, bendSpeed, dt));
        (Upper, Bend) = (upper, bend);
    }

    /// <summary>Let go, a while on. False: back as it was, and still. (The elbow, the knee: back without going past - they don't bend the other way.)</summary>
    internal bool Fall(float dt, float loose) {
        if(!On) return false;
        if(!(dt > 0f)) return true;
        loose = Math.Clamp(loose, 0f, 1f);
        float q = 9.5f - 3f * loose, through = .75f - .5f * loose;
        var steps = Math.Clamp((int)MathF.Ceiling(dt * 240f), 1, 24);
        var h = dt / steps;
        for(var i = 0; i < steps; i++) {
            upperSpeed = (upperSpeed - (Locked ? Upper - KeptUpper : Upper) * (q * q * h)) / (1f + 2f * through * q * h);
            bendSpeed = (bendSpeed - (Locked ? Bend - KeptBend : Bend) * (q * q * h)) / (1f + 2f * q * h);
            Upper += upperSpeed * h;
            Bend += bendSpeed * h;
        }
        if(!float.IsFinite(Upper.X + Upper.Y + Upper.Z + Bend.X + Bend.Y + Bend.Z)) return On = false;
        return On = Locked || MathF.Max(Upper.Length(), Bend.Length()) > .002f || MathF.Max(upperSpeed.Length(), bendSpeed.Length()) > .015f;
    }

    /// <summary>No further from where the limb hangs than it's long, nor nearer than it folds.</summary>
    internal void Within(Vector3 from, float least, float most) {
        var way = At - from;
        var far = way.Length();
        if(far < 1e-5f || far >= least && far <= most) return;
        way /= far;
        At = from + way * Math.Clamp(far, least, most);
        var off = Vector3.Dot(Speed, way);
        if(far > most ? off > 0 : off < 0) Speed -= way * off;
    }
}

/// <summary>Two feet under a body that's being pulled about: each stays where it stands till the hips have got too far from over it, then steps after them.</summary>
internal sealed class FeetAfter {
    private const float Far = .17f, Lean = .10f, Tidy = .035f, High = .075f;   // (m: a foot this far behind steps; standing still, this far - and nobody pulling, this; how high it's lifted)
    private readonly Vector3[] at = new Vector3[2], from = new Vector3[2], to = new Vector3[2];
    private readonly float[] way = { 1f, 1f }, takes = { .3f, .3f };
    private int last = 1;
    private float still;

    /// <summary>How far a foot is from where it stands by itself (level), and how high it's lifted.</summary>
    internal Vector3 Foot(int side, float unit) => at[side] + Vector3.UnitY * (way[side] < 1f ? MathF.Sin(way[side] * MathF.PI) * High * unit * Math.Clamp(Vector3.Distance(from[side], to[side]) / (.2f * unit), .35f, 1.2f) : 0f);
    /// <summary>What it all stands on: between the two.</summary>
    internal Vector3 Middle => (at[0] + at[1]) * .5f;
    internal bool Home => way[0] >= 1f && way[1] >= 1f && at[0] == Vector3.Zero && at[1] == Vector3.Zero;
    internal void Stop() { Array.Clear(at); Array.Fill(way, 1f); still = 0; }

    // (locked in place: they stand where they stand - no step to be better under the hips)
    private readonly Vector3[] kept = new Vector3[2];
    internal bool Locked { get; private set; }
    internal void Keep() { for(var side = 0; side < 2; side++) kept[side] = way[side] < 1f ? to[side] : at[side]; Locked = true; }
    internal void Keep(Vector3 left, Vector3 right) => (kept[0], kept[1], Locked) = (left with { Y = 0 }, right with { Y = 0 }, true);
    internal void Unlock() => Locked = false;
    internal Vector3 Kept(int side) => kept[side];

    /// <summary>A while on. Shift: how far the hips have gone, and how fast they go. Held: something's pulling. Free: a foot that isn't on the floor (it's what's held).</summary>
    internal void Step(float dt, Vector3 shift, Vector3 speed, float unit, bool held, int free = -1) {
        if(!(dt > 0f)) return;
        shift.Y = speed.Y = 0;
        var fast = speed.Length() / unit;
        still = fast < .06f ? still + dt : 0f;
        for(var side = 0; side < 2; side++) {
            if(side == free) { (at[side], way[side]) = (shift, 1f); continue; }
            if(way[side] >= 1f) continue;
            // (it lands where the hips will be by then)
            to[side] = Locked && !held ? kept[side] : shift + speed * (.5f * takes[side]);
            way[side] = MathF.Min(1f, way[side] + dt / takes[side]);
            at[side] = Vector3.Lerp(from[side], to[side], BodyMath.Smooth(way[side]));
        }
        if((free != 0 && way[0] < .72f) || (free != 1 && way[1] < .72f)) return;   // (one at a time, near enough)
        if(Locked && !held) {
            for(var side = 0; side < 2; side++) {
                if(side == free || way[side] < 1f || Vector3.Distance(at[side], kept[side]) < 1e-3f * unit) continue;
                (from[side], to[side], way[side], takes[side], last) = (at[side], kept[side], 0f, .3f, side);
                break;
            }
            return;
        }
        var goes = -1;
        var most = (still < .25f ? Far : held ? Lean : Tidy) * unit;
        for(var i = 0; i < 2; i++) {
            var side = i == 0 ? 1 - last : last;                                    // (the other one first)
            if(side == free || way[side] < 1f) continue;
            var behind = Vector3.Distance(at[side], shift);
            if(behind > most + (goes >= 0 ? .04f * unit : 0f)) (goes, most) = (side, behind);
        }
        if(goes < 0) {
            // (right back where it started: as if nothing had been)
            if(shift.Length() < 1e-3f * unit && still > .3f) for(var side = 0; side < 2; side++) if(way[side] >= 1f && at[side].Length() < Tidy * unit) at[side] *= at[side].Length() < 1e-3f * unit ? 0f : MathF.Exp(-dt * 8f);
            return;
        }
        (from[goes], way[goes], last) = (at[goes], 0f, goes);
        takes[goes] = Math.Clamp(.34f - .10f * fast, .15f, .34f);
    }
}
