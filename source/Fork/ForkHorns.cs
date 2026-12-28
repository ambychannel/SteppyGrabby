using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Horns: found on anyone as their skin's read (HornShape.cs: by their shape, whichever model has them), and held by closing the hand round them.
// To everything else a horn's more of the skin a hand can rest on - picked, slid along and sent to pairs as that. Only how the hand's posed there is new.
public sealed partial class Plugin {
    /// <summary>A mesh of a head's with horns in it: kept till the rest of the skin's been read.</summary>
    private sealed record HornMesh(string Name, MdlReader.MeshData Mesh, Vector3[] At, Vector3[] Facing, List<HornShape.Horn> Horns, bool OwnSkin, bool Face);

    private static bool HornRigid(string bone) => bone is "j_kao" || bone.StartsWith("j_ex_met", StringComparison.Ordinal) ||
        bone.StartsWith("j_ex_h", StringComparison.Ordinal) || bone.StartsWith("j_ex_top", StringComparison.Ordinal);

    /// <summary>(Reading someone's skin) one of their models, looked at for horns and for what it covers. Nothing in it may keep the skin itself from being read.</summary>
    private static void ForkLooks(SkinCloud cloud, string file, string slot, ushort race, MdlReader model, Func<string, RaceDeformer.Affine>? reshape, List<HornMesh> found) {
        for(var i = 0; i < model.Meshes.Count; i++)
            try {
                CoversIn(cloud, slot, model.Meshes[i], reshape);
                if(HornsIn(cloud, $"{file}#{i}", slot, race, model.Meshes[i], reshape) is { } horns) found.Add(horns);
            } catch(Exception ex) { Log.Warning($"[horns] {Path.GetFileName(file)} mesh {i} couldn't be looked at: {ex.GetType().Name}: {ex.Message}"); }
    }

    /// <summary>(Reading someone's skin) the horns in one mesh. Null: none, or nothing of it's on a head.</summary>
    private static HornMesh? HornsIn(SkinCloud cloud, string name, string slot, ushort race, MdlReader.MeshData mesh, Func<string, RaceDeformer.Affine>? reshape) {
        if(mesh.Hidden || mesh.Triangles is not { Count: >= 60 } triangles || slot is "til" or "zer" or "glv" or "sho") return null;
        // (a face without horns has ears of its own, as long and nearly as round: only an Au Ra's face is looked at)
        // (...and there they may hang on the bones that are other people's ears)
        var face = slot == "fac";
        if(face && race / 100 is not (13 or 14) && cloud.Race / 100 is not (13 or 14)) return null;
        var rigid = Array.ConvertAll(mesh.Bones, b => HornRigid(b) || face && b.StartsWith("j_mimi", StringComparison.Ordinal));
        if(Array.IndexOf(rigid, true) < 0 || IsHairMaterial(mesh.Material) || IsNailMaterial(mesh.Material)) return null;
        // (the "etc" material's the brows and lashes - and, on some faces, the horns)
        var material = Path.GetFileName(mesh.Material).ToLowerInvariant();
        if(material.Contains("_iri") || material.Contains("eye") || material.Contains("teeth") || material.Contains("tongue")) return null;
        var count = mesh.Vertices.Count;
        Vector3[] at = new Vector3[count], facing = new Vector3[count];
        var on = new bool[count];
        var any = 0;
        for(var i = 0; i < count; i++) {
            var (p, normal, slots, weights) = mesh.Vertices[i];
            float all = 0, held = 0;
            for(var k = 0; k < slots.Length && k < weights.Length; k++) if(slots[k] < rigid.Length) { all += weights[k]; if(rigid[slots[k]]) held += weights[k]; }
            if(all <= 0 || held < all * .85f) continue;
            on[i] = true;
            any++;
            if(reshape == null) { (at[i], facing[i]) = (p, normal); continue; }
            // (made for another race: as the skin's own points are)
            for(var k = 0; k < slots.Length && k < weights.Length; k++) {
                if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                var m = reshape(mesh.Bones[slots[k]]);
                at[i] += m.Apply(p) * (weights[k] / all);
                facing[i] += (m.Apply(normal) - m.Apply(Vector3.Zero)) * (weights[k] / all);
            }
        }
        if(any < 24) return null;
        var kept = new List<int>(triangles.Count);
        for(var t = 0; t + 2 < triangles.Count; t += 3) {
            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            if((uint)a < count && (uint)b < count && (uint)c < count && on[a] && on[b] && on[c]) { kept.Add(a); kept.Add(b); kept.Add(c); }
        }
        var head = cloud.Rest.TryGetValue("j_kao", out var kao) ? kao.At + new Vector3(0, .06f, .01f) : new Vector3(0, 1.5f, 0);
        var horns = HornShape.Find(at, facing, kept, head);
        return horns.Count == 0 ? null : new(name, mesh, at, facing, horns, IsSkinMaterial(mesh.Material), face);
    }

