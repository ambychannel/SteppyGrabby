using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Aftertouch.Render;
using FFXIVClientStructs.Havok.Animation.Rig;

namespace GrabbySlappy;

// Biting: a kiss with the teeth. The same lean, the same reach, the same permission - the mouth opens on the way in and shuts as it lands.
// Nails: a hand resting on skin, slid along it, its fingertips dug in. Both leave marks: dents or lines that go with the skin and fade.
// Every nail leaves its own line, from where that fingertip really is - and only on bare skin: what's worn over it takes none.
// The marks are drawn as the props' smoke is (RpSmoke.cs), small dabs lying flat on the skin - nothing of anyone's textures or models is touched.
//   - On a pair: only one who has the fork and hasn't turned marks off. On you: only from pairs whose touch you take, and not with "Marks on me" off.
public sealed partial class Plugin {
    // ---------------------------------------------------------------- the marks

    private sealed record MarkPoint(OwnPoint Own, float Size, float Strong = 1f);
    private sealed class SkinMark {
        public nint Who;
        public string Ident = string.Empty, From = string.Empty;     // (whose skin; who left it - empty: you)
        public int Seq;
        public bool Scratch, Lips, Red;                              // (none of them: a bite)
        public Vector3 Tint;                                         // (lips: the colour that came off them)
        public float Hard = .4f;                                     // (a bite: how hard. Slapped: how red)
        public bool Bled;                                            // (a bite that's gone through: since when, which way down is there, how much)
        public double BledAt;
        public float Bleeds;
        public Vector3 Down;
        public int BleedsRead = -1;
        public Vector3? RestAt;                                      // (where on the skin at rest: found again there in another outfit, whose points have other numbers)
        public int From0 = -1;                                       // (...the skin point there, of the reading Lines were made for)
        public MarkPoint[][] Trickles = Array.Empty<MarkPoint[]>();
        public volatile int[] Path = Array.Empty<int>();                      // (skin points: a bite's one; an older version's scratch, from one end to the other)
        public volatile Vector3[][]? Nails;                          // (a scratch: each nail's line, places on the skin at rest)
        public string? Packed;                                       // (...as they're sent - null: not put together yet)
        public float Turn;                                           // (a bite: how the mouth was turned, degrees)
        public double At;
        public int Read = -1;                                        // (which reading of the skin Lines were made for)
        public MarkPoint[][] Lines = Array.Empty<MarkPoint[]>();     // (a bite: one line of dents, not joined up)
    }

    private volatile SkinMark[] forkMarks = Array.Empty<SkinMark>();
    private int forkMarkSeq = Environment.TickCount & 0xFFFFFF;      // (never the same as before the plugin was last loaded)
    private const int ForkMarksMost = 40, ForkPathMost = 9, ForkDabsMost = 1000;
    private const float ForkMarksWithin = 14f;

    private SkinMark ForkMark(nint who, bool scratch, int[] path, float turn, string from, int seq, Vector3[][]? nails = null) {
        return ForkMark(new SkinMark { Who = who, From = from, Seq = seq, Scratch = scratch, Path = path, Nails = nails, Turn = turn });
    }
    private SkinMark ForkMark(SkinMark mark) {
        (mark.Ident, mark.At) = (IdentOf(mark.Who), clock.Elapsed.TotalSeconds);
        var all = new List<SkinMark>(forkMarks) { mark };
        if(all.Count > ForkMarksMost) all.RemoveRange(0, all.Count - ForkMarksMost);
        forkMarks = all.ToArray();
        return mark;
    }

    internal void ForkMarksClear() { forkMarks = Array.Empty<SkinMark>(); slapSpots.Clear(); }

    /// <summary>Your teeth or nails leave something on this one: yourself, an NPC, a pair with the fork who hasn't turned it off.</summary>
    private bool ForkMarksOn(nint who) {
        if(!ForkMay(who)) return false;
        if(SelfActor() is { } me && me.Address == who) return true;
        return RemoteFor(who) is { } pair ? pair.Extras is { Heard: true, MarksOff: false } : !IsPlayer(who) || LocalOne(who) || Client.IsGPosing;
    }

    private void ForkMarksState(StringBuilder text) {
        var now = clock.Elapsed.TotalSeconds;
        var sent = 0;
        for(var i = forkMarks.Length - 1; i >= 0 && sent < ForkMarksSent; i--) {
            var m = forkMarks[i];
            if(m.From.Length > 0 || m.Ident.Length == 0 || m.Path.Length == 0 || m.Lips || m.Red || now - m.At > ForkMarkSentFor) continue;
            // (a bite: 100 and how hard. To an older version anything but 1 is just a bite)
            text.Append(sent++ == 0 ? ",\"m\":[" : ",").Append('[').Append(m.Seq).Append(",\"").Append(m.Ident).Append("\",").Append(m.Scratch ? 1 : 100 + (int)MathF.Round(m.Hard * 100f)).Append(',').Append((int)MathF.Round(m.Turn));
            foreach(var v in m.Path) text.Append(',').Append(v);
            text.Append(']');
        }
        if(sent > 0) text.Append(']');
        // (the nails' lines: a name of their own - 1.0 knows a scratch only as the palm's way. The newest, as many as there's room for)
        int lines = 0, letters = 0;
        for(var i = forkMarks.Length - 1; i >= 0 && lines < ForkMarksSent; i--) {
            var m = forkMarks[i];
            if(m.From.Length > 0 || m.Ident.Length == 0 || m.Nails is not { } nails || now - m.At > ForkMarkSentFor) continue;
            var packed = m.Packed ??= BodyMath.NailsPacked(nails);
            if(packed.Length == 0 || (letters += packed.Length) > ForkNailsSentMost) break;
            text.Append(lines++ == 0 ? ",\"n\":[" : ",").Append('[').Append(m.Seq).Append(",\"").Append(m.Ident).Append("\",\"").Append(packed).Append("\"]");
        }
        if(lines > 0) text.Append(']');
        ForkLipsState(text, now);
    }

