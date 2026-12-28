using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Hands go where you put them. Reaching: there's no spot too far round, too far off or too much for a shoulder - the hand's on it till you let go,
// the arm made longer for it if need be. And moved, turned and shaped once it's there.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- reaching

    private const float ForkWristMore = 35f * BodyMath.Deg;   // (a free hand's wrist bends this much further than one does)
    private const float ForkRollMore = 125f * BodyMath.Deg;   // (...and its forearm rolls on this much further: held at its end, the hand turned off its way and back from frame to frame)
    private const float ForkFarMost = 1f;      // (a hand still points at what's this much further than its arm: twice as far. Past that it comes off)

    /// <summary>Someone's arms go anywhere, as they've set it: you, an actor of yours (your settings), a pair (as they say; without the fork, no).</summary>
    private bool ForkFree(nint actor) => ForkArmsOf(actor) >= 0f;
    /// <summary>How much longer they get for it (0.5: half as long again). Below 0: as arms go.</summary>
    private float ForkArmsOf(nint actor) {
        var mine = Fork.FreeReach ? Fork.ArmStretch : -1f;
        return SelfActor() is { } me && me.Address == actor ? mine : RemoteFor(actor) is { } pair ? pair.Extras.Arms : IsActor(actor) || Client.IsGPosing ? mine : -1f;
    }

    /// <summary>(UI) further than an arm goes by itself, and yours take hold of it all the same.</summary>
    private bool ForkFar(float reach, float distance) => Fork.FreeReach && reach > 0 && distance <= reach * (1f + Fork.ArmStretch) * (1f + ForkFarMost - .1f);

    /// <summary>(The bone update, before an arm's bent to its spot) made longer, if it's too short for it: both halves alike, what's between them along.</summary>
    private unsafe void ForkArmLonger(HandHold hold, nint actor, Body body, hkaPose* pose, int upper, int fore, int hand, Vector3 wristTo, float dt, HashSet<int> touched) {
        // (hands put there by hand - not a hug's, a carry's, a partner animation's, nor hand in hand: those have their own way)
        if(hold.Finger || hold.Partner || hold.Titjob || hold.Fondle || hold.Leash || ZoneDef.All[hold.Zone].Kind == ZoneKind.Hand) return;
        var most = ForkArmsOf(actor);
        // (a hand flat on what a straight arm points at has its wrist bent as far as one goes, and to and fro over that edge from frame to frame)
        if(most >= 0f) hold.WristRoom = MathF.Max(hold.WristRoom, ForkWristMore);
        if(most <= 0f && hold.Longer <= 0f) return;
        if(!Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        if(!ArmRange(Vector3.Distance(shoulder, elbow), Vector3.Distance(elbow, wrist), 1f, out _, out var far)) return;
        var asked = Vector3.Distance(shoulder, wristTo) / far;
        var want = float.IsFinite(asked) ? Math.Clamp(BodyMath.ArmGrows(asked), 0f, MathF.Max(most, 0f)) : 0f;
        // (as it's asked, there and then - behind it, the elbow snapped straight and bent again. Only never all at once)
        var step = dt > 0f && hold.Weight > .02f ? Math.Clamp(dt, 0f, .1f) * 6f : 10f;
        hold.Longer += Math.Clamp(want - hold.Longer, -step, step);
        if(hold.Longer < 1e-4f) { hold.Longer = 0f; return; }
        ForkBoneLonger(body, pose, upper, fore, elbow - shoulder, hold.Longer, touched);
        ForkBoneLonger(body, pose, fore, hand, wrist - elbow, hold.Longer, touched);
    }

    /// <summary>(The bone update) the way the fingers go on someone: on along the forearm. Where that comes at the skin nearly straight there's next to no
    /// way in it - a straight arm's: this frame one way, the next the other - and they stay as they lie.</summary>
    private static Vector3 ForkFingersOn(HandHold hold, Vector3 wanted, Vector3 out_) {
        var lies = hold.SmoothFingers - out_ * Vector3.Dot(hold.SmoothFingers, out_);
        if(lies.LengthSquared() < .04f) return wanted;
        var along = hold.ForeWay - out_ * Vector3.Dot(hold.ForeWay, out_);
        var sure = BodyMath.Smooth((along.Length() - .12f) / .33f);
        return sure >= 1f ? wanted : TurnToward(Vector3.Normalize(lies), wanted, sure, out_);
    }

    /// <summary>What hangs on a bone, moved on along it as that gets longer: the next joint all the way, what sits halfway half the way.</summary>
    private static unsafe void ForkBoneLonger(Body body, hkaPose* pose, int bone, int next, Vector3 along, float by, HashSet<int> touched) {
        if(!Read(pose, bone, out var from, out _) || !(along.LengthSquared() > 1e-6f)) return;
        var parents = pose->Skeleton->ParentIndices;
        foreach(var index in Subtree(body, pose, bone)) {
            if(index == bone || parents[index] != bone || !Read(pose, index, out var at, out _)) continue;
            var share = index == next ? 1f : Math.Clamp(Vector3.Dot(at - from, along) / along.LengthSquared(), 0f, 1.2f);
            if(share > 1e-3f) MoveSubtree(body, pose, index, along * (by * share), touched);
        }
    }

    /// <summary>(...once it's bent there) its skin along with it: the arm's bones as long as they're drawn.</summary>
    private static unsafe void ForkArmDrawn(HandHold hold, Body body, hkaPose* pose, int side, int upper, int fore, int hand, HashSet<int> touched) {
        if(hold.Longer <= 0f || !Read(pose, upper, out var shoulder, out _) || !Read(pose, fore, out var elbow, out _) || !Read(pose, hand, out var wrist, out _)) return;
        void Grow(int bone, Vector3 along) {
            if(bone < 0 || !Read(pose, bone, out _, out var turn)) return;
            var way = Vector3.Abs(Vector3.Transform(BodyMath.Unit(along, Vector3.UnitX), Quaternion.Inverse(turn)));
            var to = BoneAt(pose, bone, hkaPose.PropagateOrNot.DontPropagate);
            if(to == null) return;
            // (along whichever of its own ways runs down the arm. A helper that's turned off it: left)
            var by = 1f + hold.Longer;
            if(way.X > .8f) to->Scale.X *= by; else if(way.Y > .8f) to->Scale.Y *= by; else if(way.Z > .8f) to->Scale.Z *= by; else return;
            touched.Add(bone);
        }
        Grow(upper, elbow - shoulder); Grow(BoneIndex(body, pose, ArmHelpers[side][0]), elbow - shoulder);
        Grow(fore, wrist - elbow); Grow(BoneIndex(body, pose, ArmHelpers[side][1]), wrist - elbow); Grow(BoneIndex(body, pose, ArmHelpers[side][2]), wrist - elbow);
    }
    private static readonly string[][] ArmHelpers = { new[] { "n_hkata_l", "n_hhiji_l", "n_hte_l" }, new[] { "n_hkata_r", "n_hhiji_r", "n_hte_r" } };

    // ---------------------------------------------------------------- moved once it's there

    private readonly HandTweak[] forkTweakLast = new HandTweak[2];

    /// <summary>A hand that can be moved from where it lies: on skin, a part or a horn - not in a grip, a stroke or another's hand, which go by their own.</summary>
    private static bool ForkMovable(HandHold hold) => !hold.Slap && !hold.Leash && !hold.Finger && !hold.Stroking && !hold.Pat && !hold.Titjob && !hold.Fondle && !hold.Partner &&
        (uint)hold.Zone < ZoneDef.All.Length && ZoneDef.All[hold.Zone].Kind is not (ZoneKind.Penis or ZoneKind.Balls or ZoneKind.Hand);

    private HandHold? ForkMovableHand(int side) => hands[side] is { Releasing: false } hold && ForkMovable(hold) ? hold : null;

    private void ForkTweak(HandHold hold, HandTweak to) { hold.Tweak = to.Tidy(); if((uint)hold.Side < 2) forkTweakLast[hold.Side] = hold.Tweak; }

    /// <summary>(UI) the wheel, the grab key held: the hand turned where it lies. False: that one's wheel does something else.</summary>
    private bool ForkWheelTurns(HandHold hold, float notches) {
        if(!Fork.WheelTurns || crouchWheelWanted || bendWheelWanted || !ForkMovable(hold) || ZoneDef.All[hold.Zone].Kind is ZoneKind.Ears or ZoneKind.Tail or ZoneKind.Hair) return false;
        var turn = hold.Tweak.Turn + notches * 7.5f;
        ForkTweak(hold, hold.Tweak with { Turn = turn - 360f * MathF.Round(turn / 360f) });
        return true;
    }

    /// <summary>(The bone update) a hand's own place changed to where its owner has moved it. OnSkin: laid back on the skin there.</summary>
    private void ForkMoved(HandHold hold, int side, bool onSkin, float unit, float dt, ref Vector3 palm, ref Vector3 face, ref Vector3 fingers) {
        hold.TweakShown = hold.TweakShown.Toward(hold.Tweak, dt > 0f ? BodyMath.Ease(Math.Clamp(dt, 0f, .1f), 13f) : 1f);
        hold.WristRoom = 0f;
        if(!hold.TweakShown.Any || !ForkMovable(hold)) return;
        var tweak = hold.TweakShown;
        var was = palm;
        var out_ = -face;
        var slides = onSkin && contactOn && (tweak.Fingers != 0 || tweak.Thumb != 0);
        if(slides) ContactsAll();
        var gap = slides ? SkinGap(palm) : 0f;
        (palm, face, fingers) = tweak.Put(side, palm, face, fingers, unit);
        // (moved along a rounded body: down or up to it again, not off along the flat - less and less, the further off the skin that is: off the body
        // altogether it's left where it's put)
        if(slides) {
            var there = SkinGap(palm - out_ * (tweak.Lift * unit));
            palm -= out_ * ((there - gap) * BodyMath.Smooth((SkinTrust - MathF.Abs(there)) / (SkinTrust * .5f)) * BodyMath.Smooth((SkinTrust - MathF.Abs(gap)) / (SkinTrust * .5f)));
        }
        if(!float.IsFinite(palm.X + palm.Y + palm.Z)) palm = was;
        // (turned by hand: that's how it goes, whatever a wrist would have to say)
        hold.WristRoom = MathF.Min(MathF.PI, (MathF.Abs(tweak.Turn) + MathF.Abs(tweak.Tilt) + MathF.Abs(tweak.Roll)) * BodyMath.Deg);
    }

    /// <summary>(The bone update, the fingers as they lie) closed or opened from there.</summary>
    private unsafe void ForkFingers(HandHold hold, Body body, hkaPose* pose, int side, Vector3 palmFacing, HashSet<int> touched) {
        var by = hold.TweakShown.Curl;
        if(MathF.Abs(by) < .1f || !ForkMovable(hold)) return;
        foreach(var finger in ForkFinger[side]) Curl(body, pose, finger, palmFacing, by, touched);
        Curl(body, pose, ForkThumb[side], palmFacing, by * .5f, touched);
    }
    private static readonly string[][][] ForkFinger = Array.ConvertAll(new[] { "l", "r" }, side => Array.ConvertAll(new[] { "hito", "naka", "kusu", "ko" }, f => new[] { $"j_{f}_a_{side}", $"j_{f}_b_{side}", $"iv_{f}_c_{side}" }));
    private static readonly string[][] ForkThumb = Array.ConvertAll(new[] { "l", "r" }, side => new[] { $"j_oya_a_{side}", $"j_oya_b_{side}" });

    // ---------------------------------------------------------------- sent, received (ForkState.cs)

    private void ForkHandsState(StringBuilder text) {
        if(Fork.FreeReach) text.Append(",\"hr\":").Append((int)MathF.Round(Fork.ArmStretch * 100f));
        var n = 0;
        for(var side = 0; side < 2; side++) {
            if(handsOwn[side] is not { Releasing: false, Place.On: true } hold || hold.Zone != ZoneDef.SkinZone) continue;
            Vector3 at = hold.Place.At * 1000f, way = hold.Place.Out * 100f;
            text.Append(n++ == 0 ? ",\"hp\":[" : ",").Append(FormattableString.Invariant($"[{side},{at.X:0},{at.Y:0},{at.Z:0}")).Append(way == Vector3.Zero ? "]" : FormattableString.Invariant($",{way.X:0},{way.Y:0},{way.Z:0}]"));
        }
        if(n > 0) text.Append(']');
        n = 0;
        for(var side = 0; side < 2; side++) {
            if(handsOwn[side] is not { Releasing: false } hold || !hold.Tweak.Any || !ForkMovable(hold)) continue;
            var t = hold.Tweak;
            text.Append(n++ == 0 ? ",\"hd\":[" : ",").Append(FormattableString.Invariant($"[{side},{t.Fingers * 1000:0},{t.Thumb * 1000:0},{t.Lift * 1000:0},{t.Turn:0},{t.Tilt:0},{t.Roll:0},{t.Curl:0}]"));
        }
        if(n > 0) text.Append(']');
    }

    private static void ReceiveForkHands(BodyExtras to, JsonElement x) {
        to.Arms = x.TryGetProperty("hr", out var arms) && arms.ValueKind == JsonValueKind.Number && arms.NumInt32(out var longer) ? Math.Clamp(longer, 0, (int)(ForkSettings.StretchMost * 100f)) / 100f : -1f;
        to.Tweaks[0] = to.Tweaks[1] = default;
        to.Places[0] = to.Places[1] = default;
        Span<float> v = stackalloc float[7];
        if(x.TryGetProperty("hd", out var list) && list.ValueKind == JsonValueKind.Array) {
            var read = 0;
            foreach(var one in list.EnumerateArray()) {
                if(++read > 2) break;
                if(ForkNumbers(one, 8, v, out var side) >= 7) to.Tweaks[side] = new HandTweak(v[0] / 1000f, v[1] / 1000f, v[2] / 1000f, v[3], v[4], v[5], v[6]).Tidy();
            }
        }
        if(x.TryGetProperty("hp", out list) && list.ValueKind == JsonValueKind.Array) {
            var read = 0;
            foreach(var one in list.EnumerateArray()) {
                if(++read > 2) break;
                var n = ForkNumbers(one, 4, v, out var side);
                if(n < 3) continue;
                var at = new Vector3(v[0], v[1], v[2]) / 1000f;
                if(at.Length() < 6f) to.Places[side] = new(true, at, n >= 6 ? BodyMath.Unit(new(v[3], v[4], v[5]), Vector3.Zero) : Vector3.Zero);
            }
        }

    }

    /// <summary>A list whose first is a hand's side and the rest numbers: how many of those there are.</summary>
    private static int ForkNumbers(JsonElement one, int least, Span<float> into, out int side) {
        side = 0;
        if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() is var length && length < least || one[0].ValueKind != JsonValueKind.Number || !one[0].NumInt32(out side) || side is not (0 or 1)) { side = 0; return 0; }
        var n = 0;
        for(; n < into.Length && n + 1 < length; n++) {
            if(one[n + 1].ValueKind != JsonValueKind.Number || !one[n + 1].NumSingle(out var value) || !float.IsFinite(value)) return 0;
            into[n] = value;
        }
        return n;
    }
}