    /// <summary>(Reading someone's skin, every other point in its place) the horns' points: marked where they're there already, added where they aren't.</summary>
    private static void AddHorns(SkinCloud cloud, List<HornMesh> found, Func<string, int> slotOf) {
        if(found.Count == 0) return;
        var had = cloud.Vertices.Count;
        try { HornsAdded(cloud, found, slotOf); }
        catch(Exception ex) {
            Log.Warning($"[horns] left out: {ex.GetType().Name}: {ex.Message}");
            if(cloud.Vertices.Count > had) cloud.Vertices.RemoveRange(had, cloud.Vertices.Count - had);
            foreach(var v in cloud.Vertices) v.Horn = 0;
            cloud.Horns = Array.Empty<HornShape.Horn>();
            cloud.HornsForEars = false;
        }
    }

    private static void HornsAdded(SkinCloud cloud, List<HornMesh> found, Func<string, int> slotOf) {
        const float fine = .001f, cube = .008f;
        var horns = new List<HornShape.Horn>();
        var known = new Dictionary<long, byte>();
        var added = new List<SkinVertex>();
        foreach(var from in found)
            foreach(var horn in from.Horns) {
                if(horns.Count >= 24) break;
                cloud.HornsForEars |= from.Face;
                horns.Add(horn);
                var number = (byte)horns.Count;
                var model = StringComparer.OrdinalIgnoreCase.GetHashCode(from.Name + "#horn");
                foreach(var i in horn.Of) {
                    var (_, _, slots, weights) = from.Mesh.Vertices[i];
                    var bones = new List<int>();
                    var shares = new List<float>();
                    float total = 0, most = 0;
                    var top = string.Empty;
                    for(var k = 0; k < slots.Length && k < weights.Length; k++) {
                        if(weights[k] <= 0 || slots[k] >= from.Mesh.Bones.Length) continue;
                        var bone = from.Mesh.Bones[slots[k]];
                        if(!cloud.Rest.ContainsKey(bone)) continue;
                        bones.Add(slotOf(bone)); shares.Add(weights[k]);
                        total += weights[k];
                        if(weights[k] > most) (most, top) = (weights[k], bone);
                    }
                    if(!(total > 0)) continue;
                    for(var dx = -1; dx <= 1; dx++) for(var dy = -1; dy <= 1; dy++) for(var dz = -1; dz <= 1; dz++)
                        known.TryAdd(CubeKey(from.At[i] + new Vector3(dx, dy, dz) * fine, fine), number);
                    added.Add(new SkinVertex { Rest = from.At[i], RestNormal = BodyMath.Unit(from.Facing[i], Vector3.Zero), Bones = bones.ToArray(), Weights = shares.ConvertAll(w => w / total).ToArray(),
                        Kind = ZoneKind.Skin, PartBone = top, OwnSkin = from.OwnSkin, Model = model, Horn = number });
                }
            }
        var taken = new HashSet<long>();
        foreach(var v in cloud.Vertices)
            if(v.Kind is ZoneKind.Skin or ZoneKind.Ears && known.TryGetValue(CubeKey(v.Rest, fine), out var number)) { v.Kind = ZoneKind.Skin; v.Horn = number; taken.Add(CubeKey(v.Rest, cube)); }
        foreach(var v in added) if(taken.Add(CubeKey(v.Rest, cube))) cloud.Vertices.Add(v);
        cloud.Horns = horns.ToArray();
    }

    /// <summary>(UI) this one's face has horns where others have ears: no ear there to take hold of - its circle stood in front of the horn, and
    /// took a grab to where an ear's tip would have been.</summary>
    private bool HornsForEars(nint actor) => Fork.GripHorns && skins.TryGetValue(actor, out var cloud) && cloud.Done && cloud.HornsForEars;