    /// <summary>A mark a pair says they made: whose skin it's on, if it may be shown there.</summary>
    private bool TakesForkMark(RemotePlayer remote, string ident, int seq, bool teeth, out nint whom) {
        whom = 0;
        if(remote.MarksGone.Contains(seq)) return false;
        var me = Objects.LocalPlayer?.Address ?? 0;
        whom = ident == MyIdent() ? me : byIdent.TryGetValue(ident, out var found) ? found : 0;
        if(!ForkTheirsMay(remote, whom)) return false;
        if(whom == me && teeth && !KissAccepted(remote.Uid)) return false;   // (a mouth on you: only one you take kisses from)
        if(whom == me ? !Fork.MarksOnMe : whom != remote.Owner && RemoteFor(whom) is not { Extras: { Heard: true, MarksOff: false } }) return false;
        if(remote.MarksGone.Count > 200) remote.MarksGone.Clear();
        remote.MarksGone.Add(seq);   // (had once: wiped off or faded, it doesn't come back while they still send it)
        return true;
    }

    private void ReceiveForkMarks(RemotePlayer remote, JsonElement x) {
        ReceiveForkLips(remote, x);
        if(x.TryGetProperty("n", out var nails) && nails.ValueKind == JsonValueKind.Array) {
            var had = 0;
            foreach(var one in nails.EnumerateArray()) {
                if(++had > ForkMarksSent) break;
                if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() != 3 || !one[0].NumInt32(out var seq) || one[1].ValueKind != JsonValueKind.String || one[2].ValueKind != JsonValueKind.String) continue;
                var packed = one[2].GetString();
                // (still being made: the same one, longer now)
                if(Array.Find(forkMarks, m => m.From == remote.Uid && m.Seq == seq) is { } known) {
                    if(known.Packed != packed && known.Nails != null && BodyMath.NailsRead(packed) is { } longer) (known.Nails, known.Packed, known.Read) = (longer, packed, -1);
                    continue;
                }
                if(BodyMath.NailsRead(packed) is { } lines && TakesForkMark(remote, one[1].GetString() ?? string.Empty, seq, false, out var on))
                    ForkMark(on, true, Array.Empty<int>(), 0f, remote.Uid, seq, lines).Packed = packed;
            }
        }
        if(!x.TryGetProperty("m", out var list) || list.ValueKind != JsonValueKind.Array) return;
        var read = 0;
        foreach(var one in list.EnumerateArray()) {
            if(++read > ForkMarksSent) break;
            if(one.ValueKind != JsonValueKind.Array || one.GetArrayLength() is < 5 or > 4 + ForkPathMost || !one[0].NumInt32(out var seq) || one[1].ValueKind != JsonValueKind.String ||
               !one[2].NumInt32(out var kind) || !one[3].NumInt32(out var turn)) continue;
            var ident = one[1].GetString() ?? string.Empty;
            var path = new int[one.GetArrayLength() - 4];
            var good = true;
            for(var i = 0; i < path.Length; i++) good &= one[4 + i].NumInt32(out path[i]) && path[i] is >= 0 and < 1000000;
            if(!good) continue;
            // (a scratch still being made: the same one, longer now)
            if(Array.Find(forkMarks, m => m.From == remote.Uid && m.Seq == seq) is { } had) {
                if(had.Path.Length < path.Length) { had.Path = path; had.Read = -1; }
                if(kind > 100) had.Hard = MathF.Max(had.Hard, Math.Clamp(kind - 100, 0, 100) / 100f);   // (and harder)
                continue;
            }
            if(path.Length > 0 && TakesForkMark(remote, ident, seq, kind != 1, out var whom))
                ForkMark(new SkinMark { Who = whom, From = remote.Uid, Seq = seq, Scratch = kind == 1, Path = path, Turn = Math.Clamp(turn, -180, 180), Hard = kind >= 100 ? Math.Clamp(kind - 100, 0, 100) / 100f : .4f });
        }
    }

    /// <summary>(UI, every frame) faded, or whose they were gone: away. The drawing's own things made ready.</summary>
    private void UpdateForkMarks() {
        while(forkBites.TryDequeue(out var bite)) ForkBit(bite);
        UpdateForkBite();
        UpdateForkPrints();
        if(forkMarks.Length == 0) return;
        ForkPictures();
        var now = clock.Elapsed.TotalSeconds;
        var life = Fork.MarkMinutes * 60.0;
        var me = Objects.LocalPlayer?.Address ?? 0;
        // (someone who's zoned and come back is another object: found again by who they are)
        foreach(var m in forkMarks)
            if(!ObjectAlive(m.Who) && m.Ident.Length > 0) m.Who = m.Ident == MyIdent() ? me : byIdent.TryGetValue(m.Ident, out var again) ? again : 0;
        if(Array.Exists(forkMarks, m => now - m.At > life || m.Who == me && m.From.Length > 0 && !Fork.MarksOnMe || m.Ident.Length == 0 && !ObjectAlive(m.Who)))
            forkMarks = Array.FindAll(forkMarks, m => now - m.At <= life && !(m.Who == me && m.From.Length > 0 && !Fork.MarksOnMe) && (m.Ident.Length > 0 || ObjectAlive(m.Who)));
    }

    private Task? forkPictures;

    /// <summary>The picture the dabs are drawn with, out of the props' pack: only that one. The props themselves (some 230 MB unpacked, the first time)
    /// are got ready for whoever takes one in hand - not for a bite.</summary>
    private void ForkPictures() {
        if(smokePictures != null || forkPictures != null) return;
        forkPictures = Task.Run(() => {
            try {
                using var packed = RpPack() ?? throw new FileNotFoundException("the props are missing from the plugin");
                var read = ForkAtlas(packed);
                smokePictures ??= read;
            } catch(Exception ex) { Log.Warning(ex, "[marks] nothing to draw them with"); }
        });
    }

    private static byte[] ForkAtlas(Stream packed) {
        using var zip = new ZipArchive(packed, ZipArchiveMode.Read);
        var entry = zip.GetEntry("smoke/atlas.r8") ?? throw new FileNotFoundException("smoke/atlas.r8 isn't in the props' pack");
        var all = new byte[entry.Length];
        using var from = entry.Open();
        from.ReadExactly(all);
        return all;
    }

    // ---------------------------------------------------------------- a mark's shape, on the skin at rest

    /// <summary>Skin itself, that marks may go on: the body's or the face's own - nothing worn, no hair, no horn. (A body with no skin
    /// that says so - a creature's: all of it.)</summary>
    private static bool ForkMarkable(SkinCloud cloud, SkinVertex v) {
        if(v.Marks != 0) return v.Marks > 0;   // (asked for hundreds of points a line: told once)
        var takes = v.Horn == 0 && v.Area != TouchArea.Hair && ForkSkinOk(cloud, v) && (v.OwnSkin || !(cloud.HasOwnSkin ??= cloud.Vertices.Exists(o => o.OwnSkin)));
        v.Marks = (sbyte)(takes ? 1 : -1);
        return takes;
    }

    /// <summary>(Reading someone's skin) where one worn mesh is, all of its surface: a garment's own points can be centimetres apart.</summary>
    private static void CoversIn(SkinCloud cloud, string slot, MdlReader.MeshData mesh, Func<string, RaceDeformer.Affine>? reshape) {
        if(mesh.Hidden || mesh.Triangles is not { Count: >= 3 } triangles || slot is "hir" or "til" or "zer" or "fac") return;
        if(IsSkinMaterial(mesh.Material) || IsHairMaterial(mesh.Material) || IsNailMaterial(mesh.Material) || IsEyesOrMouth(mesh.Material)) return;
        const float cube = .01f, fine = .007f;
        var cover = cloud.Cover ??= new HashSet<long>();
        var at = new Vector3[mesh.Vertices.Count];
        for(var i = 0; i < at.Length; i++) {
            var (p, _, slots, weights) = mesh.Vertices[i];
            if(reshape == null) { at[i] = p; continue; }
            var all = 0f;
            for(var k = 0; k < slots.Length && k < weights.Length; k++) {
                if(weights[k] <= 0 || slots[k] >= mesh.Bones.Length) continue;
                at[i] += reshape(mesh.Bones[slots[k]]).Apply(p) * weights[k];
                all += weights[k];
            }
            at[i] = all > .01f ? at[i] / all : p;
        }
        for(var t = 0; t + 2 < triangles.Count; t += 3) {
            if((uint)triangles[t] >= at.Length || (uint)triangles[t + 1] >= at.Length || (uint)triangles[t + 2] >= at.Length) continue;
            Vector3 a = at[triangles[t]], b = at[triangles[t + 1]], c = at[triangles[t + 2]];
            var longest = MathF.Sqrt(MathF.Max(Vector3.DistanceSquared(a, b), MathF.Max(Vector3.DistanceSquared(b, c), Vector3.DistanceSquared(c, a))));
            if(!(longest < 1.5f)) continue;   // (nothing's that big: a broken point)
            var pieces = Math.Max(1, (int)MathF.Ceiling(longest / fine));
            for(var i = 0; i <= pieces; i++) for(var j = 0; j <= pieces - i; j++) cover.Add(CubeKey(a + (b - a) * (i / (float)pieces) + (c - a) * (j / (float)pieces), cube));
        }
    }

    /// <summary>Something's worn over a place on the skin at rest: right on it, or up to two centimetres off it.</summary>
    private static bool ForkCovered(SkinCloud cloud, Vector3 rest, Vector3 normal) {
        if(cloud.Cover is not { } cover) return KeptWornAlong(cloud, rest, normal) != null;   // (read without its triangles: by its points)
        if(cover.Count == 0) return false;
        var side = BodyMath.Unit(Vector3.Cross(normal, MathF.Abs(normal.Y) < .9f ? Vector3.UnitY : Vector3.UnitX), Vector3.UnitX) * .004f;
        var other = Vector3.Cross(normal, side);
        for(var off = -.002f; off <= .021f; off += .0055f) {
            var at = rest + normal * off;
            if(cover.Contains(CubeKey(at, .01f)) || cover.Contains(CubeKey(at + side, .01f)) || cover.Contains(CubeKey(at - side, .01f)) || cover.Contains(CubeKey(at + other, .01f)) || cover.Contains(CubeKey(at - other, .01f))) return true;
        }
        return false;
    }

    /// <summary>A place on bare skin near a spot at rest: on the surface between the skin points round it, going with all of their bones.
    /// Null: no skin that near, or something's worn over it.</summary>
    private static MarkPoint? MarkOn(SkinCloud cloud, Vector3 spot, Vector3 facing, float size, float within = .025f) {
        Span<(int At, float Far)> near = stackalloc (int, float)[4];
        var n = 0;
        foreach(var i in RestNear(cloud, spot)) {
            var v = cloud.Vertices[i];
            var far = Vector3.DistanceSquared(v.Rest, spot);
            if(far >= within * within || n == 4 && far >= near[3].Far || Vector3.Dot(v.RestNormal, facing) < .15f || !ForkMarkable(cloud, v)) continue;
            var place = n < 4 ? n++ : 3;
            for(; place > 0 && near[place - 1].Far > far; place--) near[place] = near[place - 1];
            near[place] = (i, far);
        }
        if(n == 0) return null;
        // (each point's own surface there, the nearer the more: a line across them neither steps nor cuts through)
        Vector3 at = default, normal = default;
        var all = 0f;
        var bones = new List<int>(8);
        var weights = new List<float>(8);
        for(var k = 0; k < n; k++) {
            var v = cloud.Vertices[near[k].At];
            var out_ = BodyMath.Unit(v.RestNormal, facing);
            var by = MathF.Pow(1.05f - MathF.Sqrt(near[k].Far) / within, 2f) + .001f;
            at += (spot - out_ * Vector3.Dot(spot - v.Rest, out_)) * by;
            normal += out_ * by;
            all += by;
            for(var b = 0; b < v.Bones.Length && b < v.Weights.Length; b++) {
                var known = bones.IndexOf(v.Bones[b]);
                if(known < 0) { bones.Add(v.Bones[b]); weights.Add(v.Weights[b] * by); } else weights[known] += v.Weights[b] * by;
            }
        }
        at /= all;
        normal = BodyMath.Unit(normal, facing);
        for(var b = bones.Count - 1; b >= 0; b--) if(weights[b] < .02f * all) { bones.RemoveAt(b); weights.RemoveAt(b); }
        var total = 0f;
        foreach(var w in weights) total += w;
        if(!(total > .001f) || ForkCovered(cloud, at, normal)) return null;
        return new(new OwnPoint(at, normal, bones.ToArray(), weights.ConvertAll(w => w / total).ToArray(), cloud), size);
    }

    /// <summary>The nails' lines, laid on the skin: in pieces where it's covered.</summary>
    private static MarkPoint[][] NailShape(Vector3[][] nails, SkinCloud cloud) {
        var lines = new List<MarkPoint[]>(nails.Length);
        var line = new List<MarkPoint>();
        foreach(var nail in nails) {
            var spine = BodyMath.Even(BodyMath.Eased(nail), .005f, 40);
            if(spine.Count < 2) continue;
            // (which side of the skin: the nearest point's, then on from there - round an arm, never through it)
            if((ForkNearest(cloud, spine[0]) ?? ForkNearest(cloud, spine[^1])) is not { } start) continue;
            var facing = start.RestNormal;
            line.Clear();
            for(var i = 0; i < spine.Count; i++) {
                if(MarkOn(cloud, spine[i], facing, .0014f * BodyMath.ScratchThick(i / (spine.Count - 1f))) is { } dab) { line.Add(dab); facing = dab.Own.RestNormal; continue; }
                if(line.Count > 1) lines.Add(line.ToArray());
                line.Clear();
            }
            if(line.Count > 1) lines.Add(line.ToArray());
        }
        return lines.ToArray();
    }

    /// <summary>The nearest skin point marks may go on, by the skin at rest.</summary>
    private static SkinVertex? ForkNearest(SkinCloud cloud, Vector3 rest) {
        SkinVertex? nearest = null;
        var best = .025f * .025f;
        foreach(var i in RestNear(cloud, rest)) {
            var v = cloud.Vertices[i];
            var far = Vector3.DistanceSquared(v.Rest, rest);
            if(far >= best || !ForkMarkable(cloud, v)) continue;
            (best, nearest) = (far, v);
        }
        return nearest;
    }

    private static MarkPoint[][] MarkShape(SkinMark mark, SkinCloud cloud) {
        if(mark.Nails is { } nails) return NailShape(nails, cloud);
        var verts = cloud.Vertices;
        var path = Array.FindAll(mark.Path, i => (uint)i < verts.Count);
        if(!mark.Scratch) {
            if(mark.RestAt is { } was) path = ForkNearest(cloud, was) is { } again && verts.IndexOf(again) is >= 0 and var there ? new[] { there } : Array.Empty<int>();
            mark.From0 = path.Length > 0 ? path[0] : -1;
        }
        if(path.Length == 0) return Array.Empty<MarkPoint[]>();
        if(!mark.Scratch) {
            var v = verts[path[0]];
            mark.RestAt ??= v.Rest;
            var normal = BodyMath.Unit(v.RestNormal, Vector3.UnitZ);
            var up = BodyMath.Unit(Vector3.UnitY - normal * normal.Y, Vector3.UnitZ);
            var across = Vector3.Cross(up, normal);
            var turn = Quaternion.CreateFromAxisAngle(normal, mark.Turn * BodyMath.Deg);
            var dents = new List<MarkPoint>();
            if(mark.Red || mark.Lips) {
                foreach(var (at, size, strong) in mark.Red ? BodyMath.RedPatch() : BodyMath.LipPrint())
                    if(MarkOn(cloud, v.Rest + Vector3.Transform(across * at.X + up * at.Y, turn), normal, size) is { } dab) dents.Add(dab with { Strong = strong });
            } else foreach(var (at, size) in BodyMath.BiteDents())
                if(MarkOn(cloud, v.Rest + Vector3.Transform(across * at.X + up * at.Y, turn), normal, size) is { } dent) dents.Add(dent);
            return new[] { dents.ToArray() };
        }
        // (an older version's: four nails beside each other, across the way the hand went; the middle ones the longer)
        var spine = BodyMath.Even(Array.ConvertAll(path, i => verts[i].Rest), .010f, 22);
        if(spine.Count < 2) return Array.Empty<MarkPoint[]>();
        var facing = BodyMath.Unit(verts[path[path.Length / 2]].RestNormal, Vector3.UnitZ);
        var lines = new List<MarkPoint[]>(4);
        for(var nail = 0; nail < 4; nail++) {
            var line = new List<MarkPoint>();
            var (from, to) = nail switch { 0 => (.10f, .86f), 1 => (0f, 1f), 2 => (.03f, .97f), _ => (.16f, .80f) };
            for(var i = 0; i < spine.Count; i++) {
                var along = i / (spine.Count - 1f);
                if(along < from || along > to) continue;
                var way = BodyMath.Unit(spine[Math.Min(i + 1, spine.Count - 1)] - spine[Math.Max(i - 1, 0)], Vector3.UnitY);
                var near = verts[path[Math.Clamp((int)MathF.Round(along * (path.Length - 1)), 0, path.Length - 1)]];
                var out_ = BodyMath.Unit(near.RestNormal, facing);
                var beside = BodyMath.Unit(Vector3.Cross(out_, way), Vector3.UnitX) * ((nail - 1.5f) * .0125f);
                if(MarkOn(cloud, spine[i] + beside, out_, .0017f * BodyMath.ScratchThick((along - from) / (to - from))) is { } dab) line.Add(dab);
            }
            if(line.Count > 1) lines.Add(line.ToArray());
        }
        return lines.ToArray();
    }

    // ---------------------------------------------------------------- drawn (the bone update, last of all)

    private readonly SmokePuff[] forkDabs = new SmokePuff[ForkDabsMost];   // (At: in the world - RpSmokePublish puts them round its own anchor)
    private int forkDabCount;                                              // (as of last frame, until this one's are all there)
    private readonly HashSet<nint> forkSkinsRead = new();

    private unsafe void ApplyForkMarks() {
        ForkNailsNow();
        ForkSlapsNow();
        var had = forkDabCount;
        forkDabCount = 0;
        var n = 0;
        var marks = forkMarks;
        if(marks.Length > 0 && Fork.MarksShown && CameraPosition(out var camera) && RpViewNow() is { } view) {
            var right = BodyMath.Unit(new Vector3(view.M11, view.M21, view.M31), Vector3.UnitX);   // (the camera's, in the world)
            var up = BodyMath.Unit(new Vector3(view.M12, view.M22, view.M32), Vector3.UnitY);
            var now = clock.Elapsed.TotalSeconds;
            forkSkinsRead.Clear();
            for(var i = marks.Length - 1; i >= 0 && n < ForkDabsMost; i--) {   // (the newest first: they're the ones there's room for)
                var m = marks[i];
                if(m.Who == 0 || !ObjectAlive(m.Who) || !skins.TryGetValue(m.Who, out var cloud) || !cloud.Done || FarFromCamera(m.Who, ForkMarksWithin)) continue;
                if(forkSkinsRead.Add(m.Who)) ForkSkinAgain(m.Who);   // (as it's ended up this frame)
                if(m.Read != cloud.Read) (m.Lines, m.Read) = (MarkShape(m, cloud), cloud.Read);
                var pose = Pose(m.Who, out _);
                if(pose == null || pose->ModelInSync == 0 || !Root(m.Who, out var at, out var turn, out var scale)) continue;
                var strength = Fork.MarkStrength * BodyMath.MarkLeft((float)((now - m.At) / (Fork.MarkMinutes * 60)));
                var body = BodyFor(m.Who);
                // (whoever's skin it is: that one's blood)
                var (blood, holds) = ForkBloodOf(m.Who);
                var (colour, light) = Matte(m.Lips ? m.Tint : m.Red ? Vector3.Lerp(blood, Vector3.One, .12f) * 1.15f : blood);
                var bigger = 1f;
                if(m.Red) strength *= m.Hard * Fork.RedStrength * .17f;
                else if(!m.Scratch && !m.Lips) {
                    strength *= .62f + .42f * m.Hard;
                    bigger = .84f + .40f * m.Hard;
                    ForkBleeds(m, body, pose, cloud, holds, now);
                }
                // (some way off: every other piece - they're as small as a pixel there)
                var step = m.Scratch && Vector3.DistanceSquared(at, camera) > 4.5f * 4.5f ? 2 : 1;
                if(strength > .02f) foreach(var line in m.Lines) MarkLine(body, pose, cloud, line, m.Scratch, at, turn, scale, line.Length);
                if(m.Bled && m.Bleeds > 0f && strength > .02f) {
                    (colour, light, bigger, strength) = (EffectSprite.Colour(blood * .82f), .92f, 1f, MathF.Min(1f, strength * 1.35f));   // (wet: it shines)
                    var down = BodyMath.Trickled((float)(now - m.BledAt), m.Bleeds);
                    foreach(var line in m.Trickles) MarkLine(body, pose, cloud, line, true, at, turn, scale, 1 + (int)MathF.Ceiling((line.Length - 1) * down));
                }

                void MarkLine(Body body, hkaPose* posed, SkinCloud skin, MarkPoint[] line, bool joined, Vector3 rootAt, Quaternion rootTurn, Vector3 rootScale, int shown) {
                    var before = (At: Vector3.Zero, Size: 0f, There: false);
                    for(var d = 0; d < line.Length && d < shown; d += step) {
                        var dab = line[d];
                        if(n >= ForkDabsMost) return;
                        if(!OwnPointNow(body, posed, skin, dab.Own, out var model, out var facing)) { before.There = false; continue; }
                        var out_ = BodyMath.Unit(Vector3.Transform(facing, rootTurn), Vector3.UnitY);
                        var here = rootAt + Vector3.Transform(model * rootScale, rootTurn);
                        var toEye = BodyMath.Unit(camera - here, out_);
                        // (seen from the side they'd stand off the skin: thinner there, none from behind)
                        var seen = BodyMath.Smooth((Vector3.Dot(out_, toEye) - .06f) / .34f);
                        here += out_ * (.0018f * rootScale.Y);
                        var size = dab.Size * rootScale.Y * bigger;
                        if(seen > .02f && (!joined || before.There)) {
                            var puff = new SmokePuff { At = here, Thick = strength * dab.Strong * seen * .62f, Own = colour, Light = light, Hot = 5 };
                            // (flat on the skin, as it's seen from here: EffectVS turns its picture to the camera, its long side its own up)
                            if(joined) {
                                puff.At = (here + before.At) * .5f;
                                (puff.Size, puff.Stretch, puff.Turn) = BodyMath.FlatOn(out_, here - before.At, (size + before.Size) * .5f, right, up);
                            } else (puff.Size, puff.Stretch, puff.Turn) = BodyMath.FlatDent(out_, size, toEye, right, up);
                            // (a big soft one, on skin that turns away: as far toward the eye as its near side would go into it. Straight at it, so it's seen in the same place)
                            if(m.Red) puff.At += toEye * (size * MathF.Sqrt(MathF.Max(0f, 1f - Vector3.Dot(out_, toEye) * Vector3.Dot(out_, toEye))) + .001f);
                            forkDabs[n++] = puff;
                        }
                        before = (here, size, true);
                    }
                }
            }
        }
        forkDabCount = n;
        if(n > 0 || had > 0) RpSmokePublish();   // (had > 0: the smoke's own step left it to this one - RpSmoke.cs)
    }

    /// <summary>A colour as it's handed over for something that doesn't shine: a drop's glint is as bright as its light, so that's no more than the colour needs.</summary>
    private static (float Colour, float Light) Matte(Vector3 colour) {
        colour = Vector3.Clamp(colour, Vector3.Zero, Vector3.One);
        var most = Math.Clamp(MathF.Max(colour.X, MathF.Max(colour.Y, colour.Z)), .12f, 1f);
        return (EffectSprite.Colour(colour / most), .92f * most);
    }

    // ---------------------------------------------------------------- biting

    private const int KissBites = 32;                                       // (in how someone kisses: with the teeth. An older client leaves it out: a kiss)
    private bool kissBiting;                                                // (yours, this one)
    private readonly Dictionary<nint, float> biteShut = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(nint From, nint On, int Vertex, float Turn, Vector3 At)> forkBites = new();

    /// <summary>(The bone update, Kiss.cs) the teeth are there.</summary>
    private void BiteLands(nint from, nint on, int vertex, float turn, Vector3 at) { if(forkBites.Count < 8) forkBites.Enqueue((from, on, vertex, turn, at)); }

    private void ForkBit((nint From, nint On, int Vertex, float Turn, Vector3 At) bite) {
        PlaySoundOf("kiss_suckle", 22, bite.At, .55f, bite.From);
        // (a pair's own mark comes from them - and one of an actor of yours is only your screen's)
        if(SelfActor()?.Address != bite.From && !LocalOne(bite.From) || bite.Vertex < 0 || !ForkSkinOk(bite.On, bite.Vertex) || !ForkMarksOn(bite.On)) return;
        var mark = ForkMark(new SkinMark { Who = bite.On, Seq = ++forkMarkSeq, Path = new[] { bite.Vertex }, Turn = bite.Turn, Hard = BodyMath.BiteHard(0f) });
        if(SelfActor()?.Address == bite.From && kissBiting && kissMine?.Actor == bite.On) biteMine = mark;   // (still in there: harder as you go on - Fork/ForkPrints.cs)
    }

    /// <summary>(The bone update, after the mouths) whoever bites: the mouth open on the way in, shut on what's between the teeth.</summary>
    private void ApplyForkJaws() {
        if(kissWeight.Count == 0) { if(biteShut.Count > 0) biteShut.Clear(); return; }
        var dt = Math.Clamp(lastDt, 0f, .1f);
        foreach(var (who, w) in kissWeight) {
            if(!kissLast.TryGetValue(who, out var to) || (to.Sounds & KissBites) == 0 || mouthStates.ContainsKey(who) || !ObjectAlive(who) || FarFromCamera(who)) continue;
            biteShut.TryGetValue(who, out var shut);
            var on = kissSound.TryGetValue(who, out var landed) && landed.On && kissSeen.Contains(who);
            shut += ((on ? 1f : 0f) - shut) * BodyMath.Ease(dt, on ? 16f : 5f);
            biteShut[who] = shut;
            MouthPose(who, Fork.BiteOpen * BodyMath.Smooth(w * 1.5f) * (1f - .7f * shut), 0f);
        }
        if(biteShut.Count > 32) biteShut.Clear();
    }

    // ---------------------------------------------------------------- nails

    /// <summary>Where a hand's four fingertips are on bare skin this frame, at rest (NaN: that one isn't).</summary>
    private readonly record struct NailsAt(int Side, nint Who, int Read, Vector3 First, Vector3 Second, Vector3 Third, Vector3 Fourth) {
        public Vector3 this[int finger] => finger switch { 0 => First, 1 => Second, 2 => Third, _ => Fourth };
    }

    private sealed class NailTrack {
        public nint Who;
        public int Read;
        public SkinMark? Mark;
        public readonly List<List<Vector3>> Lines = new();                    // (this mark's)
        public readonly List<Vector3>?[] Open = new List<Vector3>?[4];        // (each finger's, still going: one of Lines)
        public void Over() { Mark = null; Lines.Clear(); Array.Clear(Open); }
        /// <summary>As long as one mark gets: the next goes on from where the fingers are.</summary>
        public void Next() {
            Mark = null;
            Lines.Clear();
            for(var f = 0; f < 4; f++) if(Open[f] is { Count: > 0 } was) Lines.Add(Open[f] = new List<Vector3> { was[^1] });
        }
    }

    private readonly NailTrack[] nailTracks = { new(), new() };
    private readonly System.Collections.Concurrent.ConcurrentQueue<NailsAt> nailsNow = new();
    private readonly int[][] nailWas = { new[] { -1, -1, -1, -1 }, new[] { -1, -1, -1, -1 } };   // (the skin point each fingertip was at: looked round first)
    private readonly int[] nailWasRead = new int[2];
    private const float NailOff = .016f, NailIn = .024f;                       // (m: this far off the skin a fingertip still scratches it, this far in too)
    private static readonly (string Middle, string Knuckle, string Last)[][] ForkNail = Array.ConvertAll(new[] { "l", "r" }, side => Array.ConvertAll(new[] { "hito", "naka", "kusu", "ko" },
        f => ($"j_{f}_b_{side}", $"j_{f}_a_{side}", $"iv_{f}_c_{side}")));

    /// <summary>A fingertip as posed (its owner's model space): on past the last joint, or past the middle one where there's no bone for it - as FingerTip.</summary>
    private static unsafe bool NailTip(Body body, hkaPose* pose, int side, int finger, out Vector3 tip) {
        tip = default;
        var (middleBone, knuckleBone, lastBone) = ForkNail[side][finger];
        if(!Read(pose, BoneIndex(body, pose, knuckleBone), out var knuckle, out var knuckleTurn) || !Read(pose, BoneIndex(body, pose, middleBone), out var middle, out var middleTurn)) return false;
        if(Read(pose, BoneIndex(body, pose, lastBone), out var last, out var lastTurn)) tip = last + TipWay(middle, middleTurn, last, lastTurn) * .8f;
        else tip = middle + TipWay(knuckle, knuckleTurn, middle, middleTurn) * 1.1f;
        return float.IsFinite(tip.X + tip.Y + tip.Z);
    }

    /// <summary>(The bone update, everything as it ends up this frame) your nails: which places of the skin their tips are on.</summary>
    private unsafe void ForkNailsNow() {
        if(forkMine.Claws == 0 || SelfActor() is not { } me) return;
        var pose = Pose(me.Address, out _);
        if(pose == null || pose->ModelInSync == 0 || !Root(me.Address, out var myAt, out var myTurn, out var myScale)) return;
        var body = HandBody(me.Address);
        Span<Vector3> on = stackalloc Vector3[4];
        for(var side = 0; side < 2; side++) {
            if((forkMine.Claws >> side & 1) == 0 || hands[side] is not { Releasing: false, Away: false, Claw: true, Weight: >= .9f } hold || !ObjectAlive(hold.Actor) ||
               !skins.TryGetValue(hold.Actor, out var cloud) || !cloud.Done || hold.ClickedCloud != cloud || (uint)hold.ClickedVertex >= cloud.Vertices.Count) continue;
            var theirs = Pose(hold.Actor, out _);
            if(theirs == null || theirs->ModelInSync == 0 || !Root(hold.Actor, out var at, out var turn, out var scale)) continue;
            ForkSkinAgain(hold.Actor);
            var skin = BodyFor(hold.Actor);
            var was = nailWas[side];
            if(nailWasRead[side] != cloud.Read) { Array.Fill(was, -1); nailWasRead[side] = cloud.Read; }
            for(var f = 0; f < 4; f++) {
                on[f] = new(float.NaN);
                if(!NailTip(body, pose, side, f, out var tip)) continue;
                var there = Vector3.Transform(myAt + Vector3.Transform(tip * myScale, myTurn) - at, Quaternion.Inverse(turn)) / scale;
                if(NailOn(skin, theirs, cloud, there, was[f] >= 0 ? was[f] : hold.ClickedVertex, 1f / MathF.Max(scale.Y, .01f), hold.Actor == me.Address ? side : -1, out var rest, out was[f])) on[f] = rest;
            }
            if(nailsNow.Count < 16) nailsNow.Enqueue(new(side, hold.Actor, cloud.Read, on[0], on[1], on[2], on[3]));
        }
    }

    /// <summary>The place on bare skin right under a point (their model space): at rest. From: a skin point somewhere near. Now: the nearest one.
    /// Not: the arm whose nails they are, on your own body (-1: somebody else's).</summary>
    private unsafe bool NailOn(Body body, hkaPose* pose, SkinCloud cloud, Vector3 tip, int from, float unit, int not, out Vector3 rest, out int now) {
        rest = default;
        now = -1;
        var near = from;
        // (from the skin it was on, its place at rest is about there; the skin round that is looked at where it is now, and once more from the nearest)
        for(var look = 0; look < 3; look++) {
            if(!RestFrom(body, pose, cloud, cloud.Vertices[near], tip, out var about)) return false;
            var best = float.MaxValue;
            var found = -1;
            foreach(var i in RestNear(cloud, about)) {
                var v = cloud.Vertices[i];
                if(not >= 0 && ArmOrHandSide(v.PartBone) == not || !SkinPointNow(body, pose, cloud, v, out var at, out _)) continue;
                var far = Vector3.DistanceSquared(at, tip);
                if(far < best) (best, found) = (far, i);
            }
            if(found < 0) return false;
            if(found == near && look > 0) break;
            near = found;
        }
        var nearest = cloud.Vertices[near];
        if(!SkinPointNow(body, pose, cloud, nearest, out var spot, out var normal)) return false;
        now = near;   // (looked round again next frame, on skin or not)
        var off = Vector3.Dot(tip - spot, normal);
        if(off > NailOff * unit || off < -NailIn * unit || Vector3.DistanceSquared(tip, spot) > .032f * .032f * unit * unit || !ForkMarkable(cloud, nearest)) return false;
        if(!RestFrom(body, pose, cloud, nearest, tip - normal * off, out rest) || Vector3.DistanceSquared(rest, nearest.Rest) > .035f * .035f) return false;
        return !ForkCovered(cloud, rest, BodyMath.Unit(nearest.RestNormal, Vector3.UnitY));
    }

    /// <summary>Where a place on someone (model space, as posed) is at rest, going with a skin point's bones.</summary>
    private unsafe bool RestFrom(Body body, hkaPose* pose, SkinCloud cloud, SkinVertex v, Vector3 now, out Vector3 rest) {
        rest = default;
        var sum = default(Matrix4x4);
        var total = 0f;
        for(var k = 0; k < v.Bones.Length && k < v.Weights.Length; k++) {
            if(!SkinBoneNow(body, pose, cloud, v.Bones[k], out var m)) continue;
            sum += m * v.Weights[k];
            total += v.Weights[k];
        }
        if(total < .01f || !Matrix4x4.Invert(sum * (1f / total), out var back)) return false;
        rest = Vector3.Transform(now, back);
        return float.IsFinite(rest.X + rest.Y + rest.Z);
    }

    /// <summary>(UI, every frame) your hand put down with Scratch on: its nails out - and the lines they've drawn since.</summary>
    private void UpdateForkScratch() {
        var claws = 0;
        for(var side = 0; side < 2; side++) {
            var hold = hands[side];
            var resting = hold is { Releasing: false, Away: false, Slap: false, Leash: false } && ZoneDef.All[hold.Zone].Kind == ZoneKind.Skin;
            if(!resting) { nailTracks[side].Over(); continue; }
            if(ForkScratching && press?.Touch == hold) hold!.Claw = true;
            if(!hold!.Claw) continue;
            claws |= 1 << side;
        }
        while(nailsNow.TryDequeue(out var at)) if(hands[at.Side] is { Claw: true } hold && hold.Actor == at.Who) NailsDraw(nailTracks[at.Side], at);
        forkMine.Claws = claws;
    }

    private void NailsDraw(NailTrack track, in NailsAt now) {
        if((track.Who, track.Read) != (now.Who, now.Read)) { track.Over(); (track.Who, track.Read) = (now.Who, now.Read); }
        if(!ForkMarksOn(now.Who)) { track.Over(); return; }
        bool drawn = false, full = false;
        for(var f = 0; f < 4; f++) {
            var to = now[f];
            if(float.IsNaN(to.X)) { track.Open[f] = null; continue; }
            var line = track.Open[f];
            if(line == null) track.Lines.Add(track.Open[f] = line = new List<Vector3>(BodyMath.NailPoints));
            drawn |= BodyMath.NailMoves(line, to, out var over, out var lifted);
            if(lifted) track.Lines.Add(track.Open[f] = new List<Vector3>(BodyMath.NailPoints) { to });
            full |= over;
        }
        // (a line only ever begun: gone with the finger that left it)
        track.Lines.RemoveAll(l => l.Count < 2 && Array.IndexOf(track.Open, l) < 0);
        if(drawn) {
            var nails = track.Lines.FindAll(l => l.Count > 1).ConvertAll(l => l.ToArray()).ToArray();
            if(track.Mark is { } mark && Array.IndexOf(forkMarks, mark) >= 0) (mark.Nails, mark.Packed, mark.Read, mark.At) = (nails, null, -1, clock.Elapsed.TotalSeconds);
            else track.Mark = ForkMark(now.Who, true, Array.Empty<int>(), 0f, string.Empty, ++forkMarkSeq, nails);
        }
        if(full || track.Lines.Count > BodyMath.NailLines - 4) track.Next();   // (room left for four more, or a new mark)
    }

    // (by side. Its l and r written here: another file's table may not be there yet when this one's made)
    private static readonly (string Bone, string Next, float Bend)[][] ForkClaw = Array.ConvertAll(new[] { "l", "r" }, side => Array.ConvertAll(new[] {
        ("j_hito_a_", "j_hito_b_", -9f), ("j_hito_b_", "iv_hito_c_", 30f), ("j_naka_a_", "j_naka_b_", -9f), ("j_naka_b_", "iv_naka_c_", 32f),
        ("j_kusu_a_", "j_kusu_b_", -9f), ("j_kusu_b_", "iv_kusu_c_", 32f), ("j_ko_a_", "j_ko_b_", -8f), ("j_ko_b_", "iv_ko_c_", 28f) }, c => (c.Item1 + side, c.Item2 + side, c.Item3)));
    private FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[] clawBefore = Array.Empty<FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf>();

    /// <summary>(The bone update, the fingers as they lie) the fingertips dug in: the knuckles up, the ends down into the skin.</summary>
    private void ApplyForkClaws() {
        if(SelfActor() is { } me) ForkClaws(me.Address, hands, forkMine.Claws);
        foreach(var remote in remotes.Values)
            if(remote.Owner != 0 && remote.Extras.Claws != 0 && ObjectAlive(remote.Owner) && !FarFromCamera(remote.Owner)) ForkClaws(remote.Owner, remote.Hands, remote.Extras.Claws);
    }

    private unsafe void ForkClaws(nint who, HandHold?[] set, int claws) {
        for(var side = 0; side < 2 && side < set.Length; side++) {
            if((claws >> side & 1) == 0 || set[side] is not { Releasing: false, Away: false } hold || hold.Weight < .05f) continue;
            var pose = Pose(who, out _);
            if(pose == null || pose->ModelInSync == 0 || !Root(who, out _, out var rootTurn, out _)) return;
            var body = HandBody(who);
            var hand = BoneIndex(body, pose, HandBone[side]);
            if(hand < 0) continue;
            var into = BodyMath.Unit(Vector3.Transform(-hold.OutwardWorld, Quaternion.Inverse(rootTurn)), -Vector3.UnitY);
            var tree = Subtree(body, pose, hand);
            if(clawBefore.Length < tree.Length) clawBefore = new FFXIVClientStructs.Havok.Common.Base.Math.QsTransform.hkQsTransformf[tree.Length];
            var before = clawBefore;
            for(var i = 0; i < tree.Length; i++) { var bone = BoneAt(pose, tree[i], hkaPose.PropagateOrNot.DontPropagate); if(bone != null) before[i] = *bone; }
            reachTouched.Clear();
            foreach(var (name, next, bend) in ForkClaw[side]) {
                int joint = BoneIndex(body, pose, name), end = BoneIndex(body, pose, next);
                if(joint < 0 || !Read(pose, joint, out var at, out var turned)) continue;
                // (a body without the third finger bone: on along the second)
                var way = end >= 0 && Read(pose, end, out var tip, out _) ? tip - at : Vector3.Transform(Vector3.UnitX, turned) * .02f;
                var axis = Vector3.Cross(BodyMath.Unit(way, Vector3.UnitZ), into);
                if(axis.Length() < .12f) continue;
                RotateSubtree(body, pose, joint, at, Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), bend * BodyMath.Deg * MathF.Min(hold.Weight, 1f)), reachTouched);
            }
            // (the hands' own record of these bones kept true to what's drawn - as FingerFollow does)
            for(var i = 0; i < tree.Length; i++) {
                var bone = BoneAt(pose, tree[i], hkaPose.PropagateOrNot.DontPropagate);
                if(bone != null && body.Last.TryGetValue(tree[i], out var last) && last.Valid && SameBone(last.Result, before[i])) body.Last[tree[i]] = new Written { Valid = true, Base = last.Base, Result = *bone };
            }
        }
    }
}
