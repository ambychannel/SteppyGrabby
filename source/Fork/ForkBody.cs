using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Bent over at the hips, picking something up, breathing. On top of whatever the game's playing and before the hands go on, so hands holding
// something stay on it. The feet stay where the game has them: the legs are bent to fit under the hips. Only how it's drawn.
public sealed partial class Plugin {
    private sealed class FootShown {
        public FootPlant? Plant;                 // (the last one wanted: kept while the foot goes back)
        public float Weight;                     // (0: where the game has it, 1: on its spot)
        public Vector3 Slip;                     // (put somewhere else: how far it still has to go, model space)
        public Vector3 Normal, Contact;          // (as last posed, model space; Contact on its spot, no slip in it)
        public Vector3 World;                    // (...and that in the world)
        public float Short, Needs;               // (how much further than the leg it is; how far down the hips would have to be for it - at size 1)
        public double Landed = -100;             // (which stomp has landed)
    }

    private sealed class ForkShown {
        public float Over, Side, Twist, Curl, Knees, LookUp, Depth, Rate = 14, Phase, Lungs;
        public Vector3 Hips;                     // (moved for the feet, at size 1)
        public readonly FootShown[] Feet = { new(), new() };
        public int Frame = -10;
        public bool Legs, Exhaled;
    }

    // (a side's bones, left and right: written out - put together from their parts each frame, they were garbage each frame.
    // The toes, collars and hands: BallOfFoot, ShoulderBone, HandBone - RpJittery.cs)
    private static readonly string[] ForkThigh = { "j_asi_a_l", "j_asi_a_r" }, ForkKnee = { "j_asi_b_l", "j_asi_b_r" }, ForkAnkle = { "j_asi_d_l", "j_asi_d_r" };

    private readonly Dictionary<nint, ForkShown> forkShown = new();
    private readonly List<nint> forkGone = new();

