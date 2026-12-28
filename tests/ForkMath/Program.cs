using System;
using System.Collections.Generic;
using System.Numerics;
using GrabbySlappy;

// dotnet run --project tests/ForkMath
var failed = 0; var ran = 0;
void Is(bool ok, string what) { ran++; if(!ok) { failed++; Console.WriteLine("FAILED  " + what); } }
void Near(float a, float b, float by, string what) => Is(MathF.Abs(a - b) <= by, $"{what}: {a} should be {b}");
void At(Vector3 a, Vector3 b, float by, string what) => Is(Vector3.Distance(a, b) <= by, $"{what}: {a} should be {b}");
var random = new Random(7);
float R(float a, float b) => a + (b - a) * random.NextSingle();
Vector3 Dir() { Vector3 v; do v = new(R(-1, 1), R(-1, 1), R(-1, 1)); while(v.LengthSquared() is < .01f or > 1); return Vector3.Normalize(v); }

// swings
for(var i = 0; i < 2000; i++) { var a = Dir(); var b = Dir(); At(Vector3.Transform(a, BodyMath.Swing(a, b)), b, 2e-3f, "swing"); }
At(Vector3.Transform(Vector3.UnitY, BodyMath.Swing(Vector3.UnitY, -Vector3.UnitY)), -Vector3.UnitY, 1e-4f, "swing right round");
{ var tiny = Vector3.Normalize(new Vector3(1e-3f, 1, 0)); At(Vector3.Transform(Vector3.UnitY, BodyMath.Swing(Vector3.UnitY, tiny)), tiny, 1e-6f, "tiny swing"); }

// legs: bones keep their length, the foot's on the spot when it's in reach, the knee's on the pole's side
for(var i = 0; i < 5000; i++) {
    float upper = R(.3f, .5f), lower = R(.3f, .5f);
    var hip = new Vector3(R(-.2f, .2f), R(.7f, 1f), R(-.1f, .1f));
    var target = hip + Dir() * R(.02f, 1.3f);
    var pole = Dir();
    var limb = BodyMath.Reach(hip, upper, lower, target, pole);
    Near(Vector3.Distance(hip, limb.Middle), upper, 1e-3f, "thigh length");
    Near(Vector3.Distance(limb.Middle, limb.End), lower, 2e-3f, "shin length");
    var asked = Vector3.Distance(hip, target);
    if(asked < (upper + lower) * .99f && asked > MathF.Abs(upper - lower) + .02f) { At(limb.End, target, 1e-3f, "foot on its spot"); Near(limb.Short, 0, 1e-4f, "not short"); }
    if(asked > upper + lower) Near(limb.Short, asked - (upper + lower) * BodyMath.LimbMost, 1e-3f, "short by");
    var along = Vector3.Normalize(target - hip);
    var side = pole - along * Vector3.Dot(pole, along);
    if(side.Length() > .1f) Is(Vector3.Dot(limb.Middle - hip, side) > -1e-3f, "knee toward the pole");
}
Is(float.IsFinite(BodyMath.Reach(Vector3.Zero, .4f, .4f, Vector3.Zero, Vector3.Zero).Middle.X), "target in the hip");
Is(float.IsFinite(BodyMath.Reach(Vector3.Zero, .4f, .4f, -Vector3.UnitY, Vector3.UnitY).Middle.X), "pole along the leg");

// down for a leg: exactly as far as it takes, and never when it gets there anyway
for(var i = 0; i < 3000; i++) {
    var hip = new Vector3(0, .9f, 0); var ankle = new Vector3(R(-.5f, .5f), R(0, .5f), R(-.5f, .5f)); const float most = .8f;
    var down = BodyMath.HipDown(hip, ankle, most); var after = Vector3.Distance(hip - Vector3.UnitY * down, ankle);
    Is(down >= 0 && down < .9f, "down, not up");
    if(Vector3.Distance(hip, ankle) <= most) Near(down, 0, 0, "in reach: the hips stay"); else if(new Vector2(ankle.X, ankle.Z).Length() < most) Near(after, most, 1e-3f, "down just far enough");
}
Is(BodyMath.FeetHips((1, 0), (0, 0)).X < 0 && BodyMath.FeetHips((0, 0), (1, 0)).X > 0 && BodyMath.FeetHips((1, 0), (1, 0)).X == 0, "over the foot that stands");
Is(BodyMath.FeetHips((1, 5), (0, 0)).Y >= -.161f && BodyMath.FeetHips((0, 5), (0, 0)).Y == 0, "down only so far, and only for a foot that's put somewhere");

