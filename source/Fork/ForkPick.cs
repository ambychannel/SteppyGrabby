using System;
using System.Collections.Generic;
using System.Numerics;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Putting a hand exactly where the mouse is. The skin under it is found by the look through the mouse (SkinRay.cs), the hand goes to that very
// place on it and not to the nearest of the skin's points - and on a head, hair and all: the hair isn't pulled, the head's held.
// Whose body the mouse takes is yours to say too: up close your own is in front of theirs.
public sealed partial class Plugin {
    internal const int PickAnyone = 0, PickThem = 1, PickMe = 2;

    /// <summary>A place on someone's skin. At: at rest (their model space), so it goes along with the skin wherever that gets to. Out: which way a hand on
    /// a head's hair faces it, at rest (zero: as the skin there does).</summary>
    private readonly record struct SkinPlace(bool On, Vector3 At, Vector3 Out);

    private (nint Who, int Vertex, SkinPlace Place) forkPicked;      // (the last one under the mouse)
    private readonly SkinRay forkRay = new();
    private readonly List<(nint Who, SkinCloud Cloud, PickState State, SkinVertex V)> forkRayOf = new();
    private float forkRaySize = 1f;

    /// <summary>(FindTargets) whether the mouse takes this one: whoever's set, never yourself seen through your own eyes - and whoever it has hold of already.</summary>
    private bool ForkPicks(nint who, bool self) {
        if(press != null && press.Target.Actor == who) return true;
        if(self && Fork.ExactSpot && !Client.IsGPosing && selfScoped == null && FirstPersonCamera()) return false;
        return Fork.PickWho switch { PickThem => !self, PickMe => self, _ => true };
    }

    private bool pickKeyWasDown;
    /// <summary>(UI) the key for it: only them, and back to anyone.</summary>
    private void UpdateForkPickKey() {
        var down = CapturingKey == 0 && HotDown("pickwho", Fork.PickKey);
        if(down && !pickKeyWasDown) { ForkPickWho(PickThem); Say("[Steppy & Grabby] the mouse takes " + (Fork.PickWho == PickThem ? "only them: it goes through your own body." : "anyone.")); }
        pickKeyWasDown = down;
    }

    private void ForkPickWho(int who) { Fork.PickWho = Fork.PickWho == who ? PickAnyone : who; Save(); }

    /// <summary>(MeshPick, before anyone's skin is gone through) whether it's told by the look through the mouse.</summary>
    private bool ForkLooksThere(Vector2 mouse) {
        forkRayOf.Clear();
        forkPicked = default;
        if(!Fork.ExactSpot || handDemoPick is not (0 or 3) || !MouseRay(mouse, out var eye, out var way)) return false;
        forkRay.Start(eye, way);
        return true;
    }

    /// <summary>(MeshPick, each skin point as it's now, in the world) near the look: counted.</summary>
    private void ForkSees(nint who, SkinCloud cloud, PickState state, SkinVertex v, Vector3 world, Quaternion turn, float size) {
        if(!forkRay.Near(world, size)) return;
        var facing = PickFacing(v, state);
        if(facing == Vector3.Zero) return;
        // (as MeshPick has it: what a hand can be put on, or takes hold of)
        var takes = pickWhole ? ForkSkinOk(cloud, v) : v.Kind != ZoneKind.Belly && (pickNoHair || config.UseHands && (ZoneDef.Touchable(v.Kind) || press is { Grabbing: true, Touch.Releasing: false } && press.Target.Actor == who && ZoneDef.GlidesOver(v.Kind) && config.ZoneOn(v.Kind)) ||
            v.Area == TouchArea.Hair && config.ZoneOn(ZoneKind.Hair) || v.Kind is not (ZoneKind.Body or ZoneKind.Skin) && config.ZoneOn(v.Kind));
        forkRaySize = size;
        forkRay.Add(forkRayOf.Count, world, Vector3.Transform(facing, turn), v.TwoSided || v.Area == TouchArea.Hair, takes, size);
        forkRayOf.Add((who, cloud, state, v));
    }

