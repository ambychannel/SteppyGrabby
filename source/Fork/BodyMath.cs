using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>
/// The arithmetic behind the fork's poses: no game types, no state. Kept apart so tests/ForkMath can run it without the game.
/// Axes are the skeleton's model space: +X the character's left, +Y up, +Z forward. Angles in degrees unless said.
/// </summary>
internal static class BodyMath {
    internal const float Deg = MathF.PI / 180f;

    internal static Vector3 Unit(Vector3 v, Vector3 otherwise) {
        var length = v.Length();
        return length > 1e-6f && float.IsFinite(length) ? v / length : otherwise;
    }

    internal static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }

    /// <summary>How much of the way to go this frame, whatever the frame rate.</summary>
    internal static float Ease(float dt, float speed) => 1f - MathF.Exp(-Math.Max(dt, 0f) * speed);

    /// <summary>The shortest turn that takes one direction onto another. Exact for small angles too, and defined when they're opposite.</summary>
    internal static Quaternion Swing(Vector3 from, Vector3 to) {
        from = Unit(from, Vector3.UnitY);
        to = Unit(to, Vector3.UnitY);
        var dot = Vector3.Dot(from, to);
        if(dot < -0.99999f) {
            var side = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Unit(side, Vector3.UnitZ), MathF.PI);
        }
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1f + dot));
    }

    /// <summary>A turn as a vector - round what, how far - the short way; and back.</summary>
    internal static Vector3 TurnBy(Quaternion q) {
        q = Quaternion.Normalize(q);
        if(q.W < 0f) q = Quaternion.Negate(q);
        var round = new Vector3(q.X, q.Y, q.Z);
        var sin = round.Length();
        return sin < 1e-6f || !float.IsFinite(sin) ? Vector3.Zero : round * (2f * MathF.Atan2(sin, q.W) / sin);
    }
    internal static Quaternion TurnOf(Vector3 by) {
        var angle = by.Length();
        return angle < 1e-6f || !float.IsFinite(angle) ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(by / angle, angle);
    }

    // ---------------------------------------------------------------- a leg (or an arm)

    /// <summary>Where a limb's middle and end joints go. Short: how far the end stays from what was asked, in the same units.</summary>
    internal readonly record struct Limb(Vector3 Middle, Vector3 End, float Short);

    internal const float LimbMost = 0.9995f;     // (never quite straight: there'd be no telling which way it bends)

    /// <summary>A two-bone limb reaching for a point. The middle joint bends toward <paramref name="pole"/>. The bones keep their lengths.</summary>
    internal static Limb Reach(Vector3 root, float upper, float lower, Vector3 target, Vector3 pole) {
        var line = target - root;
        var asked = line.Length();
        var along = Unit(line, -Vector3.UnitY);
        var far = Math.Clamp(asked, MathF.Abs(upper - lower) + 0.004f * (upper + lower), (upper + lower) * LimbMost);
        var outward = pole - along * Vector3.Dot(pole, along);
        if(outward.LengthSquared() < 1e-8f) outward = Vector3.Cross(along, MathF.Abs(along.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
        outward = Unit(outward, Vector3.UnitZ);
        var bend = MathF.Acos(Math.Clamp((upper * upper + far * far - lower * lower) / (2f * upper * far), -1f, 1f));
        var middle = root + (along * MathF.Cos(bend) + outward * MathF.Sin(bend)) * upper;
        return new(middle, root + along * far, MathF.Max(0f, asked - far));
    }

    /// <summary>How much longer an arm gets for something that far off, in its own lengths. It starts a little before it's straight and straightens out
    /// bit by bit from there: an arm that's all but straight throws its elbow about.</summary>
    internal static float ArmGrows(float far) {
        const float from = .9f, over = 1f - from;
        return far <= from ? 0f : MathF.Max(0f, far / (1f - over * MathF.Exp(-(far - from) / over)) - 1f);
    }

    // ---------------------------------------------------------------- a foot on a surface

    /// <summary>
    /// A shoe's sole at rest: the ankle, and the heel and the ball of the foot where they touch the floor (model space).
    /// </summary>
    internal readonly record struct Sole(Vector3 Ankle, Vector3 Heel, Vector3 Ball) {
        internal Vector3 At(float along) => Vector3.Lerp(Heel, Ball, Math.Clamp(along, 0f, 1f));
        internal Vector3 Forward { get { var f = Ball - Heel; f.Y = 0f; return Unit(f, Vector3.UnitZ); } }
    }

    /// <summary>
    /// Which way the toes point on a surface facing <paramref name="normal"/>: ahead, as far as the surface allows.
    /// On an upright one there's no ahead left, so they point up it.
    /// </summary>
    internal static Vector3 ToesOn(Vector3 normal, Vector3 ahead) {
        var flat = ahead - normal * Vector3.Dot(ahead, normal);
        var up = Vector3.UnitY - normal * normal.Y;
        var steep = Smooth((MathF.Abs(Vector3.Dot(ahead, normal)) - 0.5f) / 0.4f);
        return Unit(flat * (1f - steep) + up * steep, Unit(Vector3.Cross(Vector3.UnitX, normal), Vector3.UnitZ));
    }

    /// <summary>A surface's facing, brought within reach of an ankle: no further than <paramref name="most"/> degrees off the way the leg comes from.</summary>
    internal static Vector3 AnkleAllows(Vector3 normal, Vector3 toHip, float most) {
        normal = Unit(normal, Vector3.UnitY);
        toHip = Unit(toHip, Vector3.UnitY);
        var off = MathF.Acos(Math.Clamp(Vector3.Dot(normal, toHip), -1f, 1f));
        var limit = most * Deg;
        if(off <= limit) return normal;
        return Unit(Vector3.Transform(normal, Quaternion.Slerp(Quaternion.Identity, Swing(normal, toHip), (off - limit) / off)), normal);
    }

    /// <summary>The foot's turn away from how it is at rest: its sole flat on the surface, its toes that way, turned on the spot by <paramref name="yaw"/>.</summary>
    internal static Quaternion FootOn(in Sole sole, Vector3 normal, Vector3 toes, float yaw) {
        var rest = Frame(Vector3.UnitY, sole.Forward);
        normal = Unit(normal, Vector3.UnitY);
        var there = Frame(normal, toes);
        return Quaternion.Normalize(Quaternion.CreateFromAxisAngle(normal, yaw * Deg) * there * Quaternion.Inverse(rest));
    }

    /// <summary>Where the ankle has to be for that bit of the sole to touch there.</summary>
    internal static Vector3 AnkleFor(in Sole sole, Vector3 contact, Quaternion foot, float along) => contact + Vector3.Transform(sole.Ankle - sole.At(along), foot);

    private static Quaternion Frame(Vector3 up, Vector3 forward) {
        forward = Unit(forward - up * Vector3.Dot(forward, up), MathF.Abs(up.Z) < 0.9f ? Unit(Vector3.UnitZ - up * up.Z, Vector3.UnitZ) : Vector3.UnitY);
        var left = Vector3.Cross(up, forward);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(
            left.X, left.Y, left.Z, 0, up.X, up.Y, up.Z, 0, forward.X, forward.Y, forward.Z, 0, 0, 0, 0, 1)));
    }

    internal const float StompRise = 0.30f, StompHits = 0.40f, StompOver = 0.62f;   // (s: the knee all the way up, the sole on it, done)

    /// <summary>How high over its spot a stomping foot is, <paramref name="t"/> seconds in: 0 on it, 1 the knee all the way up.</summary>
    internal static float Stomp(float t) {
        if(t <= 0f || t >= StompHits) return 0f;
        if(t < StompRise) return Smooth(t / StompRise);
        var down = (t - StompRise) / (StompHits - StompRise);
        return 1f - down * down * down;   // (faster and faster, right into it)
    }

    // ---------------------------------------------------------------- bending over

    /// <summary>How a bend is shared up the body: the hips, then the three joints of the back. 1 together.</summary>
    internal static (float Hips, float Low, float Middle, float High) BendShares(float curl) {
        curl = Math.Clamp(curl, 0f, 1f);
        static float Mix(float a, float b, float t) => a + (b - a) * t;
        return (Mix(0.76f, 0.28f, curl), Mix(0.10f, 0.22f, curl), Mix(0.08f, 0.26f, curl), Mix(0.06f, 0.24f, curl));
    }

    /// <summary>
    /// Where the hips go so a bent body doesn't tip over: back as the weight goes forward, and down with the knees.
    /// Parts of the body's size.
    /// </summary>
    internal static Vector3 BendHips(float over, float hipShare, float knees) {
        var forward = MathF.Sin(Math.Clamp(over, -30f, 120f) * hipShare * Deg);
        var bent = Math.Clamp(MathF.Abs(over) / 90f, 0f, 1f);
        return new Vector3(0f, -0.28f * Math.Clamp(knees, 0f, 1f) * Smooth(bent), -0.17f * forward);
    }

    /// <summary>How far down a hip has to come for its leg to get to its ankle: straight down, no further than it takes. 0: it gets there.</summary>
    internal static float HipDown(Vector3 hip, Vector3 ankle, float most) {
        var way = ankle - hip;
        var flat = way.X * way.X + way.Z * way.Z;
        if(way.LengthSquared() <= most * most || flat >= most * most) return 0f;
        return MathF.Max(0f, -way.Y - MathF.Sqrt(most * most - flat));
    }

    /// <summary>Where the hips go for a foot that's up: over the one that stands, and down as far as the leg needs (each at size 1; Needs: HipDown's, from where they'd be without it).</summary>
    internal static Vector3 FeetHips((float Weight, float Needs) left, (float Weight, float Needs) right) {
        var aside = (left.Weight > 0f && right.Weight <= 0f ? -left.Weight : 0f) + (right.Weight > 0f && left.Weight <= 0f ? right.Weight : 0f);
        return new Vector3(0.045f * aside, -Math.Clamp(MathF.Max(left.Needs * left.Weight, right.Needs * right.Weight), 0f, 0.16f), 0f);
    }

    internal const float PickSeconds = 2.6f, PickOver = 100f, PickKnees = 0.95f;

    /// <summary>Picking something up: how far down (0 to 1), and how far the hand has reached for it.</summary>
    internal static (float Down, float Hand) PickUp(float t) {
        if(t <= 0f || t >= PickSeconds) return (0f, 0f);
        var down = Smooth(t / 0.9f) * (1f - Smooth((t - 1.35f) / (PickSeconds - 1.35f)));
        var hand = Smooth((t - 0.35f) / 0.65f) * (1f - Smooth((t - 1.35f) / 0.7f));
        return (down, hand);
    }

    // ---------------------------------------------------------------- breathing

    /// <summary>
    /// How full the lungs are, 0 to 1, that far through a breath (0 to 1). In quicker than out, a rest at the bottom - which hard breathing has no time for.
    /// </summary>
    internal static float Lungs(float phase, float hard) {
        phase -= MathF.Floor(phase);
        hard = Math.Clamp(hard, 0f, 1f);
        var rest = 0.24f * (1f - hard);
        var inhale = 0.40f + 0.06f * hard;
        var exhale = 1f - rest - inhale;
        if(phase < inhale) return Smooth(phase / inhale);
        phase -= inhale;
        return phase < exhale ? 1f - Smooth(phase / exhale) : 0f;
    }

    /// <summary>Getting your breath back: how hard and how fast, <paramref name="t"/> of the way (0 to 1) from gasping to calm.</summary>
    internal static (float Depth, float Rate) CatchBreath(float t, float depth, float rate) {
        var calm = Smooth(t);
        return (depth + (0.18f - depth) * calm, rate + (14f - rate) * calm);
    }

    // ---------------------------------------------------------------- marks

    /// <summary>The dents teeth leave, in metres on the skin (across, up): two arches facing each other. Size: how big each dent is.</summary>
    internal static List<(Vector2 At, float Size)> BiteDents() {
        var dents = new List<(Vector2, float)>(14);
        for(var jaw = 0; jaw < 2; jaw++) {
            var way = jaw == 0 ? 1f : -1f;
            var wide = jaw == 0 ? 0.0215f : 0.0185f;   // (the lower arch is the narrower one)
            for(var i = 0; i < 7; i++) {
                var angle = (i - 3) / 3f * 62f * Deg;
                var canine = MathF.Abs(i - 3) == 2;
                dents.Add((new Vector2(MathF.Sin(angle) * wide, way * (0.0045f + MathF.Cos(angle) * 0.0125f)), canine ? 0.0034f : 0.0027f));
            }
        }
        return dents;
    }

    /// <summary>What painted lips leave, in metres on the skin (across, up): the upper lip with its dip, the lower one, lighter in the creases. Strong: how
    /// much of it came off there.</summary>
    internal static List<(Vector2 At, float Size, float Strong)> LipPrint() {
        var dabs = new List<(Vector2, float, float)>(90);
        const float wide = .0225f, step = .0027f;
        for(var c = -8; c <= 8; c++) {
            var x = c * step + .0005f * MathF.Sin(c * 5.1f);
            var full = MathF.Pow(MathF.Max(1f - x * x / (wide * wide), 0f), .6f);
            // (creased, as lips are: no two of these alike beside each other)
            var crease = .62f + .38f * MathF.Abs(MathF.Sin(c * 2.4f + .7f));
            var bow = 1f - .30f * MathF.Exp(-x * x / (.0032f * .0032f));
            for(var row = 0; row < 3; row++) {
                var high = (row + .5f) / 3f;
                var edge = row == 2 ? .72f : 1f;
                if(full > .12f && (row == 0 || full > .35f)) dabs.Add((new Vector2(x, .0011f + high * .0088f * full * bow), .0029f, crease * edge * .72f));
                if(full > .30f) dabs.Add((new Vector2(x * .92f + .0006f * (row - 1), -.0011f - high * .0098f * full), .0030f, (1.24f - crease * .5f) * .62f * edge));
            }
        }
        return dabs;
    }

    // ---- walked along by a grab

    /// <summary>Where someone's to be against whoever has hold of them: where they were, and on by as much as they're pulled further than they bend.</summary>
    internal static Vector3 GrabSpot(Vector3 was, Vector3 pulled, float bends, float furthest) {
        pulled.Y = was.Y = 0;
        var far = pulled.Length();
        var spot = far > bends ? was + pulled * ((far - bends) / far) : was;
        var off = spot.Length();
        return off > furthest ? spot * (furthest / off) : spot;
    }

    /// <summary>In step with someone: their step taken along with them, what's left closed at a walk - and stood still once it's as good as there.
    /// Goes: on the way there, till it's reached.</summary>
    internal static (Vector3 At, bool Goes) InStep(Vector3 at, Vector3 spot, Vector3 step, float speed, bool goes, float dt) {
        at += step;
        var left = spot - at;
        var far = left.Length();
        goes = far > (goes ? .012f : .07f);
        if(!goes && step.LengthSquared() < 1e-10f || far < 1e-5f) return (at, goes);
        var most = MathF.Min((1.5f + speed * .5f) * dt, far * Ease(dt, 9f) + .3f * dt);
        return (far <= most ? spot : at + left / far * most, goes);
    }

    // ---- slapped red

    internal const float SlapCools = 45f, RedWide = .062f;               // (s: half of it gone; m: how far round the spot it goes)

    /// <summary>What's left of so many slaps on one spot, that many seconds on.</summary>
    internal static float SlapHeat(float heat, float seconds) => heat * MathF.Pow(2f, -MathF.Max(seconds, 0f) / SlapCools);

    /// <summary>How red that makes it, 0 to 1: nothing before that many slaps, all of it at two and a half times as many.</summary>
    internal static float SlapRed(float heat, float after) => Smooth((heat - after + .6f) / (1.5f * after + .6f));

    /// <summary>The patch that goes red, in metres on the skin: soft at its edge.</summary>
    internal static List<(Vector2 At, float Size, float Strong)> RedPatch() {
        var dabs = new List<(Vector2, float, float)>(61);
        // (as a sunflower's seeds lie: evenly, and in no rows to be seen)
        const int many = 72;
        for(var i = 0; i < many; i++) {
            var far = MathF.Sqrt((i + .5f) / many);
            var (y, x) = MathF.SinCos(i * 2.39996f);
            dabs.Add((new Vector2(x, y) * (far * RedWide * .98f), .0165f + .0035f * MathF.Sin(i * 1.7f), 1f - Smooth(far) * .85f));
        }
        return dabs;
    }

    // ---- teeth: how hard, and what gives

    /// <summary>How hard teeth press, the mouse drawn down that far since they went in (0 to 1): a nip by itself, all of it by the end.</summary>
    internal static float BiteHard(float drawn) => .22f + .78f * Math.Clamp(drawn, 0f, 1f);

    /// <summary>How much it bleeds: 0 not at all, up to 1. Tough: how hard a bite that skin takes - 1: whatever comes.</summary>
    internal static float Bleeds(float hard, float tough) => tough >= .995f || hard < tough ? 0f : .25f + .75f * Smooth((hard - tough) / MathF.Max(1f - tough, .05f));

    /// <summary>A trickle of it, how far down it's got (0 to 1 of its length), that many seconds after.</summary>
    internal static float Trickled(float seconds, float bleeds) => 1f - MathF.Exp(-MathF.Max(seconds, 0f) / (7f - 3f * Math.Clamp(bleeds, 0f, 1f)));

    /// <summary>How strong a mark still is, that much of its life gone: full at first, then slowly away.</summary>
    internal static float MarkLeft(float gone) => gone <= 0f ? 1f : gone >= 1f ? 0f : 1f - Smooth((gone - 0.35f) / 0.65f);

    /// <summary>How thick a scratch is that far along it (0 to 1): in quickly, trailing off.</summary>
    internal static float ScratchThick(float along) => MathF.Min(Smooth(along / 0.08f), 0.25f + 0.75f * (1f - Smooth((along - 0.55f) / 0.45f)));

    // ---- what each nail leaves: a line of its own, through places on the skin at rest

    internal const int NailPoints = 16, NailLines = 8;                  // (in one line; lines in one mark)
    private const float NailUnit = 0.00025f;                            // (m: as fine as they're sent)
    internal const float NailStep = 0.008f, NailGap = 0.030f, NailJump = 0.070f;   // (m: a new point; as far apart as two may be; lifted off and put down again)

    /// <summary>Lines of places at rest as one short text: every line how many, where it starts, then each next one's way from the last.</summary>
    internal static string NailsPacked(IReadOnlyList<Vector3[]> lines) {
        var bytes = new List<byte>(256);
        static short Whole(float v) => (short)Math.Clamp(MathF.Round(v / NailUnit), short.MinValue, short.MaxValue);
        var count = 0;
        foreach(var line in lines) {
            if(line.Length < 2 || count++ >= NailLines) continue;
            var n = Math.Min(line.Length, NailPoints);
            bytes.Add((byte)n);
            int x = Whole(line[0].X), y = Whole(line[0].Y), z = Whole(line[0].Z);
            foreach(var v in new[] { x, y, z }) { bytes.Add((byte)v); bytes.Add((byte)(v >> 8)); }
            for(var i = 1; i < n; i++) {
                // (from where it's been put, not where it was: nothing adds up)
                sbyte Off(float to, ref int at) { var by = Math.Clamp((int)MathF.Round(to / NailUnit) - at, -127, 127); at += by; return (sbyte)by; }
                bytes.Add((byte)Off(line[i].X, ref x)); bytes.Add((byte)Off(line[i].Y, ref y)); bytes.Add((byte)Off(line[i].Z, ref z));
            }
        }
        return Convert.ToBase64String(bytes.ToArray());
    }

    /// <summary>...and back. Null: not one of those.</summary>
    internal static Vector3[][]? NailsRead(string? text) {
        if(string.IsNullOrEmpty(text) || text.Length > 1200) return null;
        var bytes = new byte[text.Length];
        if(!Convert.TryFromBase64String(text, bytes, out var length)) return null;
        var lines = new List<Vector3[]>();
        for(var at = 0; at < length;) {
            int n = bytes[at++];
            if(n is < 2 or > NailPoints || at + 6 + (n - 1) * 3 > length || lines.Count >= NailLines) return null;
            int Two() { var v = (short)(bytes[at] | bytes[at + 1] << 8); at += 2; return v; }
            int x = Two(), y = Two(), z = Two();
            var line = new Vector3[n];
            line[0] = new Vector3(x, y, z) * NailUnit;
            for(var i = 1; i < n; i++) {
                x += (sbyte)bytes[at++]; y += (sbyte)bytes[at++]; z += (sbyte)bytes[at++];
                line[i] = new Vector3(x, y, z) * NailUnit;
            }
            lines.Add(line);
        }
        return lines.Count > 0 ? lines.ToArray() : null;
    }

    /// <summary>One nail's line, a new place on it: added once it's far enough on (in pieces when it went a long way in one frame).
    /// False: nothing new. Over: it's as long as one gets. Lifted: too far off to be the same scratch.</summary>
    internal static bool NailMoves(List<Vector3> line, Vector3 to, out bool over, out bool lifted) {
        over = lifted = false;
        if(!float.IsFinite(to.X + to.Y + to.Z)) return false;
        if(line.Count == 0) { line.Add(to); return false; }
        var from = line[^1];
        var went = Vector3.Distance(from, to);
        if(went < NailStep) return false;
        if(went > NailJump) { lifted = true; return false; }
        var pieces = (int)MathF.Ceiling(went / NailGap);
        for(var i = 1; i <= pieces && line.Count < NailPoints; i++) line.Add(Vector3.Lerp(from, to, i / (float)pieces));
        over = line.Count >= NailPoints;
        return true;
    }

    /// <summary>A line with its corners taken off. The ends stay.</summary>
    internal static Vector3[] Eased(IReadOnlyList<Vector3> line) {
        var made = new Vector3[line.Count];
        for(var i = 0; i < made.Length; i++) made[i] = i == 0 || i == made.Length - 1 ? line[i] : (line[i - 1] + line[i] * 2f + line[i + 1]) * .25f;
        return made;
    }

    /// <summary>
    /// A stroke lying flat on a surface, as it's seen: the picture turned to the camera that covers just what it would.
    /// Along: from its one end to the other, half: how wide it is to each side; right and up: the camera's.
    /// Half: how wide the picture is to each side; Long: how many times longer than that it is; Turn: its long side off the camera's up.
    /// </summary>
    internal static (float Half, float Long, float Turn) FlatOn(Vector3 normal, Vector3 along, float half, Vector3 right, Vector3 up) {
        var side = Vector3.Cross(normal, along);
        side = side.LengthSquared() > 1e-14f ? Vector3.Normalize(side) * half : Vector3.Zero;
        float x = Vector3.Dot(along, right), y = Vector3.Dot(along, up), length = MathF.Sqrt(x * x + y * y);
        var turn = length > 1e-5f ? MathF.Atan2(-x, y) : 0f;
        // (how far its side reaches out of that line, on the screen: less and less as the surface turns away)
        var wide = length > 1e-5f ? MathF.Abs(Vector3.Dot(side, right) * y - Vector3.Dot(side, up) * x) / length : half;
        wide = Math.Clamp(wide, half * .38f, half);
        return (wide, MathF.Max(1f, (length * .5f + half * .5f) / MathF.Max(wide, 1e-6f)), turn);
    }

    /// <summary>The same for a round dent: an oval, flatter the more the surface turns away.</summary>
    internal static (float Half, float Long, float Turn) FlatDent(Vector3 normal, float half, Vector3 toEye, Vector3 right, Vector3 up) {
        var seen = Math.Clamp(MathF.Abs(Vector3.Dot(normal, toEye)), .3f, 1f);
        float x = Vector3.Dot(normal, right), y = Vector3.Dot(normal, up);
        return (half * seen, 1f / seen, x * x + y * y > 1e-8f ? MathF.Atan2(y, x) : 0f);   // (long side square to the way it's turned)
    }

    /// <summary>A path through points, evenly spaced, as straight pieces. Ends included.</summary>
    internal static List<Vector3> Even(IReadOnlyList<Vector3> path, float step, int most) {
        var made = new List<Vector3>();
        if(path.Count == 0) return made;
        float all = 0f;
        for(var i = 1; i < path.Count; i++) all += Vector3.Distance(path[i - 1], path[i]);
        if(!(all > 1e-5f) || !float.IsFinite(all)) { made.Add(path[0]); return made; }
        var pieces = Math.Clamp((int)MathF.Ceiling(all / MathF.Max(step, 1e-4f)), 1, Math.Max(most - 1, 1));
        var each = all / pieces;
        made.Add(path[0]);
        float done = 0f, next = each;
        for(var i = 1; i < path.Count; i++) {
            var length = Vector3.Distance(path[i - 1], path[i]);
            while(length > 1e-7f && next <= done + length + 1e-6f && made.Count < pieces) {
                made.Add(Vector3.Lerp(path[i - 1], path[i], Math.Clamp((next - done) / length, 0f, 1f)));
                next += each;
            }
            done += length;
        }
        made.Add(path[^1]);
        return made;
    }
}