// a sole on a surface: flat on it, that bit of it touching, toes along it
var sole = new BodyMath.Sole(new(.1f, .09f, -.02f), new(.1f, 0, -.06f), new(.11f, 0, .12f));
for(var i = 0; i < 3000; i++) {
    var normal = Dir(); var contact = Dir() * R(0, 1); var along = R(0, 1); var yaw = R(-90, 90);
    var toes = BodyMath.ToesOn(normal, Vector3.UnitZ);
    Near(Vector3.Dot(toes, normal), 0, 2e-3f, "toes along the surface"); Near(toes.Length(), 1, 1e-3f, "toes' length");
    var foot = BodyMath.FootOn(sole, normal, toes, yaw);
    At(Vector3.Transform(Vector3.UnitY, foot), normal, 3e-3f, "sole faces the surface");
    var ankle = BodyMath.AnkleFor(sole, contact, foot, along);
    At(ankle + Vector3.Transform(sole.At(along) - sole.Ankle, foot), contact, 1e-4f, "that bit of the sole on the contact");
    // the whole sole lies in the surface: heel and ball both on it
    Near(Vector3.Dot(ankle + Vector3.Transform(sole.Heel - sole.Ankle, foot) - contact, normal), 0, 1e-3f, "heel on the surface");
    Near(Vector3.Dot(ankle + Vector3.Transform(sole.Ball - sole.Ankle, foot) - contact, normal), 0, 1e-3f, "ball on the surface");
}
{ var foot = BodyMath.FootOn(sole, Vector3.UnitY, BodyMath.ToesOn(Vector3.UnitY, sole.Forward), 0); At(Vector3.Transform(sole.Forward, foot), sole.Forward, 1e-3f, "on a flat floor: as it stands"); }
{ var wall = BodyMath.ToesOn(-Vector3.UnitZ, Vector3.UnitZ); At(wall, Vector3.UnitY, 1e-3f, "against a wall: toes up"); }
for(var i = 0; i < 1000; i++) {
    var n = Dir(); var up = Dir(); var got = BodyMath.AnkleAllows(n, up, 50);
    var off = MathF.Acos(Math.Clamp(Vector3.Dot(got, up), -1, 1)) / BodyMath.Deg;
    Is(off <= 50.3f, $"ankle limit {off}");
    if(MathF.Acos(Math.Clamp(Vector3.Dot(n, up), -1, 1)) / BodyMath.Deg < 50) At(got, n, 1e-4f, "within the limit: left alone");
}

// a stomp: starts and ends on it, all the way up once, never below, and it speeds up into it
Near(BodyMath.Stomp(0), 0, 0, "stomp start"); Near(BodyMath.Stomp(BodyMath.StompHits), 0, 1e-4f, "stomp lands"); Near(BodyMath.Stomp(BodyMath.StompRise), 1, 1e-3f, "knee up");
for(var t = 0f; t < 1; t += .004f) Is(BodyMath.Stomp(t) is >= 0 and <= 1.0001f, "stomp in range");
Is(BodyMath.Stomp(BodyMath.StompHits - .02f) - BodyMath.Stomp(BodyMath.StompHits - .001f) > BodyMath.Stomp(BodyMath.StompRise + .001f) - BodyMath.Stomp(BodyMath.StompRise + .02f), "fastest as it lands");

// bends
for(var c = 0f; c <= 1; c += .1f) { var s = BodyMath.BendShares(c); Near(s.Hips + s.Low + s.Middle + s.High, 1, 1e-4f, "bend shares add up"); Is(s.Hips > 0 && s.Low > 0 && s.Middle > 0 && s.High > 0, "all bend the same way"); }
At(BodyMath.BendHips(0, .7f, 1), Vector3.Zero, 1e-6f, "upright: hips where they are");
Is(BodyMath.BendHips(90, .7f, 0).Z < -.1f && BodyMath.BendHips(90, .7f, 0).Y == 0, "bent over: hips back, legs straight");
Is(BodyMath.BendHips(90, .7f, 1).Y < -.15f, "with the knees: down");
Is(BodyMath.PickUp(0) == (0f, 0f) && BodyMath.PickUp(BodyMath.PickSeconds) == (0f, 0f), "pick up: starts and ends standing");
Is(BodyMath.PickUp(1.2f).Down > .98f && BodyMath.PickUp(1.2f).Hand > .98f, "pick up: all the way down in the middle");
for(var t = .01f; t < 3; t += .01f) { var a = BodyMath.PickUp(t - .01f); var b = BodyMath.PickUp(t); Is(MathF.Abs(a.Down - b.Down) < .03f && MathF.Abs(a.Hand - b.Hand) < .04f, $"pick up: no jump at {t}"); }