    /// <summary>(MeshPick) what the look comes to first. Null: nothing it can be sure of - told as ever then, by what's near the mouse.</summary>
    private (nint Who, SkinVertex V)? ForkSeen(float under) {
        if(forkRayOf.Count == 0 || forkRay.Look() is not { } place) return null;
        // (someone's hand in front of it - known by its bones, not its skin: that, as ever)
        foreach(var (_, v0, _, depth, distance, _) in pickCandidates) if(v0 == null && distance < under && depth < place.Depth) return null;
        var (who, cloud, state, v) = forkRayOf[place.Tag];
        var hands = pickWhole || !pickNoHair && config.UseHands;
        if(hands && (Fork.HoldHead || pickWhole) && v.Area == TouchArea.Hair) {
            if(ForkOnHead(who, cloud, state, v, place) is { } head) return (who, head);
            // (long hair, hanging clear of the head: what's behind it)
            if(forkRay.Look(tag => forkRayOf[tag].V.Area == TouchArea.Hair) is { } behind) { place = behind; (who, cloud, state, v) = forkRayOf[place.Tag]; }
        }
        if(ForkRestOf(who, cloud, state, v, place.At, place.Facing, out var rest, out _)) forkPicked = (who, v.Index, new(true, rest, Vector3.Zero));
        return (who, v);
    }

