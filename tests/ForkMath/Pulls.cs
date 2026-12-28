using System;
using System.Numerics;
using GrabbySlappy;

/// <summary>A body pulled about by its head, its chest, a shoulder, its hips: does it go where it's taken, by joints that could, and come back after.</summary>
internal static class Pulls {
    private static readonly Vector3[] Rest = { new(0, .93f, 0), new(0, 1.02f, -.01f), new(0, 1.13f, -.02f), new(0, 1.26f, -.03f), new(0, 1.42f, -.01f), new(0, 1.50f, .01f) };
    private static readonly Vector3 Face = new(0, 1.60f, .11f), Shoulder = new(.15f, 1.36f, -.02f), Breast = new(0, 1.25f, .10f);
    private const float Deg = MathF.PI / 180f;

    public static void Run(Action<bool, string> Is, Random random) {
        BodyPull.Pull At(int end, Vector3 rest, Vector3 to, float quick = 22f) => new() { End = end, Rest = rest, To = to, Quick = quick, On = true };
        static float Angle(Quaternion q) => 2f * MathF.Acos(Math.Clamp(MathF.Abs(q.W), 0f, 1f)) / Deg;
        var say = "";
        foreach(var (what, end, held, by) in new[] {
            ("a head 5 cm ahead", BodyPull.Head, Face, new Vector3(0, 0, .05f)), ("...20 cm ahead", BodyPull.Head, Face, new(0, -.02f, .20f)), ("...60 cm ahead", BodyPull.Head, Face, new(0, -.05f, .60f)),
            ("...20 cm back", BodyPull.Head, Face, new(0, 0, -.20f)), ("...25 cm aside", BodyPull.Head, Face, new(.25f, -.03f, 0)), ("...35 cm down", BodyPull.Head, Face, new(0, -.35f, .20f)), ("...80 cm down", BodyPull.Head, Face, new(0, -.80f, .35f)),
            ("...turned aside", BodyPull.Head, Face, new(.09f, 0, -.03f)), ("a chest 15 cm ahead", BodyPull.Chest, Breast, new(0, 0, .15f)), ("a shoulder 20 cm ahead", BodyPull.Chest, Shoulder, new(-.03f, -.02f, .20f)), ("hips 15 cm aside", BodyPull.Hips, new(.12f, .95f, 0), new(.15f, 0, 0)),
            ("...20 cm down", BodyPull.Whole, new(.08f, .9f, 0), new(0, -.20f, 0)) }) foreach(var unit in new[] { 1f, .8f }) foreach(var turned in new[] { 0f, 137f }) {
            var faces = Quaternion.CreateFromAxisAngle(Vector3.UnitY, turned * Deg);
            Vector3 On(Vector3 v) => Vector3.Transform(v, faces) * unit;
            var rest = Array.ConvertAll(Rest, On);
            var body = new BodyPull(); var feet = new FeetAfter();
            var pulls = new[] { At(end, On(held), On(held + by)) };
            float most = 0, over = 0; var last = On(held);
            for(var i = 0; i < 240; i++) {
                body.Step(1f / 60, rest, faces, pulls, unit, .5f, true, feet.Middle); feet.Step(1f / 60, body.Shift, body.ShiftSpeed, unit, true);
                var now = body.Now(rest, end, On(held));
                most = MathF.Max(most, Vector3.Distance(now, last)); last = now;
                over = MathF.Max(over, Vector3.Dot(now - On(held + by), Vector3.Normalize(On(by))) / unit);
            }
            var off = Vector3.Distance(last, On(held + by)) / unit;
            Is(off < .02f, $"{what}: there ({off * 100:0.0} cm off, size {unit})");
            Is(most < .16f && over < .06f, $"{what}: not thrown ({most * 1000:0} mm a frame, {over * 1000:0} mm past it)");
            Is(!body.Still, "held, it's not done");
            if(unit == 1f && turned == 0f) say += $"\n    {what}: hips {Angle(body.Turn(0)):0}, back {Angle(body.Turn(1)) + Angle(body.Turn(2)) + Angle(body.Turn(3)):0}, neck {Angle(body.Turn(4)):0}, head {Angle(body.Turn(5)):0} deg, moved <{body.Shift.X * 100:0}, {body.Shift.Y * 100:0}, {body.Shift.Z * 100:0}> cm, the feet {feet.Middle.Length() * 100:0}";
            // (let go: back, past it a little, and still - nothing left of it)
            pulls[0].On = false;
            var frames = 0; var fast = 0f; last = body.Now(rest, end, On(held));
            for(; frames < 600 && !body.Still; frames++) { body.Step(1f / 60, rest, faces, pulls, unit, .5f, true); var now = body.Now(rest, end, On(held)); fast = MathF.Max(fast, Vector3.Distance(now, last)); last = now; }
            Is(body.Still && frames < 420 && Vector3.Distance(last, On(held)) < .002f, $"{what}: back again after {frames / 60f:0.0} s");
            Is(fast < .07f, $"{what}: let go, it swings back, no snap ({fast * 1000:0} mm a frame)");
            for(var j = 0; j < BodyPull.Joints; j++) Is(Angle(body.Turn(j)) < .01f, "every joint as it was");
        }
        Console.WriteLine("pulled:" + say);
        // dragged off by the head at a walk: the feet come after, one at a time, the hips never far from over them
        {
            var body = new BodyPull(); var feet = new FeetAfter();
            var pulls = new[] { At(BodyPull.Head, Face, Face) };
            float worst = 0, slid = 0; int steps = 0, both = 0; var were = new Vector3[2]; var up = new bool[2];
            for(var i = 0; i < 800; i++) {
                var t = i / 60f;
                pulls[0].To = Face + new Vector3(0, -.05f, t < 2 ? 1.2f * t : 2.4f); pulls[0].ToSpeed = new(0, 0, t < 2 ? 1.2f : 0);
                if(i == 420) pulls[0].On = false;
                body.Step(1f / 60, Rest, Quaternion.Identity, pulls, 1f, .5f, true, feet.Middle);
                feet.Step(1f / 60, body.Shift, body.ShiftSpeed, 1f, pulls[0].On);
                for(var side = 0; side < 2; side++) {
                    var foot = feet.Foot(side, 1f); var lifted = foot.Y > 1e-5f;
                    if(!lifted && !up[side]) slid = MathF.Max(slid, Vector3.Distance(foot, were[side])); else if(lifted && !up[side]) steps++;
                    (were[side], up[side]) = (foot, lifted);
                    if(t < 7) worst = MathF.Max(worst, Vector3.Distance(foot with { Y = 0 }, body.Shift with { Y = 0 }));
                }
                if(up[0] && up[1]) both++;
            }
            Is(MathF.Abs(body.Shift.Z) < .02f && feet.Home, $"walked back to their place after ({body.Shift.Z * 100:0.0} cm, home {feet.Home})");
            Is(steps is >= 8 and <= 34, $"{steps} steps"); Is(slid < .004f, $"no sliding on the floor ({slid * 1000:0.0} mm a frame)"); Is(worst < .55f, $"the hips never {worst * 100:0} cm from a foot"); Is(both < 60, $"both feet up {both} frames");
            Console.WriteLine($"dragged 2.4 m by the head and let go: {steps} steps there and back, a foot {worst * 100:0} cm behind at most");
        }
        // anything at all: pulled anywhere, by two hands, in any frame time, stood or sat - never past its joints, never nonsense
        for(var run = 0; run < 60; run++) {
            var body = new BodyPull(); var feet = new FeetAfter(); var limb = new LimbPull();
            var pulls = new BodyPull.Pull[random.Next(1, 4)];
            var stands = random.Next(3) > 0;
            for(var i = 0; i < 200; i++) {
                float R() => (float)random.NextDouble() * 2 - 1;
                if(i % 25 == 0) for(var p = 0; p < pulls.Length; p++) {
                    var end = random.Next(-1, 6);
                    pulls[p] = At(end, end < 0 ? Rest[0] : Rest[end] + new Vector3(R(), R(), R()) * .15f, new Vector3(R(), 1f + R(), R()) * (random.Next(8) == 0 ? 50f : 1.5f), 6f + 34f * (float)random.NextDouble());
                    pulls[p].On = random.Next(4) > 0;
                }
                var dt = random.Next(20) == 0 ? .1f : .002f + .03f * (float)random.NextDouble();
                body.Step(dt, Rest, Quaternion.CreateFromAxisAngle(Vector3.UnitY, run), pulls, 1f, (float)random.NextDouble(), stands, feet.Middle);
                feet.Step(dt, body.Shift, body.ShiftSpeed, 1f, true, random.Next(-1, 2));
                Is(float.IsFinite(body.Shift.Length()) && MathF.Abs(body.Shift.X) <= BodyPull.AlongMost + .001f && body.Shift.Y >= -BodyPull.DownMost - .001f && body.Shift.Y <= BodyPull.UpMost + .001f, "as far as it goes, no further");
                if(!stands) Is(body.Shift.Length() < 1e-5f && Angle(body.Turn(0)) < .01f, "sat down, the hips stay");
                float[] ends = { 112, 34, 36, 38, 60, 55 };
                for(var j = 0; j < BodyPull.Joints; j++) Is(Angle(body.Turn(j)) < ends[j], $"no joint past its end ({j}: {Angle(body.Turn(j)):0})");
                Is(float.IsFinite(feet.Foot(0, 1f).Length() + feet.Foot(1, 1f).Length()), "feet somewhere");
            }
            foreach(ref var p in pulls.AsSpan()) p.On = false;
            for(var i = 0; i < 900 && !body.Still; i++) body.Step(1f / 60, Rest, Quaternion.CreateFromAxisAngle(Vector3.UnitY, run), pulls, 1f, .5f, stands);
            Is(body.Still, "let go of, it comes to rest");
        }
        // a limb: drawn after the hand; let go, it swings through - its elbow never the wrong way
        {
            var limb = new LimbPull(); limb.Start(Vector3.Zero);
            for(var i = 0; i < 90; i++) limb.Step(1f / 60, new(.3f, 0, 0), default, 22f);
            Is(Vector3.Distance(limb.At, new(.3f, 0, 0)) < .003f, "a limb where it's taken");
            for(var i = 0; i < 20; i++) limb.Turned(1f / 60, new(1.2f, 0, .2f), new(.9f, 0, 0));
            float past = 0, bent = 9; var frames = 0;
            while(frames < 600 && limb.Fall(1f / 60, .8f)) { past = MathF.Min(past, limb.Upper.X); bent = MathF.Min(bent, limb.Bend.X); frames++; }
            Is(past is < -.10f and > -.8f && bent > -.01f && frames is > 40 and < 400, $"swings through ({-past / Deg:0} deg) and rests after {frames / 60f:0.0} s, its elbow {bent / Deg:0.0} at least"); Is(!limb.On, "...and it's done");
            for(var i = 0; i < 400; i++) { var by = new Vector3((float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f, (float)random.NextDouble() - .5f) * 5f; Is(by.Length() > 3.1f || Vector3.Distance(BodyMath.TurnBy(BodyMath.TurnOf(by)), by) < 1e-3f, "a turn as a vector and back"); }
            limb.Start(new(1, 0, 0)); limb.Speed = new(1, 0, 0); limb.Within(Vector3.Zero, .1f, .5f); Is(MathF.Abs(limb.At.X - .5f) < 1e-5f && limb.Speed.X <= 0, "no further than it's long");
        }
    }
}