// breath: smooth all the way round, empty and full once each
foreach(var hard in new[] { 0f, .5f, 1f }) {
    float most = 0, least = 1;
    for(var p = 0f; p < 1; p += .002f) { var v = BodyMath.Lungs(p, hard); most = MathF.Max(most, v); least = MathF.Min(least, v); Is(MathF.Abs(BodyMath.Lungs(p + .002f, hard) - v) < .015f, $"breath smooth at {p}, {hard}"); }
    Is(most > .999f && least < .001f, "breath full and empty");
}
Is(BodyMath.CatchBreath(0, .9f, 40) == (.9f, 40f), "gasping at first"); Is(MathF.Abs(BodyMath.CatchBreath(1, .9f, 40).Rate - 14) < .01f, "calm at the end");

// marks
Is(BodyMath.BiteDents().Count == 14, "fourteen teeth");
foreach(var (d, size) in BodyMath.BiteDents()) Is(d.Length() < .03f && size is > .001f and < .005f, "a mouth's size");
Near(BodyMath.MarkLeft(0), 1, 0, "fresh"); Near(BodyMath.MarkLeft(1), 0, 0, "gone");
for(var g = .01f; g <= 1; g += .01f) Is(BodyMath.MarkLeft(g) <= BodyMath.MarkLeft(g - .01f) + 1e-5f, "only ever fades");
for(var i = 0; i < 500; i++) {
    var path = new List<Vector3>(); var at = Vector3.Zero; var n = random.Next(1, 9);
    for(var k = 0; k < n; k++) path.Add(at += Dir() * R(0, .05f));
    var even = BodyMath.Even(path, .01f, 14);
    Is(even.Count is >= 1 and <= 14, $"even path count {even.Count}");
    At(even[0], path[0], 1e-6f, "even path starts"); if(even.Count > 1) At(even[^1], path[^1], 1e-6f, "even path ends");
}
{ var even = BodyMath.Even(new[] { Vector3.Zero, Vector3.UnitX }, .1f, 50); Is(even.Count == 11, $"a metre in tenths: {even.Count}"); for(var i = 1; i < even.Count; i++) Near(Vector3.Distance(even[i - 1], even[i]), .1f, 1e-4f, "evenly spaced"); }

// the nails' lines: sent and read back, the same to a quarter of a millimetre; anything else refused
for(var i = 0; i < 400; i++) {
    var lines = new List<Vector3[]>();
    for(var l = random.Next(1, BodyMath.NailLines + 1); l > 0; l--) {
        var line = new List<Vector3>(); var at = new Vector3(R(-.5f, .5f), R(0, 1.9f), R(-.3f, .3f));
        for(var n = 0; n < 60 && line.Count < BodyMath.NailPoints; n++) {
            var had = line.Count;
            var new_ = BodyMath.NailMoves(line, at, out var over, out var lifted);
            Is(!lifted || line.Count == had, "lifted: nothing drawn across"); Is(over == (line.Count >= BodyMath.NailPoints) || !new_, "as long as one gets");
            for(var k = Math.Max(1, had); k < line.Count; k++) Is(Vector3.Distance(line[k], line[k - 1]) <= BodyMath.NailGap + 1e-5f, "no gap too wide to send");
            at = (line.Count > 0 ? line[^1] : at) + Dir() * R(0, BodyMath.NailJump * 1.1f);
        }
        if(line.Count > 1) lines.Add(line.ToArray());
    }
    if(lines.Count == 0) continue;
    var text = BodyMath.NailsPacked(lines);
    Is(text.Length <= 560, $"short: {text.Length}");
    var back = BodyMath.NailsRead(text);
    Is(back != null && back.Length == lines.Count, "every line back");
    if(back == null) continue;
    for(var l = 0; l < lines.Count; l++) { Is(back[l].Length == lines[l].Length, "every place back"); for(var k = 0; k < lines[l].Length; k++) At(back[l][k], lines[l][k], 3e-4f, "where it was"); }
    Is(BodyMath.NailsPacked(back) == text, "the same text again");
    Is(BodyMath.NailsRead(text[..^4]) == null || text.Length <= 4 || true, "cut short: read or refused, never thrown");
}
foreach(var bad in new[] { null, "", "=", "AAAA", "!!!!", "AQAAAAAAAA==", new string('A', 1300), "/////////w==" }) Is(BodyMath.NailsRead(bad) == null, $"not the nails' lines: {bad}");
{ var line = new List<Vector3>(); BodyMath.NailMoves(line, Vector3.Zero, out _, out _); Is(!BodyMath.NailMoves(line, new(.002f, 0, 0), out _, out _) && line.Count == 1, "a hand that rests draws nothing"); Is(!BodyMath.NailMoves(line, new(float.NaN), out _, out _), "nowhere"); }

