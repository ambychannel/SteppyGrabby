using System;
using System.Collections.Generic;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>What's right under the mouse, to the millimetre: someone's skin as little discs, one round each of its points, and the first one the look
/// through the mouse goes through. (By how near the mouse a point is on the screen, a face filling half of it had none near enough.)
/// No game types in here: tests/ForkMath runs it.</summary>
internal sealed class SkinRay {
    internal const float Disc = .028f;       // (m: how far round its point one counts - where a mesh is sparse, on a back, they're that far apart)
    private const float Layer = .012f;       // (m: this near each other in depth, they're one surface)
    private const float Aside = 1.6f;        // (a disc hit far from its point: how much further back it counts as - a nose's reach out over the cheek beside it)
    private const float Turned = .12f;       // (turned further from the look than this: an edge, not a surface to hit)

    private readonly record struct Hit(int Tag, Vector3 Facing, float Depth, float Miss, bool Takes);
    private readonly List<Hit> hits = new();
    private Vector3 eye, way;

    /// <summary>A place on it: the point it goes by, where exactly, which way it faces there, how far from the eye.</summary>
    internal readonly record struct Place(int Tag, Vector3 At, Vector3 Facing, float Depth);

    internal void Start(Vector3 eye, Vector3 way) { hits.Clear(); (this.eye, this.way) = (eye, BodyMath.Unit(way, Vector3.UnitZ)); }

    /// <summary>Near enough to the look to be worth its facing.</summary>
    internal bool Near(Vector3 at, float size) {
        var to = at - eye;
        var along = Vector3.Dot(to, way);
        // (a disc turned well away from the look is met further off than it's wide)
        return along > .02f && (to - way * along).LengthSquared() < Disc * Disc * size * size;
    }

    /// <summary>One of its points. Takes: it can be held there - else it's only in the way.</summary>
    internal void Add(int tag, Vector3 at, Vector3 facing, bool twoSided, bool takes, float size) {
        facing = BodyMath.Unit(facing, Vector3.Zero);
        var on = -Vector3.Dot(facing, way);
        if(twoSided && on < 0) (facing, on) = (-facing, -on);
        if(!(on >= Turned)) return;
        var depth = Vector3.Dot(eye - at, facing) / on;
        if(!(depth > .02f)) return;
        var miss = Vector3.Distance(eye + way * depth, at) / size;
        if(miss < Disc) hits.Add(new(tag, facing, depth, miss, takes));
    }

    /// <summary>The first of it that can be held. Null: nothing there - or something in front of it that can't.</summary>
    internal Place? Look(Func<int, bool>? leaveOut = null) {
        var front = -1;
        var best = float.MaxValue;
        for(var i = 0; i < hits.Count; i++) {
            if(leaveOut != null && leaveOut(hits[i].Tag)) continue;
            var counts = hits[i].Depth + hits[i].Miss * Aside;
            if(counts < best) (best, front) = (counts, i);
        }
        if(front < 0) return null;
        // (the surface there: all the discs of it, the nearer their points the more)
        var first = hits[front].Depth;
        var facing = Vector3.Zero;
        float depth = 0, total = 0, nearest = float.MaxValue;
        var tag = -1;
        foreach(var h in hits) {
            if(MathF.Abs(h.Depth - first) > Layer || leaveOut != null && leaveOut(h.Tag)) continue;
            var w = 1f - h.Miss / Disc;
            w *= w * w;
            facing += h.Facing * w;
            depth += h.Depth * w;
            total += w;
            if(h.Takes && h.Miss < nearest) (nearest, tag) = (h.Miss, h.Tag);
        }
        if(tag < 0 || total < 1e-9f) return null;
        depth /= total;
        return new(tag, eye + way * depth, BodyMath.Unit(facing, hits[front].Facing), depth);
    }
}