    /// <summary>(The bone update, before the hands.)</summary>
    private void ApplyForkBodies() {
        var dt = Math.Clamp(lastDt, 0f, .1f);
        var me = SelfActor()?.Address ?? 0;
        if(me != 0) ForkBodyOne(me, forkMine, dt);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Owner != me && ObjectAlive(remote.Owner)) ForkBodyOne(remote.Owner, remote.Extras, dt);
        forkGone.Clear();
        foreach(var (who, s) in forkShown) if(s.Frame != renderFrame) forkGone.Add(who);
        foreach(var who in forkGone) forkShown.Remove(who);
    }

    private unsafe void ForkBodyOne(nint who, BodyExtras want, float dt) {
        var now = clock.Elapsed.TotalSeconds;
        var picking = BodyMath.PickUp((float)Math.Min(now - want.PickAt, 1000));
        if(!forkShown.TryGetValue(who, out var s)) {
            if(!want.Any && picking.Down <= 0) return;
            forkShown[who] = s = new ForkShown { Curl = want.Curl, Knees = want.Knees, LookUp = want.LookUp, Rate = want.Rate };
        }
        s.Frame = renderFrame;
        // (somebody else has the whole of them: carried, on a mount, out cold)
        var blocked = PassedOut(who) || Mounted(who) || carryPosed.Contains(who) || carryCarriers.Contains(who);
        s.Legs = !blocked && !Seated(who) && !LeansOn(who);
        var soon = BodyMath.Ease(dt, 5f);
        float To(float is_, float wanted) { var next = is_ + (wanted - is_) * soon; return MathF.Abs(next - wanted) < .01f ? wanted : next; }
        s.Over = To(s.Over, blocked ? 0 : want.Over);
        s.Side = To(s.Side, blocked ? 0 : want.Side);
        s.Twist = To(s.Twist, blocked ? 0 : want.Twist);
        s.Curl += (want.Curl - s.Curl) * soon;
        s.Knees += (want.Knees - s.Knees) * soon;
        s.LookUp += (want.LookUp - s.LookUp) * soon;
        s.Depth += ((blocked ? 0 : want.Depth) - s.Depth) * BodyMath.Ease(dt, 1.8f);
        if(want.Depth <= 0 && s.Depth < .004f) s.Depth = 0;
        s.Rate += (want.Rate - s.Rate) * BodyMath.Ease(dt, 1.2f);
        var hard = Math.Clamp((s.Rate - 16f) / 26f, 0f, 1f);
        if(s.Depth > 0) {
            s.Phase += dt * s.Rate / 60f;
            if(s.Phase >= 1f) { s.Phase -= MathF.Floor(s.Phase); s.Exhaled = false; }
        }
        s.Lungs = s.Depth > 0 ? BodyMath.Lungs(s.Phase, hard) : 0f;
        for(var side = 0; side < 2; side++) {
            var foot = s.Feet[side];
            var plant = s.Legs ? want.Feet[side] : null;
            if(plant != null) {
                if(!ReferenceEquals(plant, foot.Plant)) ForkFootMoves(who, foot, plant);
                foot.Weight = MathF.Min(1f, foot.Weight + dt / .22f);
            } else foot.Weight = MathF.Max(0f, foot.Weight - dt / .30f);
            if(foot.Weight <= 0f) { foot.Plant = null; foot.Slip = default; foot.Short = foot.Needs = 0; }
        }
        // (the hips, over whichever foot stands, and toward a spot the other can't quite get to)
        var hipsTo = BodyMath.FeetHips((s.Feet[0].Weight, s.Feet[0].Needs), (s.Feet[1].Weight, s.Feet[1].Needs));
        s.Hips += (hipsTo - s.Hips) * BodyMath.Ease(dt, 7f);
        if(hipsTo == Vector3.Zero && s.Hips.Length() < .0005f) s.Hips = default;

        var over = s.Over + (MathF.Max(s.Over, BodyMath.PickOver) - s.Over) * (blocked ? 0 : picking.Down);
        var knees = MathF.Max(s.Knees, BodyMath.PickKnees * picking.Down);
        var bent = MathF.Abs(over) > .05f || MathF.Abs(s.Side) > .05f || MathF.Abs(s.Twist) > .05f;
        var feet = s.Feet[0].Weight > 0 || s.Feet[1].Weight > 0 || s.Hips != default;
        if(!bent && !feet && s.Depth <= 0) { if(!want.Any) { s.Frame = -10; } return; }
        if(FarFromCamera(who)) return;

        var pose = Pose(who, out _);
        if(pose == null || pose->ModelInSync == 0 || pose->Skeleton == null) return;
        var body = HandBody(who);
        if(!ForkStart(who, body, pose, true, out var count, out var unit, out var posed)) return;
        var pick = SelfActor()?.Address != who || !HandBusy(1) && RpHeld(who, 1) == null ? picking.Hand : 0f;   // (a hand that has something else to do doesn't)
        if(!ForkPoseBody(body, pose, count, unit, s, over, knees, pick, SelfActor()?.Address == who ? hands : RemoteFor(who)?.Hands)) return;
        KissDone(who, body, pose, count);
        NoteCrouchShift(who, body, pose, 1f);
        NoteCrouchPosed(who, true, posed);
        ForkBreathHeard(who, s, body, pose, BoneIndex(body, pose, "j_kao"));
    }

    /// <summary>The bones themselves: bent, breathing, over the feet. Nothing asked of the game in here - tests/ForkPose runs it on a skeleton of its own.
    /// False: not that kind of body, or nothing's changed.</summary>
    private unsafe bool ForkPoseBody(Body body, hkaPose* pose, int count, float unit, ForkShown s, float over, float knees, float hand, HandHold?[]? holds) {
        var hara = BoneIndex(body, pose, "n_hara");
        Span<int> back = stackalloc int[] { BoneIndex(body, pose, "j_sebo_a"), BoneIndex(body, pose, "j_sebo_b"), BoneIndex(body, pose, "j_sebo_c"), BoneIndex(body, pose, "j_kubi"), BoneIndex(body, pose, "j_kao") };
        foreach(var bone in back) if(bone < 0 || bone >= count) return false;
        if(hara < 0 || hara >= count || !ForkLegsAt(body, pose, count, 0, out var left) || !ForkLegsAt(body, pose, count, 1, out var right)) return false;
        if(!Read(pose, hara, out _, out var hipsTurn) || !Read(pose, back[2], out _, out var chestTurn)) return false;
        var faces = ForkFaces(Quaternion.Normalize(hipsTurn * Quaternion.Inverse(RestTurn(pose, hara))));
        Quaternion Faced(Quaternion q) => Quaternion.Normalize(faces * q * Quaternion.Inverse(faces));
        static Quaternion Turn(float over, float twist, float side) => Quaternion.Normalize(
            Quaternion.CreateFromAxisAngle(Vector3.UnitY, twist * BodyMath.Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, over * BodyMath.Deg) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side * BodyMath.Deg));
        void At(int bone, Quaternion by) { if(Read(pose, bone, out var pivot, out _) && float.IsFinite(by.X + by.W)) RotateSubtree(body, pose, bone, pivot, by, kissTouched); }

        // (lying down already: nothing to bend over)
        var upright = Vector3.Dot(Vector3.Transform(Vector3.UnitY, Quaternion.Normalize(chestTurn * Quaternion.Inverse(RestTurn(pose, back[2])))), Vector3.UnitY);
        var stands = BodyMath.Smooth((upright - .15f) / .35f);
        over *= stands;
        var (byHips, low, middle, high) = BodyMath.BendShares(s.Curl);
        if(!s.Legs) {
            // (sat down: only the back bends, and not as far)
            var rest = MathF.Max(1f - byHips, .05f);
            (byHips, low, middle, high) = (0f, low / rest, middle / rest, high / rest);
            over = Math.Clamp(over, -20f, 55f);
        }
        ArmsNote(body, pose, count);
        if(s.Legs) {
            RotateSubtree(body, pose, hara, (left.Hip + right.Hip) * .5f, Faced(Turn(over * byHips, 0f, s.Side * .3f)), kissTouched);
            var by = BodyMath.BendHips(over, byHips, knees) + s.Hips - Vector3.UnitY * (.004f * s.Depth * (1f - s.Lungs));
            var move = Vector3.Transform(by, faces) * unit;
            // (as low as it takes for both feet to stay where they stand: legs that are nearly straight have nothing to give, and the feet slid)
            var down = 0f;
            for(var side = 0; side < 2; side++) {
                var leg = side == 0 ? left : right;
                if(Read(pose, leg.ThighBone, out var hip, out _)) down = MathF.Max(down, BodyMath.HipDown(hip + move, leg.Ankle, MathF.Max((Vector3.Distance(leg.Hip, leg.Knee) + Vector3.Distance(leg.Knee, leg.Ankle)) * .999f, Vector3.Distance(leg.Hip, leg.Ankle))));
            }
            MoveSubtree(body, pose, hara, move - Vector3.UnitY * MathF.Min(down, .30f * unit), kissTouched);
        }
        // (the chest rises and the shoulders with it; the head stays about where it looks)
        var full = s.Depth * (s.Lungs - .35f);
        var share = s.Legs ? .7f : 1f;
        At(back[0], Faced(Turn(over * low, s.Twist * .22f, s.Side * share * .3f)));
        At(back[1], Faced(Turn(over * middle - 3.4f * full, s.Twist * .36f, s.Side * share * .35f)));
        At(back[2], Faced(Turn(over * high - 5.2f * full, s.Twist * .42f, s.Side * share * .35f)));
        var up2 = -Math.Clamp(over, -30f, 110f) * s.LookUp;
        At(back[3], Faced(Turn(up2 * .45f + 4.6f * full, 0f, -s.Side * .15f)));
        At(back[4], Faced(Turn(up2 * .45f + 2.6f * full, 0f, -s.Side * .15f)));
        for(var side = 0; side < 2 && s.Depth > 0; side++)
            if(BoneIndex(body, pose, ShoulderBone[side]) is >= 0 and var collar && collar < count) At(collar, Faced(Turn(0f, 0f, (side == 0 ? 1f : -1f) * 6.5f * full)));
        // (the arms hang as they hung - not swung out with the back. Hands on something are seen to after this)
        ArmsPutBack(body, pose, count, holds);
        if(hand > 0 && s.Legs && Read(pose, BoneIndex(body, pose, "j_te_r"), out var wrist, out var wristTurn)) {
            var floor = Vector3.Transform(new Vector3(-.10f, .09f, .22f) * unit, faces);
            ReachLimb(body, pose, "j_ude_a_r", "j_ude_b_r", "j_te_r", Vector3.Lerp(wrist, floor, hand), wristTurn, Vector3.Transform(new Vector3(-.4f, 0f, -1f), faces));
            if(BoneIndex(body, pose, "j_ude_a_r") is >= 0 and var arm) foreach(var i in Subtree(body, pose, arm)) kissTouched.Add(i);
        }
        if(s.Legs) {
            ForkLeg(body, pose, left, left.Ankle, left.Foot, left.Pole(faces, unit));
            ForkLeg(body, pose, right, right.Ankle, right.Foot, right.Pole(faces, unit));
        }
        return kissTouched.Count > 0;
    }

    /// <summary>The bones as the game has them this moment noted (kissBefore). Back: put back so too, unless they've been posed already this frame -
    /// only before the hands, or theirs would be gone.</summary>
    private unsafe bool ForkStart(nint who, Body body, hkaPose* pose, bool back, out int count, out float unit, out bool posed) {
        unit = 0;
        posed = BodyFor(who).KissPosedFrame == renderFrame;
        count = Math.Min(Math.Min(pose->Skeleton->Bones.Length, pose->ModelPose.Length), Math.Min(pose->LocalPose.Length, pose->Skeleton->ReferencePose.Length));
        if(count <= 0 || count > 4096 || !((unit = KissUnit(body, pose, count)) > 0)) return false;
        kissBefore.Clear();
        for(var i = 0; i < count; i++) {
            var bone = BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate);
            if(bone == null) return false;
            kissBefore[i] = StartOf(body, i, *bone);
        }
        if(back && !posed) for(var i = 0; i < count; i++) *BoneAt(pose, i, hkaPose.PropagateOrNot.DontPropagate) = kissBefore[i];
        kissTouched.Clear();
        return true;
    }

    private readonly record struct ForkLegAt(int ThighBone, int KneeBone, int AnkleBone, Vector3 Hip, Vector3 Knee, Vector3 Ankle, Quaternion Foot) {
        /// <summary>Which way the knee goes: as it's bent already; a straight leg's, ahead.</summary>
        public Vector3 Pole(Quaternion faces, float unit) {
            var along = BodyMath.Unit(Ankle - Hip, -Vector3.UnitY);
            var bent = Knee - Hip;
            bent -= along * Vector3.Dot(bent, along);
            return bent + Vector3.Transform(Vector3.UnitZ, faces) * (.015f * unit * (1f - BodyMath.Smooth(bent.Length() / (.02f * unit))));
        }
    }

    private unsafe bool ForkLegsAt(Body body, hkaPose* pose, int count, int side, out ForkLegAt leg) {
        leg = default;
        int thigh = BoneIndex(body, pose, ForkThigh[side]), knee = BoneIndex(body, pose, ForkKnee[side]), ankle = BoneIndex(body, pose, ForkAnkle[side]);
        if(thigh < 0 || knee < 0 || ankle < 0 || thigh >= count || knee >= count || ankle >= count) return false;
        if(!Read(pose, thigh, out var hipAt, out _) || !Read(pose, knee, out var kneeAt, out _) || !Read(pose, ankle, out var ankleAt, out var foot)) return false;
        leg = new(thigh, knee, ankle, hipAt, kneeAt, ankleAt, foot);
        return true;
    }

    /// <summary>A leg put so the ankle's there and the foot turned so. How far short of it the leg stays (model units).</summary>
    private unsafe float ForkLeg(Body body, hkaPose* pose, in ForkLegAt was, Vector3 to, Quaternion foot, Vector3 pole) {
        if(!Read(pose, was.ThighBone, out var hip, out _) || !Read(pose, was.KneeBone, out var knee, out _) || !float.IsFinite(to.X + to.Y + to.Z)) return 0;
        var limb = BodyMath.Reach(hip, Vector3.Distance(was.Hip, was.Knee), Vector3.Distance(was.Knee, was.Ankle), to, pole);
        RotateSubtree(body, pose, was.ThighBone, hip, BodyMath.Swing(knee - hip, limb.Middle - hip), kissTouched);
        if(!Read(pose, was.KneeBone, out knee, out _) || !Read(pose, was.AnkleBone, out var ankle, out _)) return limb.Short;
        RotateSubtree(body, pose, was.KneeBone, knee, BodyMath.Swing(ankle - knee, limb.End - knee), kissTouched);
        if(Read(pose, was.AnkleBone, out ankle, out var turned) && float.IsFinite(foot.X + foot.W)) RotateSubtree(body, pose, was.AnkleBone, ankle, Quaternion.Normalize(foot * Quaternion.Inverse(turned)), kissTouched);
        return limb.Short;
    }

    /// <summary>Which way a body faces, level: its hips' turn off their rest, only the part round the upright.</summary>
    private static Quaternion ForkFaces(Quaternion hips) {
        var ahead = Vector3.Transform(Vector3.UnitZ, hips);
        return ahead.X * ahead.X + ahead.Z * ahead.Z < .04f ? Quaternion.Identity : Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.Atan2(ahead.X, ahead.Z));
    }

    // ---------------------------------------------------------------- bending: the key and the wheel, the buttons

    /// <summary>The bend key held, the wheel: forward and back. (The wheel's the crouch's own way of having it: Crouch.cs)</summary>
    private void UpdateForkBend() {
        bendWheelWanted = CapturingKey == 0 && !crouchWheelWanted && HotDown("bend", Fork.BendKey);
        if(!bendWheelWanted) return;
        var notches = System.Threading.Interlocked.Exchange(ref crouchWheel, 0) / 120f;
        if(notches != 0) ForkBendBy(-notches * 5f);
    }
    private static volatile bool bendWheelWanted;   // (the window's own thread reads it: PhoneMouse.cs)

    private void ForkBendShape() => (forkMine.Curl, forkMine.Knees, forkMine.LookUp) = (Fork.BendCurl, Fork.BendKnees, Fork.BendLookUp);
    private void ForkBendBy(float degrees) { ForkBendShape(); forkMine.Over = Math.Clamp(forkMine.Over + degrees, -30f, 110f); if(MathF.Abs(forkMine.Over) < 1f) forkMine.Over = 0; }
    private void ForkBendToggle() { ForkBendShape(); if(ForkBent) ForkUpright(); else forkMine.Over = Fork.BendTo; }
    private void ForkUpright() => forkMine.Over = forkMine.Side = forkMine.Twist = 0;
    private bool ForkBent => forkMine.Over != 0 || forkMine.Side != 0 || forkMine.Twist != 0;
    private bool ForkPicking => clock.Elapsed.TotalSeconds - forkMine.PickAt < BodyMath.PickSeconds;
    private void ForkPickUp() { if(ForkPicking) return; ForkBendShape(); forkMine.PickAt = clock.Elapsed.TotalSeconds; forkMine.Picks++; }

    // ---------------------------------------------------------------- breathing: on, off, getting it back

    private bool forkBreathing;
    private double forkCatchAt = -1;
    private readonly System.Collections.Concurrent.ConcurrentQueue<(Vector3 At, float Volume, nint Who)> forkBreaths = new();

    private void ForkBreatheToggle() { forkCatchAt = -1; forkBreathing = !forkBreathing; }
    /// <summary>Out of breath now, calm again by and by.</summary>
    private void ForkCatchBreath() { forkBreathing = false; forkCatchAt = clock.Elapsed.TotalSeconds; }
    private bool ForkCatching => forkCatchAt >= 0;

    private void UpdateForkBreath() {
        var (depth, rate) = (0f, Fork.BreathRate);
        if(forkBreathing) depth = Fork.BreathDepth;
        else if(forkCatchAt >= 0) {
            var t = (float)((clock.Elapsed.TotalSeconds - forkCatchAt) / Fork.BreathRecovery);
            if(t >= 1) forkCatchAt = -1;
            // (in steps: a new state's sent for every change, and nobody sees a hundredth of a breath)
            else { (depth, rate) = BodyMath.CatchBreath(MathF.Round(t * 24f) / 24f, MathF.Max(Fork.BreathDepth, .85f), MathF.Max(Fork.BreathRate, 38f)); }
        }
        (forkMine.Depth, forkMine.Rate) = (depth, rate);
        while(forkBreaths.TryDequeue(out var breath)) if(Fork.BreathSound) PlaySound("rp_exhale_soft", breath.At, breath.Volume, source: breath.Who);
    }

    /// <summary>(The bone update) breathing out: heard, once a breath, the harder the louder.</summary>
    private unsafe void ForkBreathHeard(nint who, ForkShown s, Body body, hkaPose* pose, int head) {
        if(s.Exhaled || s.Depth < .4f || s.Phase < .48f) return;
        s.Exhaled = true;
        if(forkBreaths.Count < 8 && Read(pose, head, out var at, out _) && Root(who, out var rootAt, out var rootTurn, out var scale))
            forkBreaths.Enqueue((rootAt + Vector3.Transform(at * scale, rootTurn), .15f + .35f * s.Depth, who));
    }
}