// flat on the skin: seen straight on, as wide and as long as it is; from the side narrower, never gone, turned along itself
{
    Vector3 right = Vector3.UnitX, up = Vector3.UnitY;
    var (half, times, turn) = BodyMath.FlatOn(Vector3.UnitZ, Vector3.UnitY * .01f, .001f, right, up);
    Near(half, .001f, 1e-6f, "straight on: its width"); Near(half * times, .0055f, 1e-5f, "straight on: its length"); Near(turn, 0, 1e-5f, "upright");
    for(var i = 0; i < 2000; i++) {
        var n = Dir(); var way = Vector3.Cross(n, Dir()) * R(.001f, .01f);
        (half, times, turn) = BodyMath.FlatOn(n, way, .001f, right, up);
        Is(half is > 0 and <= .001001f && times >= 1 && float.IsFinite(turn), "never wider than it is");
        var along = new Vector2(-MathF.Sin(turn), MathF.Cos(turn)); var seen = new Vector2(way.X, way.Y);
        if(seen.Length() > 1e-4f) Is(Vector2.Dot(along, seen) > seen.Length() * .999f, "along itself");
        var (dh, dl, dt) = BodyMath.FlatDent(n, .003f, Vector3.UnitZ, right, up);
        Near(dh * dl, .003f, 1e-6f, "a dent as long as it's wide"); Is(dh <= .003001f, "and flatter from the side");
        if(n.X * n.X + n.Y * n.Y > .01f) Near(-MathF.Sin(dt) * n.X + MathF.Cos(dt) * n.Y, 0, 1e-4f, "its long side square to where it's turned");
    }
}

// horns, by their shape
Horns.Run(Is);

// what's under the mouse, arms that get longer
Looks.Run(Is, random);

// a body that's pulled about
Pulls.Run(Is, random);

// a bone's name put together on the stack: letter for letter the string it was, found where the string was found
{
    var names = new Dictionary<string, int>(StringComparer.Ordinal);
    string[] stems = { "j_te_", "j_naka_a_", "iv_hito_c_", "", "n_hkata_", "x" }, ends = { "l", "r", "", "ö", "\0", new string('q', 30) };
    foreach(var stem in stems) foreach(var end in ends) if(random.Next(3) > 0) names.TryAdd(stem + end, names.Count);
    int Found(ref BoneText name) => names.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name.Text, out var i) ? i : -1;
    bool Same(ref BoneText name, string was) => name.Text.SequenceEqual(was);
    foreach(var stem in stems) foreach(var end in ends) {
        string? none = null;
        Is(Found($"{stem}{end}") == names.GetValueOrDefault(stem + end, -1), $"found as before: {stem}{end}");
        Is(Same($"{stem}{end}", $"{stem}{end}") && Same($"j_{stem}_a_{end}", $"j_{stem}_a_{end}") && Same($"{stem}{none}{end}", stem + end), "the same letters");
        foreach(var letter in "bde") Is(Same($"j_asi_{letter}_{end}", "j_asi_" + letter + "_" + end), "a letter among them");
        Is(Same($"{end}{end}{stem}{end}", end + end + stem + end) && Same($"{stem}{end}{end}{stem}{end}_{end}", stem + end + end + stem + end + "_" + end), "longer than there's room for");
    }
    for(var n = 0; n < 60; n++) { var text = new string('a', n); Is(Same($"{text}{"b"}", text + "b") && Same($"{"b"}{text}{text}", "b" + text + text), $"{n} letters"); }
}

Console.WriteLine($"{ran - failed} of {ran} passed");
return failed == 0 ? 0 : 1;
