using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;

// What the fork adds to putting hands on someone, on the two bodies of Held.cs: horns held, arms that go anywhere, the very spot that was clicked,
// a hand moved once it's there, and what each nail draws.
unsafe sealed partial class Tests {
    private void Options(bool on) { foreach(var name in new[] { "GripHorns", "FreeReach", "ExactSpot", "HoldHead", "WheelTurns" }) Set(fork, name, on); }
    private void Stands(Someone who, Vector3 at, float facing) {
        (who.At, who.Facing) = (at, facing);
        who.Drawn->Transform.Position = at;
        who.Drawn->Transform.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, facing * Deg);
    }
    private object Hold(int side) => Hands[side]!;
    private bool Off(int side) => Hands[side] is not { } h || (bool)Get(h, "Away") || (bool)Get(h, "Releasing");
    private static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1, 1)) / Deg;

    private void Placed() {
        Options(true);
        Horns();
        Reaches();
        Exact();
        Grabs();
        if(P.GetMethod("ForkLockedToo", All) != null) { Locks(); Prints(); }
        if(P.GetMethod("GrabWalkTakes", All) != null) Walked();
        Moved();
        Nails();
        Sent();
        Costs();
        Reads();
        Options(true);
    }

    private Vector3 HornAt(float t, float x) => World(them, new(x * (.068f + .045f * t), 1.62f + .02f * t - .05f * t * t, .01f - .13f * t));

    private void Horns() {
        foreach(var one in new[] { you, them }) {
            var horns = (Array)Get(one.Cloud, "Horns");
            var on = ((IList)Get(one.Cloud, "Vertices")).Cast<object>().Count(v => (byte)Get(v, "Horn") > 0);
            Is((bool)Get(one.Cloud, "HornsForEars") && (bool)P.GetMethod("HornsForEars", All)!.Invoke(me, new object[] { one.Address })!, "no ears to take hold of there");
            Is(horns.Length == 2 && on > 60, $"two horns read out of the face's model ({horns.Length}, {on} points)");
        }
        Stands(them, new(0, 0, .42f), 180);
        float worstOff = 0, worstWay = 0, worstTip = 0; var held = 0;
        foreach(var side in new[] { 0, 1 }) foreach(var x in new[] { 1f, -1f }) foreach(var t in new[] { .3f, .55f, .8f }) {
            var vertex = Spot(them, (p, n) => Vector3.Distance(World(them, p), HornAt(t, x)));
            Is((byte)Get(((IList)Get(them.Cloud, "Vertices"))[vertex]!, "Horn") > 0, "a point on the horn");
            if(!Grab(them, vertex, side)) { Is(false, "a horn taken hold of"); continue; }
            Frames(90);
            Is(!Off(side) && (bool)Get(Hold(side), "OnHorn"), "still on the horn after a second and a half");
            held++;
            // (the palm beside its middle, as far off it as it's thick and the hand is; the fingers round it, their tips by its surface)
            var palm = Palm(side);
            var best = Enumerable.Range(0, 101).MinBy(i => Vector3.Distance(palm, HornAt(i / 100f, x))) / 100f;
            var away = Vector3.Distance(palm, HornAt(best, x));
            var way = Vector3.Normalize(HornAt(best + .02f, x) - HornAt(best - .02f, x));
            var (face, fingers) = HandWay(side);
            var towards = Vector3.Normalize(HornAt(best, x) - palm);
            worstOff = MathF.Max(worstOff, MathF.Abs(away - HornRound(best)));
            worstWay = MathF.Max(worstWay, MathF.Abs(90 - Angle(Vector3.Transform(fingers, Quaternion.Identity), way)));
            Is(away < HornRound(best) + .032f, "the palm against the horn", away);
            Is(MathF.Abs(best - Math.Clamp(t, .15f, .85f)) < .16f, $"where it was clicked ({t} -> {best})");
            Is(Angle(face, towards) < 40, "the palm toward it", Angle(face, towards));
            Is(MathF.Abs(90 - Angle(fingers, way)) < 28, "the fingers across it", MathF.Abs(90 - Angle(fingers, way)));
            foreach(var f in new[] { "hito", "naka", "kusu" }) {
                var tip = Drawn($"iv_{f}_c_{(side == 0 ? "l" : "r")}");
                var near = Enumerable.Range(-20, 141).Min(i => Vector3.Distance(tip, HornAt(i / 100f, x)));
                worstTip = MathF.Max(worstTip, near - HornRound(best));
                Is(near < HornRound(best) + .045f, "the fingers closed round it", near - HornRound(best));
            }
        }
        Console.WriteLine($"        horns: {held} grips, the palm {worstOff * 1000:0} mm off its surface at most, the fingers {worstWay:0} deg off square to it, their last joints {worstTip * 1000:0} mm off it");

        // slid along it: goes there, and evenly - never a jump
        var from = Spot(them, (p, n) => Vector3.Distance(World(them, p), HornAt(.2f, 1)));
        Is(Grab(them, from, 1), "one horn, to slide along");
        Frames(80);
        var last = Palm(1); var most = 0f;
        foreach(var t in new[] { .3f, .4f, .5f, .6f, .7f, .8f }) {
            Set(Hold(1), "ClickedVertex", Spot(them, (p, n) => Vector3.Distance(World(them, p), HornAt(t, 1)))); Set(Hold(1), "AnchorWheel", float.NaN);
            for(var i = 0; i < 8; i++) { Frames(1); var now = Palm(1); most = MathF.Max(most, Vector3.Distance(now, last)); last = now; }
        }
        Frames(40);
        Is(most < .012f, "slides along a horn without a jump", most);
        Is(Vector3.Distance(Palm(1), HornAt(.8f, 1)) < .06f, "...and gets there", Vector3.Distance(Palm(1), HornAt(.8f, 1)));
        // off it onto the head, and back on: over a moment
        from = Spot(them, (p, n) => Vector3.Distance(World(them, p), HornAt(.4f, 1)));
        var cheek = Spot(them, (p, n) => Vector3.Distance(p, new(.05f, 1.56f, .09f)));
        foreach(var (to, horn) in new[] { (cheek, false), (from, true), (cheek, false) }) {
            Set(Hold(1), "ClickedVertex", to); Set(Hold(1), "AnchorWheel", float.NaN);
            last = Palm(1); most = 0;
            for(var i = 0; i < 60; i++) { Frames(1); var now = Palm(1); most = MathF.Max(most, Vector3.Distance(now, last)); last = now; }
            Is((bool)Get(Hold(1), "OnHorn") == horn, horn ? "round the horn again" : "flat on the cheek");
            Is(most < .045f, "from horn to cheek without a jump", most);
        }
        // your own; and with the option off, laid on it as before
        Is(Grab(you, Spot(you, (p, n) => Vector3.Distance(p, new(.068f + .045f * .5f, 1.62f, -.05f))), 0), "your own horn"); Frames(90); Is(!Off(0) && (bool)Get(Hold(0), "OnHorn"), "your own horn held");
        Set(fork, "GripHorns", false);
        Is(Grab(them, from, 1), "a horn, not to be gripped"); Frames(60); Is(!(bool)Get(Hold(1), "OnHorn") && !Off(1), "...a hand laid on it");
        Set(fork, "GripHorns", true);
    }

    /// <summary>Arms that go anywhere: round behind, too far off, on yourself where no arm has a good way.</summary>
    private void Reaches() {
        float Miss(int side, int vertex) { var (at, out_) = SkinAt(them, vertex); var off = Palm(side) - at; return (off - out_ * Vector3.Dot(off, out_)).Length(); }
        // round to the side of you and behind: as it was, and free
        foreach(var free in new[] { false, true }) {
            Set(fork, "FreeReach", free);
            int tried = 0, on = 0; var worst = 0f;
            foreach(var angle in new[] { -180f, -130f, -90f, -50f, 50f, 90f, 130f }) foreach(var spot in new[] { new Vector3(0, 1.62f, .118f), new(.05f, 1.2f, .1f), new(0, 1.0f, -.1f) }) foreach(var side in new[] { 0, 1 }) {
                Stands(them, Vector3.Transform(new(0, 0, .42f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, angle * Deg)), 180 + angle);
                tried++;
                var vertex = Spot(them, (p, _) => Vector3.Distance(p, spot));
                if(!Grab(them, vertex, side)) { Is(!free, "a free hand always takes hold"); continue; }
                Frames(100);
                if(Off(side)) { Is(!free, "a free hand stays on"); continue; }
                on++;
                worst = MathF.Max(worst, Miss(side, vertex));
            }
            Console.WriteLine($"        all round you: {on} of {tried} hands stayed on {(free ? "free" : "as it was")}, {worst * 1000:0} mm beside their spot at most");
            if(free) Is(on == tried && worst < .03f, "every hand on its spot, wherever they stand", worst);
        }
        // too far off: the arm longer, as far as it's let
        foreach(var most in new[] { 0f, .5f, 1.5f }) {
            Set(fork, "ArmStretch", most);
            var said = "";
            foreach(var far in new[] { .55f, .75f, .95f, 1.15f }) foreach(var side in new[] { 0, 1 }) {
                Stands(them, new(0, 0, far), 180);
                var vertex = Spot(them, (p, _) => Vector3.Distance(p, new(side == 0 ? -.05f : .05f, 1.25f, .1f)));
                var took = Grab(them, vertex, side);
                if(!took) { if(side == 0) said += $" {far:0.00} m no hand,"; continue; }
                Frames(110);
                On(you);
                var s = side == 0 ? "l" : "r";
                float upper = Vector3.Distance(Where("j_ude_a_" + s), Where("j_ude_b_" + s)), fore = Vector3.Distance(Where("j_ude_b_" + s), Where("j_te_" + s));
                float wasUpper = Vector3.Distance(Bones[Of("j_ude_a_" + s)].At, Bones[Of("j_ude_b_" + s)].At), wasFore = Vector3.Distance(Bones[Of("j_ude_b_" + s)].At, Bones[Of("j_te_" + s)].At);
                var by = upper / wasUpper;
                var off = Vector3.Distance(Palm(side), SkinAt(them, vertex).At);
                if(side == 0) said += $" {far:0.00} m x{by:0.00} {off * 100:0.0} cm off,";
                Is(by <= 1.001f + most && by > .999f && MathF.Abs(by - fore / wasFore) < .01f, "as much longer as it's let, both halves alike", by);
                Is(off < .05f || by > .99f + most, "...and there, if that does it", off);
                // (its skin as long as it is: the bones' own size along it, and only along it)
                var size = pose->ModelPose.Data[Of("j_ude_b_" + s)].Scale; var arm = pose->ModelPose.Data[Of("j_ude_a_" + s)].Scale; var hand = pose->ModelPose.Data[Of("j_te_" + s)].Scale;
                Is(MathF.Abs(size.X - by) < .01f && MathF.Abs(arm.X - by) < .01f && size.Y == 1 && size.Z == 1, "the arm's skin drawn as long", size.X);
                Is(MathF.Abs(hand.X - 1) < 1e-4f && MathF.Abs(hand.Y - 1) < 1e-4f, "the hand as big as ever", hand.X);
            }
            Console.WriteLine($"        arms {most * 100:0}% longer:{said.TrimEnd(',')}");
        }
        Set(fork, "ArmStretch", .5f);
        // they walk off and come back: the hand stays, nothing jumps - no more than it did as it was. Much too far: off, and on again
        var on2 = Spot(them, (p, _) => Vector3.Distance(p, new(.05f, 1.25f, .1f)));
        Vector3 last = default; float jump = 0;
        (float Palm, float Elbow) Walked(float from, float to) {
            Stands(them, new(0, 0, from), 180);
            Is(Grab(them, on2, 1), "a hand to walk off with"); Frames(80);
            last = Palm(1); var lastElbow = Drawn("j_ude_b_r"); float palm = 0, elbow = 0;
            for(var i = 0; i <= 300; i++) {
                Stands(them, new(0, 0, from + (to - from) * (.5f - .5f * MathF.Cos(i / 300f * MathF.Tau))), 180);
                Frames(1);
                var now = Palm(1); var bend = Drawn("j_ude_b_r");
                if(Off(1)) return (palm, elbow);
                (palm, elbow) = (MathF.Max(palm, Vector3.Distance(now, last)), MathF.Max(elbow, Vector3.Distance(bend, lastElbow)));
                (last, lastElbow) = (now, bend);
            }
            return (palm, elbow);
        }
        Set(fork, "FreeReach", false); var was = Walked(.42f, .97f);
        Set(fork, "FreeReach", true); var is_ = Walked(.42f, .97f); Is(!Off(1), "held on to while they walk");
        Is(is_.Palm < .012f && is_.Elbow < .03f, "no jump as an arm gets longer and shorter", is_.Elbow);
        Console.WriteLine($"        they walk off and back: the palm {is_.Palm * 1000:0} mm a frame at most, the elbow {is_.Elbow * 1000:0} ({was.Palm * 1000:0} and {was.Elbow * 1000:0} as it was)");
        Stands(them, new(0, 0, 2.6f), 180); Frames(60); Is(Off(1), "far past it: off");
        Stands(them, new(0, 0, .42f), 180); Frames(60); Is(!Off(1), "back again: on");
        // let go, stretched: back over a moment, and nothing left of it
        Stands(them, new(0, 0, .9f), 180); Frames(80);
        On(you); Is(pose->ModelPose.Data[Of("j_ude_a_r")].Scale.X > 1.2f, "a long arm to let go with", pose->ModelPose.Data[Of("j_ude_a_r")].Scale.X);
        Set(Hold(1), "Releasing", true);
        last = Palm(1); jump = 0;
        for(var i = 0; i < 90; i++) { Frames(1); var now = Palm(1); jump = MathF.Max(jump, Vector3.Distance(now, last)); last = now; }
        Is(jump < .09f, "let go without a jump", jump);
        On(you);
        Is(Hands[1] == null && pose->ModelPose.Data[Of("j_ude_a_r")].Scale.X == 1 && pose->ModelPose.Data[Of("n_hte_r")].Scale.X == 1, "an arm as it was");
        // on yourself: where it was clicked, not where an arm would rather have it
        Stands(them, new(0, 0, 3f), 180);
        int moved = 0, own = 0;
        foreach(var free in new[] { false, true }) {
            Set(fork, "FreeReach", free);
            foreach(var side in new[] { 0, 1 }) foreach(var spot in new[] { new Vector3(0, 1.45f, -.05f), new(side == 0 ? -.12f : .12f, 1.35f, -.07f), new(0, 1.62f, -.08f), new(side == 0 ? -.1f : .1f, 1.0f, -.08f), new(0, 1.2f, -.1f) }) {
                var vertex = Spot(you, (p, _) => Vector3.Distance(p, spot));
                if(!Grab(you, vertex, side)) { Is(!free, "your own hand on you"); continue; }
                Frames(120);
                var at = (int)Get(Hold(side), "RestVertex");
                if(!free && at >= 0) moved++;
                if(free) { own++; Is(at < 0 && !Off(side), "on yourself: right where you clicked"); }
            }
        }
        Console.WriteLine($"        on yourself: {moved} of {own} spots were moved to another before, none now");
        // the setting switched off with a hand somewhere impossible: it comes off, nothing breaks
        Stands(them, new(0, 0, -.42f), 0);
        Is(Grab(them, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.25f, .1f))), 1), "behind you"); Frames(80); Is(!Off(1), "...held");
        Set(fork, "FreeReach", false); Frames(60); Is(Off(1), "switched off: it comes off");
        Set(fork, "FreeReach", true); Frames(60); Is(!Off(1), "and on again");
        Stands(them, new(0, 0, .42f), 180);
    }

    // ---- exactly there

    /// <summary>The point of the skull nearest a place, not a horn's.</summary>
    private int HeadSpot(Vector3 at) { var points = (IList)Get(them.Cloud, "Vertices"); return Enumerable.Range(0, points.Count).Where(i => (byte)Get(points[i]!, "Horn") == 0 && (string)Get(points[i]!, "PartBone") == "j_kao").MinBy(i => Vector3.Distance((Vector3)Get(points[i]!, "Rest"), at)); }

    private object Place(Vector3 at, Vector3 out_ = default) => Activator.CreateInstance(P.GetNestedType("SkinPlace", All)!, true, at, out_)!;

    private void Exact() {
        var worst = 0f; var before = 0f; var n = 0;
        foreach(var side in new[] { 0, 1 }) foreach(var spot in new[] { new Vector3(.03f, 1.55f, .1f), new(0, 1.62f, .12f), new(-.05f, 1.64f, .08f), new(.02f, 1.68f, .07f), new(.04f, 1.2f, .1f), new(-.06f, 1.05f, .09f) }) {
            var vertex = Spot(them, (p, _) => Vector3.Distance(p, spot));
            var v = ((IList)Get(them.Cloud, "Vertices"))[vertex]!;
            Vector3 rest = (Vector3)Get(v, "Rest"), out_ = (Vector3)Get(v, "RestNormal");
            var along = Vector3.Normalize(Vector3.Cross(out_, Vector3.UnitY)); var up = Vector3.Cross(along, out_);
            foreach(var off in new[] { new Vector2(.006f, 0), new(-.004f, .007f), new(0, -.009f) }) {
                Is(Grab(them, vertex, side), "a hand on a face");
                var at = rest + along * off.X + up * off.Y;
                float Beside() { var d = Palm(side) - World(them, at); var o = Vector3.Transform(out_, Quaternion.CreateFromAxisAngle(Vector3.UnitY, them.Facing * Deg)); return (d - o * Vector3.Dot(d, o)).Length(); }
                Frames(90); before += Beside();
                Set(Hold(side), "Place", Place(at)); Set(Hold(side), "AnchorWheel", float.NaN);
                Frames(90);
                n++;
                worst = MathF.Max(worst, Beside());
                Is(Get(Get(Hold(side), "Landed"), "Item3").Equals(Get(Hold(side), "Place")), "landed on that very spot");
            }
        }
        Is(worst < .006f, "a hand's middle right over the spot", worst);
        Console.WriteLine($"        exact spots: the palm {worst * 1000:0.0} mm beside them at most ({before / n * 1000:0.0} mm on average by the nearest points)");
        // slid a millimetre at a time over a cheek: it goes a millimetre at a time
        var start = Spot(them, (p, _) => Vector3.Distance(p, new(.06f, 1.60f, .07f)));
        Is(Grab(them, start, 1), "a cheek to slide over"); Frames(60);
        var last = Palm(1); var most = 0f; var way = 0f;
        for(var i = 0; i <= 60; i++) {
            var a = (40f - i) * Deg;
            var on = new Vector3(0, 1.60f, .02f) + new Vector3(.078f * MathF.Sin(a), 0, .098f * MathF.Cos(a));
            Set(Hold(1), "ClickedVertex", Spot(them, (p, _) => Vector3.Distance(p, on))); Set(Hold(1), "Place", Place(on)); Set(Hold(1), "AnchorWheel", float.NaN);
            for(var k = 0; k < 4; k++) { Frames(1); var now = Palm(1); most = MathF.Max(most, Vector3.Distance(now, last)); way += Vector3.Distance(now, last); last = now; }
        }
        Is(most < .008f && way is > .05f and < .3f, "slides evenly", most);
        // a head held through its hair: off the skin, facing its middle, going with the skull
        foreach(var side in new[] { 0, 1 }) foreach(var from in new[] { new Vector3(0, 1, .2f), new(side == 0 ? -1 : 1, .4f, 0), new(side == 0 ? -.6f : .6f, .3f, -1) }) {
            var round = Vector3.Normalize(from);
            var at = new Vector3(0, 1.60f, .02f) + round * .135f;
            Is(Grab(them, HeadSpot(at), side), "a head"); Set(Hold(side), "Place", Place(at, round)); Set(Hold(side), "AnchorWheel", float.NaN);
            Frames(100);
            var out_ = Vector3.Transform(round, Quaternion.CreateFromAxisAngle(Vector3.UnitY, them.Facing * Deg));
            Is(!Off(side) && Vector3.Distance(Palm(side), World(them, at)) < .035f, "a hand on the hair", Vector3.Distance(Palm(side), World(them, at)));
            Is(Angle(HandWay(side).Face, -out_) < 40, "the palm to the head", Angle(HandWay(side).Face, -out_));
        }
        Looks();
    }

    /// <summary>The look through the mouse, on their skin as it's now: what a click there takes, to the millimetre.</summary>
    private void Looks() {
        var ray = Get(me, "forkRay");
        var (start, near, seen, sees) = (ray.GetType().GetMethod("Start", All)!, Get(me, "forkRayOf"), P.GetMethod("ForkSeen", All)!, P.GetMethod("ForkSees", All)!);
        var make = P.GetMethod("MakePatches", All)!; var pickSkin = P.GetMethod("PickSkin", All)!;
        make.Invoke(null, new[] { them.Cloud });
        Still(); On(them);
        int right = 0, all = 0; float worst = 0; var facing = Quaternion.CreateFromAxisAngle(Vector3.UnitY, them.Facing * Deg);
        (string What, Vector3 Who, Vector3 At)? Look(Vector3 eye, Vector3 at) {
            var state = Activator.CreateInstance(P.GetNestedType("PickState", All)!, ((ICollection)Get(them.Cloud, "BoneNames")).Count, ((Array)Get(them.Cloud, "Patches")).Length)!;
            Array.Fill((bool[])Get(state, "Near"), true);
            var found = Get(me, "pickScratch");
            pickSkin.Invoke(me, new[] { them.Address, them.Cloud, state, found });
            ((IList)near).Clear(); start.Invoke(ray, new object[] { eye, at - eye });
            foreach(var one in (IEnumerable)found) sees.Invoke(me, new object[] { them.Address, them.Cloud, state, Get(one, "Item2"), World(them, (Vector3)Get(one, "Item1")), facing, 1f });
            if(seen.Invoke(me, new object[] { 9f }) is not { } hit) return null;
            var place = Get(Get(me, "forkPicked"), "Item3");
            return ((string)Get(Get(hit, "Item2"), "PartBone"), (Vector3)Get(Get(hit, "Item2"), "Rest"), World(them, (Vector3)place.GetType().GetProperty("At", All)!.GetValue(place)!));
        }
        // (the head here's an egg: where a look meets it can be reckoned)
        foreach(var away in new[] { .16f, .35f, 1.2f, 3f }) for(var i = 0; i < 40; i++) {
            float a = (i * 137.5f % 360) * Deg, b = (i % 8 - 3.5f) * 14 * Deg;
            var out_ = new Vector3(MathF.Cos(b) * MathF.Sin(a), MathF.Sin(b), MathF.Cos(b) * MathF.Cos(a));
            var on = new Vector3(0, 1.60f, .02f) + out_ * new Vector3(.078f, .115f, .098f);
            var normal = Vector3.Normalize(out_ / new Vector3(.078f, .115f, .098f));
            // (not square on: up to some forty degrees aside)
            var side = Vector3.Normalize(Vector3.Cross(normal, Vector3.UnitY));
            var eye = World(them, on + Vector3.Normalize(normal + side * ((i % 5 - 2) * .4f)) * away);
            var hornNear = Enumerable.Range(0, 21).Any(k => Vector3.Distance(World(them, on), HornAt(k / 20f, on.X > 0 ? 1 : -1)) < HornRound(k / 20f) + .03f);
            if(hornNear) continue;
            all++;
            if(Look(eye, World(them, on)) is not { } hit) continue;
            var off = Vector3.Distance(hit.At, World(them, on));
            worst = MathF.Max(worst, off);
            if(hit.What == "j_kao" && off < .006f) right++; else Console.WriteLine($"          MISS from {away:0.00} m: {hit.What} at {hit.Who}, {off * 1000:0} mm off {on}");
        }
        Is(right == all, $"looks at a face: {right} of {all} taken right there", worst);
        Console.WriteLine($"        looks at a face from 16 cm to 3 m: {right} of {all} on it, {worst * 1000:0.0} mm off at most");
        Is(Look(World(them, new(0, 1.6f, 1f)), World(them, new(.35f, 1.6f, 0))) == null, "past them: nobody");

        // hair on that head, three centimetres of it, and long down the back: the head's held through it, the back's touched behind it - and no lock of it pulled
        var points = (IList)Get(them.Cloud, "Vertices"); var bare = points.Count;
        void Hair(Vector3 at, Vector3 out_) {
            var v = Make("SkinVertex");
            Set(v, "Rest", at); Set(v, "RestNormal", Vector3.Normalize(out_)); Set(v, "Kind", Enum.Parse(Its("ZoneKind")!, "Skin")); Set(v, "Area", Enum.Parse(P.GetNestedType("TouchArea", All)!, "Hair")); Set(v, "PartBone", "j_kao");
            Set(v, "Bones", new[] { Of("j_kao") }); Set(v, "Weights", new[] { 1f }); Set(v, "Index", points.Count); points.Add(v);
        }
        var middle = new Vector3(0, 1.60f, .02f); Vector3 egg = new(.078f, .115f, .098f), thick = new(.03f);
        for(var i = 0; i < 900; i++) { var y = 1 - 2 * (i + .5f) / 900; var a = i * 2.39996f; var r = MathF.Sqrt(1 - y * y); var o = new Vector3(r * MathF.Sin(a), y, r * MathF.Cos(a)); if(o.Z < .55f && o.Y > -.6f) Hair(middle + o * (egg + thick), o); }
        for(var x = -6; x <= 6; x++) for(var y = 0; y < 40; y++) Hair(new(x * .012f, 1.46f - y * .012f, -.16f), -Vector3.UnitZ);
        Set(them.Cloud, "Head", null);
        make.Invoke(null, new[] { them.Cloud });
        int onHead = 0, tried = 0; var far = 0f;
        for(var i = 0; i < 60; i++) {
            float a = (90 + i * 137.5f % 180) * Deg, b = (i % 7 - 1.5f) * 13 * Deg;
            var o = Vector3.Normalize(new Vector3(MathF.Cos(b) * MathF.Sin(a), MathF.Sin(b), MathF.Cos(b) * MathF.Cos(a)));
            var on = middle + o * (egg + thick);
            if(Enumerable.Range(0, 21).Any(k => Vector3.Distance(World(them, on), HornAt(k / 20f, on.X > 0 ? 1 : -1)) < HornRound(k / 20f) + .035f)) continue;   // (a horn stands out of it there)
            tried++;
            if(Look(World(them, on + o * .5f), World(them, on)) is not { } hit) continue;
            var place = Get(Get(me, "forkPicked"), "Item3"); var out_ = (Vector3)place.GetType().GetProperty("Out", All)!.GetValue(place)!;
            far = MathF.Max(far, Vector3.Distance(hit.At, World(them, on)));
            if(out_ != Vector3.Zero && Vector3.Dot(out_, o) > .8f && Vector3.Distance(hit.At, World(them, on)) < .015f) onHead++; else Console.WriteLine($"          {i}: {o} out {out_} off {Vector3.Distance(hit.At, World(them, on)) * 1000:0} at {hit.Who} {hit.What}");
        }
        Is(onHead == tried, $"clicked on the hair: {onHead} of {tried} hold the head", far);
        var back = Look(World(them, new(0, 1.2f, -1f)), World(them, new(0, 1.2f, 0)));
        Is(back is { } b0 && (string)b0.What == "" && b0.At.Z > World(them, new(0, 1.2f, -.13f)).Z - .2f && MathF.Abs(Vector3.Distance(b0.At, World(them, new(0, 1.2f, 0))) - .09f) < .02f, "long hair down the back: the back behind it", back is { } b1 ? Vector3.Distance(b1.At, World(them, new(0, 1.2f, 0))) : -1);
        Set(fork, "HoldHead", false);
        var lockOf = Look(World(them, middle + new Vector3(0, .1f, -.6f)), World(them, middle + new Vector3(0, .05f, 0)));
        Is(lockOf != null && Get(Get(me, "forkPicked"), "Item3") is { } plain && (Vector3)plain.GetType().GetProperty("Out", All)!.GetValue(plain)! == Vector3.Zero, "set to pull hair: the hair itself");
        Set(fork, "HoldHead", true);
        Console.WriteLine($"        hair clicked: {onHead} of {tried} hold the head, {far * 1000:0} mm off at most; long hair down the back: the back behind it");
        while(points.Count > bare) points.RemoveAt(points.Count - 1);
        Set(them.Cloud, "Head", null); make.Invoke(null, new[] { them.Cloud });
    }

    private object Tweak(float fingers = 0, float thumb = 0, float lift = 0, float turn = 0, float tilt = 0, float roll = 0, float curl = 0) => Activator.CreateInstance(Its("HandTweak")!, fingers, thumb, lift, turn, tilt, roll, curl)!;

    private void Moved() {
        var worst = new Dictionary<string, float>();
        void Off_(string what, float off, float most) { worst[what] = MathF.Max(worst.GetValueOrDefault(what), off); Is(off <= most, "a hand moved: " + what, off); }
        foreach(var side in new[] { 0, 1 }) foreach(var spot in new[] { new Vector3(.03f, 1.22f, .1f), new(-.05f, 1.05f, .1f), new(0, 1.3f, .09f) }) {
            var x = side == 0 ? 1f : -1f;
            var vertex = Spot(them, (p, _) => Vector3.Distance(p, spot));
            Is(Grab(them, vertex, side), "a hand to move"); Frames(80);
            var palm = Palm(side); var (face, fingers) = HandWay(side);
            var thumbAt = Drawn("j_oya_a_" + (side == 0 ? "l" : "r")); var thumb = thumbAt - palm; thumb = Vector3.Normalize(thumb - fingers * Vector3.Dot(thumb, fingers) - face * Vector3.Dot(thumb, face));
            void Put(object tweak) { Set(Hold(side), "Tweak", tweak); Frames(70); }
            Put(Tweak(lift: .03f)); var now = Palm(side);
            Off_("3 cm off the skin", MathF.Abs(Vector3.Dot(now - palm, -face) - .03f), .008f);
            foreach(var turn in new[] { 35f, -35f }) {
                Put(Tweak(turn: turn)); var (f2, w2) = HandWay(side);
                Off_("turned", MathF.Abs(Angle(w2, fingers) - 35f), 11f);
                Is(MathF.Sign(Vector3.Dot(w2 - fingers, thumb)) == MathF.Sign(turn), "turned toward the thumb, or away");
                Off_("still on its spot, turned", Vector3.Distance(Palm(side), palm), .016f);
                Off_("still flat, turned", Angle(f2, face), 12f);
            }
            Put(Tweak(fingers: .03f)); now = Palm(side); Off_("on toward the fingers", MathF.Abs(Vector3.Dot(now - palm, fingers) - .03f), .009f); Off_("on the skin there", MathF.Abs(Vector3.Dot(now - palm, face)), .014f);
            Put(Tweak(thumb: .03f)); now = Palm(side); Off_("on toward the thumb", MathF.Abs(Vector3.Dot(now - palm, thumb) - .03f), .011f);
            Put(Tweak(tilt: 20)); Is(Vector3.Dot(HandWay(side).Fingers, face) < Vector3.Dot(fingers, face) - .15f, "the fingertips up off it");
            Put(Tweak(roll: 20)); { var t = Drawn("j_oya_a_" + (side == 0 ? "l" : "r")) - Drawn("j_ko_a_" + (side == 0 ? "l" : "r")); Is(Vector3.Dot(t, face) < Vector3.Dot(thumbAt - Drawn("j_ko_a_" + (side == 0 ? "l" : "r")), face) + .001f, "the thumb's side up off it"); }
            float Tip() { var s = side == 0 ? "l" : "r"; return Vector3.Distance(Drawn("iv_naka_c_" + s), Drawn("j_te_" + s)); }
            Put(Tweak()); var open = Tip(); Off_("back as it was", Vector3.Distance(Palm(side), palm), .002f);
            Put(Tweak(curl: 45)); Is(Tip() < open - .004f, "the fingers closed", Tip() - open);
            // (there over a moment)
            Set(Hold(side), "Tweak", Tweak(turn: 120, lift: .05f)); var last = Palm(side); var most = 0f;
            for(var i = 0; i < 40; i++) { Frames(1); var p = Palm(side); most = MathF.Max(most, Vector3.Distance(p, last)); last = p; }
            Off_("no jump on the way", most, .02f);
        }
        Console.WriteLine("        moved: " + string.Join(", ", worst.Select(w => $"{w.Key} {(w.Value < 1 ? $"{w.Value * 1000:0} mm" : $"{w.Value:0} deg")}")));
    }

    private void Nails() {
        var mine = Get(me, "forkMine");
        var queue = Get(me, "nailsNow");
        var dequeue = queue.GetType().GetMethod("TryDequeue")!;
        var draw = P.GetMethod("NailsDraw", All)!;
        var shape = P.GetMethod("MarkShape", All)!;
        var track = ((Array)Get(me, "nailTracks")).GetValue(1)!;
        Service("Conditions");
        foreach(var (clothed, across) in new[] { (false, false), (false, true), (true, false) }) {
            Set(them.Cloud, "Cover", null);
            if(clothed) Band(1.08f, 1.16f);
            Stands(them, new(0, 0, .40f), 180);
            Vector3 Way(int step) => across ? new(-.09f + step * .013f, 1.2f, .1f) : new(-.02f, 1.27f - step * .018f, .1f);
            var from = Spot(them, (p, n) => Vector3.Distance(p, Way(0)));
            Is(Grab(them, from, 1), "a hand to scratch with"); Frames(80);
            Set(Hold(1), "Claw", true); Set(mine, "Claws", 2);
            track.GetType().GetMethod("Over")!.Invoke(track, null);
            int seen = 0, hits = 0, onWorn = 0; float worst = 0, mean = 0;
            var lines = new List<Vector3>[] { new(), new(), new(), new() };
            for(var step = 0; step < 14; step++) {
                Set(Hold(1), "ClickedVertex", Spot(them, (p, n) => Vector3.Distance(p, Way(step)))); Set(Hold(1), "AnchorWheel", float.NaN);
                for(var i = 0; i < 5; i++) {
                    Frames(1);
                    Call("ApplyForkClaws");
                    Call("ForkNailsNow");
                    var with = new object?[] { null };
                    while((bool)dequeue.Invoke(queue, with)!) {
                        var now = with[0]!;
                        for(var f = 0; f < 4; f++) {
                            seen++;
                            var at = (Vector3)now.GetType().GetProperty("Item")!.GetValue(now, new object[] { f })!;
                            if(float.IsNaN(at.X)) continue;
                            hits++;
                            if(clothed && at.Y is > 1.08f and < 1.16f) onWorn++;
                            // (right under that fingertip)
                            var finger = new[] { "hito", "naka", "kusu", "ko" }[f];
                            Vector3 tip = Drawn($"iv_{finger}_c_r"), before = Drawn($"j_{finger}_b_r");
                            var nail = tip + (tip - before) * .8f;
                            var off = Vector3.Distance(World(them, at), nail);
                            worst = MathF.Max(worst, off); mean += off;
                            var line = lines[f];
                            if(line.Count == 0 || Vector3.Distance(line[^1], at) > .008f) line.Add(at);
                        }
                    }
                }
            }
            Set(mine, "Claws", 0);
            var name = clothed ? "over something worn" : across ? "the way the fingers point" : "across the fingers";
            Is(hits > seen * (clothed ? .3f : .6f), $"nails {name}: {hits} of {seen} fingertips on it");
            Is(worst < .032f, $"each line under its own fingertip", worst);
            Is(onWorn == 0, "none on what's worn", onWorn);
            // (four lines beside each other, as far apart as the fingers are)
            if(across) for(var f = 0; f < 3; f++) if(lines[f].Count > 3 && lines[f + 1].Count > 3) { var apart = lines[f].Min(p => lines[f + 1].Min(q => Vector3.Distance(p, q))); Is(apart is > .006f and < .04f, "a finger's width apart", apart); }
            // drawn: laid on the skin, nothing over the band
            var mark = Make("SkinMark"); Set(mark, "Scratch", true); Set(mark, "Nails", lines.Where(l => l.Count > 1).Select(l => l.ToArray()).ToArray());
            var drawn = (Array)shape.Invoke(null, new[] { mark, them.Cloud })!;
            int dabs = 0; float offSkin = 0;
            foreach(Array line in drawn) foreach(var dab in line) {
                dabs++;
                var own = dab!.GetType().GetProperty("Own")!.GetValue(dab)!; var at = (Vector3)Get(own, "Rest");
                if(clothed) Is(at.Y is < 1.08f or > 1.16f, "no line drawn over what's worn", at.Y);
                // (the belly here is an oval tube: how far off that surface it lies)
                var y = Math.Clamp((at.Y - .88f) / .52f, 0, 1); var wide = .155f - .03f * y;
                var r = MathF.Sqrt(at.X * at.X / (wide * wide) + at.Z * at.Z / (wide * wide * .66f * .66f));
                offSkin = MathF.Max(offSkin, MathF.Abs(r - 1) * wide * .66f);
            }
            Is(dabs > 20, $"lines drawn {name}", dabs);
            Is(offSkin < .0035f, "lying on the skin", offSkin);
            Console.WriteLine($"        nails {name}: {hits} of {seen} fingertips scratch, {mean / Math.Max(hits, 1) * 1000:0} mm from their tips on average, {dabs} dabs in {drawn.Length} lines, {offSkin * 1000:0.0} mm off the skin at most");
        }
        Set(them.Cloud, "Cover", null);
    }

    /// <summary>A band worn round their waist, half a centimetre off the skin: few points, five centimetres apart, as plain cloth has them. Read as any garment is.</summary>
    private void Band(float low, float high) {
        var reader = Its("MdlReader")!;
        var mesh = Activator.CreateInstance(reader.GetNestedType("MeshData", All)!)!;
        Set(mesh, "Bones", new[] { "j_sebo_a" }); Set(mesh, "Material", "/mt_c0201e0100_top_a.mtrl");
        var points = (IList)Get(mesh, "Vertices");
        object slot = Activator.CreateInstance(reader.GetNestedType("Slots", All)!, 0UL, 4)!, weight = Activator.CreateInstance(reader.GetNestedType("SlotWeights", All)!, 255UL, 4)!;
        var tuple = points.GetType().GetGenericArguments()[0];
        const int around = 18;
        foreach(var y in new[] { low, high }) for(var c = 0; c < around; c++) {
            var a = MathF.Tau * c / around; var wide = .155f - .03f * (y - .88f) / .52f;
            var out_ = new Vector3(MathF.Cos(a) * .66f, 0, MathF.Sin(a));
            points.Add(Activator.CreateInstance(tuple, new Vector3(MathF.Cos(a) * (wide + .008f), y, MathF.Sin(a) * (wide * .66f + .008f)), Vector3.Normalize(out_), slot, weight));
        }
        var triangles = new List<int>();
        for(var c = 0; c < around; c++) { int a = c, b = (c + 1) % around; triangles.AddRange(new[] { a, b, a + around, b, b + around, a + around }); }
        Set(mesh, "Triangles", triangles);
        P.GetMethod("CoversIn", All)!.Invoke(null, new object?[] { them.Cloud, "top", mesh, null });
    }

    /// <summary>The body reader itself, on model files there are (the original's leash things): what's worn is noted, nothing's taken for a horn, nothing breaks.</summary>
    private void Reads() {
        var folder = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "source", "LeashFiles"));
        var files = System.IO.Directory.Exists(folder) ? System.IO.Directory.GetFiles(folder, "*.mdl") : Array.Empty<string>();
        Is(files.Length > 0, "model files to read");
        var read = P.GetMethod("LoadSkin", All)!;
        int covers = 0, horns = 0; double ms = 0;
        foreach(var file in files) {
            var cloud = Make("SkinCloud");
            var rest = (IDictionary)Get(cloud, "Rest");
            foreach(var (name, _, at) in Bones) rest[name] = (at, Quaternion.Identity, Vector3.One);
            Set(cloud, "Race", (ushort)1401);
            ((IDictionary)Get(cloud, "Masks"))[file] = (uint.MaxValue, 0u);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            read.Invoke(me, new object[] { cloud, new List<string> { file }, new Dictionary<string, string>(), Array.CreateInstance(read.GetParameters()[3].ParameterType.GetElementType()!, 0) });
            ms += clock.Elapsed.TotalMilliseconds;
            Is((bool)Get(cloud, "Done") && !((string)Get(cloud, "Note")).Contains("failed"), "read: " + System.IO.Path.GetFileName(file) + " " + Get(cloud, "Note"));
            if(cloud.GetType().GetField("Cover", All)!.GetValue(cloud) is ICollection or not null) covers++;
            horns += ((Array)Get(cloud, "Horns")).Length;
        }
        Is(covers > 0, "what's worn noted");
        Console.WriteLine($"        read {files.Length} model files in {ms:0} ms: {covers} cover what's under them, {horns} horns among them");
    }

    /// <summary>What it costs: a hand a frame, a scratch's lines made anew, a coat looked at.</summary>
    private void Costs() {
        double Ms(int times, Action what) { what(); var clock = System.Diagnostics.Stopwatch.StartNew(); for(var i = 0; i < times; i++) what(); return clock.Elapsed.TotalMilliseconds / times; }
        Stands(them, new(0, 0, .42f), 180);
        Grab(them, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.25f, .1f))), 1); Frames(60);
        var plain = Ms(150, () => Frames(1));
        Grab(them, Spot(them, (p, n) => Vector3.Distance(World(them, p), HornAt(.5f, 1))), 1); Frames(60);
        var horn = Ms(150, () => Frames(1));
        Stands(them, new(0, 0, .74f), 180);
        Grab(them, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.05f, .1f))), 1); Frames(60);
        var leant = Ms(150, () => Frames(1));
        Stands(them, new(0, 0, .42f), 180);
        Grab(them, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.2f, .1f))), 1); Frames(60);
        Set(Hold(1), "Claw", true); Set(Get(me, "forkMine"), "Claws", 2);
        var nails = Ms(150, () => { Set(me, "renderFrame", ++frame); Call("ForkNailsNow"); });
        Set(Get(me, "forkMine"), "Claws", 0);
        var mark = Make("SkinMark"); Set(mark, "Scratch", true);
        Set(mark, "Nails", Enumerable.Range(0, 4).Select(f => Enumerable.Range(0, 16).Select(i => new Vector3(-.03f + f * .018f, 1.28f - i * .008f, .09f)).ToArray()).ToArray());
        var shape = P.GetMethod("MarkShape", All)!; var with = new[] { mark, them.Cloud };
        var lines = Ms(60, () => shape.Invoke(null, with));
        Console.WriteLine($"        a frame's hands: resting {plain:0.00} ms, round a horn {horn:0.00}, by a long arm {leant:0.00} (with the bench's own); nails {nails:0.000}, a scratch's lines {lines:0.00}");
        Is(nails < 2 && lines < 12, "light enough for every frame", (float)(nails + lines));
    }

    /// <summary>What goes to a pair, and comes back the same.</summary>
    private void Sent() {
        Grab(them, Spot(them, (p, _) => Vector3.Distance(p, new(0, 1.2f, .1f))), 0);
        Set(Hold(0), "Tweak", Tweak(.012f, -.02f, .03f, 95, -12, 20, 30));
        var text = (string)Call("ForkState")!;
        var json = System.Text.Json.JsonDocument.Parse("{\"x\":1" + text + "}").RootElement;
        Is(json.GetProperty("sgx").GetProperty("hr").GetInt32() == 50 && json.GetProperty("sgx").GetProperty("hd")[0].GetArrayLength() == 8, "the hands' state: " + text);
        var to = Make("BodyExtras");
        P.GetMethod("ReceiveForkHands", All)!.Invoke(null, new[] { to, json.GetProperty("sgx") });
        Is(((Array)Get(to, "Tweaks")).GetValue(0)!.Equals(Get(Hold(0), "Tweak")) && (float)Get(to, "Arms") == .5f, $"read as it was sent: {((Array)Get(to, "Tweaks")).GetValue(0)}");
        foreach(var bad in new[] { "{\"hd\":[[0,1,2]]}", "{\"hd\":[[7,0,0,0,0,0,0,0]]}", "{\"hd\":[[0,\"a\",null,1e30,9999,-9999,1e9,5]]}", "{\"hd\":5,\"hr\":\"x\"}", "{\"hd\":[1,2,3,4]}" }) {
            P.GetMethod("ReceiveForkHands", All)!.Invoke(null, new[] { to, System.Text.Json.JsonDocument.Parse(bad).RootElement });
            Is((float)Its("HandTweak")!.GetProperty("Lift", All)!.GetValue(((Array)Get(to, "Tweaks")).GetValue(0))! <= .301f, "nonsense from a pair kept within what a hand does");
        }
        Hands[0] = null;
        Is(((string)Call("ForkState")!).Contains("\"hr\":50") && ReferenceEquals(Call("ForkState"), Call("ForkState")), "nothing going on: said the same, not made again");
    }
}