    /// <summary>How many horns were found on someone (null: their skin's not read, or not yet).</summary>
    private int? HornsOn(nint actor) => skins.TryGetValue(actor, out var cloud) && cloud.Done ? cloud.Horns.Length : null;

    // ---------------------------------------------------------------- held

    /// <summary>The horn a hand's spot is on, if it's to be held by it.</summary>
    private HornShape.Horn? HornUnder(HandHold hold) {
        if(!Fork.GripHorns || hold.Zone != ZoneDef.SkinZone || hold.Slap || hold.Claw || hold.ClickedVertex < 0 || !skins.TryGetValue(hold.Actor, out var cloud) || !cloud.Done || cloud.Horns.Length == 0) return null;
        if(hold.ClickedCloud != cloud) SameSpotIn(hold, cloud);   // (their skin read again: other gear on)
        if(hold.ClickedCloud != cloud || hold.ClickedVertex >= cloud.Vertices.Count || cloud.Vertices[hold.ClickedVertex].Horn is not (> 0 and var number) || number > cloud.Horns.Length) return null;
        return cloud.Horns[number - 1];
    }

    private const float HornRoom = .022f;      // (m: a hand's middle this far from its ends - as far as there's horn for it)

    /// <summary>(The bone update) a hand on a horn: where along it, which way that runs and how thick it is now - for the grip that closes round things.
    /// Moved along it, the hand slides there. False: not on one.</summary>
    private unsafe bool HornGripNow(HandHold hold, float dt) {
        if(HornUnder(hold) is not { } horn || !ObjectAlive(hold.Actor)) return false;
        var cloud = hold.ClickedCloud!;
        var v = cloud.Vertices[hold.ClickedVertex];
        var room = MathF.Min(HornRoom, horn.Length * .3f);
        var to = Math.Clamp(horn.Along(v.Rest), room, horn.Length - room);
        if(hold.HornOf != horn) (hold.HornOf, hold.HornAlong) = (horn, to);
        else hold.HornAlong += (to - hold.HornAlong) * BodyMath.Ease(Math.Clamp(dt, 0f, .1f), 11f);
        var pose = Pose(hold.Actor, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(hold.Actor, out var rootAt, out var rootTurn, out var rootScale)) return hold.OnHorn;
        var (rest, way, round) = horn.At(hold.HornAlong);
        if(!RestNow(BodyFor(hold.Actor), pose, cloud, v, rest, way, out var at, out var runs)) return hold.OnHorn;
        hold.GripPointWorld = rootAt + Vector3.Transform(at * rootScale, rootTurn);
        hold.ShaftDirWorld = BodyMath.Unit(Vector3.Transform(runs, rootTurn), Vector3.UnitY);
        hold.HornRound = round * rootScale.Y;
        return true;
    }

    /// <summary>A place at rest, and a way there, going with a skin point's bones: now (its character's model space).</summary>
    private unsafe bool RestNow(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v, Vector3 rest, Vector3 way, out Vector3 at, out Vector3 runs) {
        at = runs = default;
        var total = 0f;
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) {
            if(!SkinBoneNow(body, pose, cloud, v.Bones[k], out var m)) continue;
            at += Vector3.Transform(rest, m) * v.Weights[k];
            runs += Vector3.TransformNormal(way, m) * v.Weights[k];
            total += v.Weights[k];
        }
        if(total < .01f) return false;
        at /= total;
        return float.IsFinite(at.X + at.Y + at.Z);
    }

    /// <summary>(UI) a hand round a horn, dragged: it goes along the horn while the mouse is anywhere near it - what's beside or behind it isn't
    /// where it goes. The skin point it goes to (what was picked, once the mouse is well off the horn).</summary>
    private int HornStays(HandHold hold, SkinCloud cloud, int picked, Vector2 mouse) {
        if(HornUnder(hold) is not { } horn || picked >= 0 && picked < cloud.Vertices.Count && cloud.Vertices[picked].Horn == cloud.Vertices[hold.ClickedVertex].Horn) return picked;
        var number = cloud.Vertices[hold.ClickedVertex].Horn;
        var near = MathF.Pow(70f * UiScale, 2f);
        var best = picked;
        foreach(var v in cloud.Vertices)
            if(v.Horn == number && SkinTarget(hold.Actor, v.Index, out var target) && Vector2.DistanceSquared(target.Screen, mouse) is var far && far < near) (near, best) = (far, v.Index);
        return best;
    }
}