    /// <summary>A place on someone now, as it is at rest: by the bones that move a point beside it.</summary>
    private bool ForkRestOf(nint who, SkinCloud cloud, PickState state, SkinVertex v, Vector3 world, Vector3 facing, out Vector3 rest, out Vector3 out_) {
        rest = v.Rest; out_ = v.RestNormal;
        if(!Root(who, out var at, out var turn, out var scale)) return false;
        var m = default(Matrix4x4);
        var total = 0f;
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) {
            if((uint)v.Bones[k] >= (uint)state.Known.Length || state.Known[v.Bones[k]] != 1) continue;
            m += state.Move[v.Bones[k]] * v.Weights[k];
            total += v.Weights[k];
        }
        if(total < .01f || !Matrix4x4.Invert(m * (1f / total), out var undo)) return false;
        var back = Quaternion.Inverse(turn);
        rest = Vector3.Transform(Vector3.Transform(world - at, back) / scale, undo);
        out_ = BodyMath.Unit(Vector3.TransformNormal(Vector3.Transform(facing, back), undo), v.RestNormal);
        return float.IsFinite(rest.X + rest.Y + rest.Z);
    }

    // ---------------------------------------------------------------- a head

    /// <summary>A head at rest as an egg round its skin: the face's own, and what follows the skull. Half: half as wide, tall and deep as it is - zero, no telling.</summary>
    private static (Vector3 Middle, Vector3 Half) HeadEgg(SkinCloud cloud) {
        if(cloud.Head is { } known) return known;
        Vector3 low = new(float.MaxValue), high = new(float.MinValue);
        var n = 0;
        foreach(var v in cloud.Vertices) {
            if(!v.OwnSkin || v.Horn != 0 || v.Area == TouchArea.Hair || SkullShare(cloud, v) < .8f) continue;
            low = Vector3.Min(low, v.Rest); high = Vector3.Max(high, v.Rest);
            n++;
        }
        (Vector3, Vector3) egg = default;
        if(n >= 20) {
            // (by how wide it is: a face has no back to it as often as not, and a neck goes on down. A head's half as tall again, and a third deeper)
            var wide = (high.X - low.X) * .5f;
            var half = new Vector3(wide, wide * 1.45f, wide * 1.28f);
            egg = (new((low.X + high.X) * .5f, high.Y - half.Y, high.Z - half.Z), half);
        } else if(cloud.Rest.TryGetValue("j_kao", out var kao) && cloud.Rest.TryGetValue("j_kubi", out var neck) && Vector3.Distance(kao.At, neck.At) is > .02f and < .4f and var long_)
            egg = (kao.At + new Vector3(0, long_ * .75f, long_ * .12f), new Vector3(.75f, 1.1f, .95f) * long_);
        cloud.Head = egg;
        return egg;
    }

    /// <summary>How much of a point follows the skull itself, not the face's little bones, the ears' or the hair's.</summary>
    private static float SkullShare(SkinCloud cloud, SkinVertex v) {
        var share = 0f;
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) if((uint)v.Bones[k] < (uint)cloud.BoneNames.Count && cloud.BoneNames[v.Bones[k]] == "j_kao") share += v.Weights[k];
        return share;
    }

    private const float HairOnHead = .07f;     // (m: hair this far out from the head is still the head's, more or less - further, it hangs or stands off it)
    private const float HairPressed = .008f;   // (m: a hand on it presses it down)

    /// <summary>Hair under the mouse that lies on the head: the head, held there through it. The point it goes by. Null: that hair's off somewhere else.</summary>
    private SkinVertex? ForkOnHead(nint who, SkinCloud cloud, PickState state, SkinVertex hair, in SkinRay.Place place) {
        var (middle, half) = HeadEgg(cloud);
        if(half.X <= 0 || !ForkRestOf(who, cloud, state, hair, place.At, place.Facing, out var rest, out var facing)) return null;
        var from = rest - middle;
        var way = BodyMath.Unit(from, Vector3.UnitY);
        if(from.Length() > 1f / (way / half).Length() + HairOnHead) return null;
        // (hair's all edges and folds: out as the head itself does there, mostly)
        var round = BodyMath.Unit(way / (half * half), Vector3.UnitY);
        if(Vector3.Dot(facing, round) < 0) facing = -facing;
        var out_ = BodyMath.Unit(facing * .3f + round, round);
        rest -= out_ * HairPressed;
        // (it goes by the skull: a lock's own bones swing about, and the hand with them)
        var by = hair.Horn == 0 && SkullShare(cloud, hair) >= .85f ? hair : null;
        var nearest = float.MaxValue;
        if(by == null)
            foreach(var v in cloud.Vertices)
                if(ZoneDef.Touchable(v.Kind) && v.Horn == 0 && Vector3.DistanceSquared(v.Rest, rest) is var far && far < nearest && SkullShare(cloud, v) >= .85f) (nearest, by) = (far, v);
        if(by == null) return null;
        forkPicked = (who, by.Index, new(true, rest, out_));
        return by;
    }

    /// <summary>(Interaction.cs) the skin point under the mouse is a head's, held through its hair: no lock of it is pulled.</summary>
    private bool ForkHeadPicked(nint who, int vertex) => forkPicked.Who == who && forkPicked.Vertex == vertex && forkPicked.Place.Out != Vector3.Zero;

    /// <summary>(Interaction.cs) an ear's circle under the mouse, and its own skin known: that says whether the mouse is on it - its circle's half the head up close.</summary>
    private bool ForkEarsBySkin(nint who) {
        if(!Fork.ExactSpot || !skins.TryGetValue(who, out var cloud) || !cloud.Done) return false;
        return cloud.EarSkin ??= cloud.Vertices.Exists(v => v.Kind == ZoneKind.Ears);
    }

    // ---------------------------------------------------------------- the hand, there

    /// <summary>The place that goes with a skin point, if that's the one last under the mouse.</summary>
    private SkinPlace ForkPlaceFor(nint who, int vertex) => vertex >= 0 && forkPicked.Who == who && forkPicked.Vertex == vertex ? forkPicked.Place : default;

    /// <summary>(UI) a hand slid to where the mouse is: there exactly. It lands again for it (true), gliding over.</summary>
    private bool ForkSlid(HandHold hold, nint who, int vertex) {
        var to = ForkPlaceFor(who, vertex);
        if(to == hold.Place) return false;
        hold.Place = to;
        return true;
    }

    /// <summary>(The bone update) a hand landing on its spot: where exactly it lies from now on.</summary>
    private static void ForkLands(HandHold hold, SkinCloud cloud) {
        var v = hold.SpotVertex;
        // (on yourself, moved to a spot its arm can have: that spot's own middle)
        var there = hold.Place.On && hold.Zone == ZoneDef.SkinZone && v == hold.ClickedVertex && (uint)v < (uint)cloud.Vertices.Count &&
            Vector3.Distance(cloud.Vertices[v].Rest, hold.Place.At) < (hold.Place.Out == Vector3.Zero ? .05f : .16f);
        hold.Landed = there ? (cloud, v, hold.Place) : default;
    }

    /// <summary>(The bone update) where a hand's spot is right now: that very place on the skin, not the middle of the points round it.</summary>
    private unsafe void ForkExactSpot(HandHold hold, Body body, hkaPose* pose, SkinCloud cloud, ref Vector3 spot, ref Vector3 facing) {
        if(!hold.Landed.Place.On || hold.Landed.Cloud != cloud) return;
        if(!RestNow(body, pose, cloud, cloud.Vertices[hold.Landed.Vertex], hold.Landed.Place.At, hold.Landed.Place.Out, out var at, out var out_)) return;
        spot = at;
        if(hold.Landed.Place.Out != Vector3.Zero) facing = BodyMath.Unit(out_, facing);
    }
}
