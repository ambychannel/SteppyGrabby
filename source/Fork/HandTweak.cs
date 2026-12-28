using System;
using System.Numerics;

namespace GrabbySlappy;

/// <summary>How a hand that's been put somewhere is moved by its owner from where it went by itself. Metres and degrees.</summary>
internal readonly record struct HandTweak(float Fingers, float Thumb, float Lift, float Turn, float Tilt, float Roll, float Curl) {
    // Fingers, Thumb: along the skin, the way the fingers point and toward the thumb's side. Lift: off it. Turn: flat on it, toward the thumb.
    // Tilt: the fingertips up off it. Roll: the thumb's side up off it. Curl: the fingers in (or out) from there.
    internal const float SlideMost = .30f, LiftLeast = -.06f, LiftMost = .30f, TurnMost = 180f, TiltMost = 180f, CurlLeast = -45f, CurlMost = 90f;

    internal bool Any => this != default;

    internal HandTweak Tidy() {
        static float In(float v, float least, float most) => float.IsFinite(v) ? Math.Clamp(v, least, most) : 0f;
        return new(In(Fingers, -SlideMost, SlideMost), In(Thumb, -SlideMost, SlideMost), In(Lift, LiftLeast, LiftMost), In(Turn, -TurnMost, TurnMost),
            In(Tilt, -TiltMost, TiltMost), In(Roll, -TiltMost, TiltMost), In(Curl, CurlLeast, CurlMost));
    }

    /// <summary>On the way to another. The turn the short way round.</summary>
    internal HandTweak Toward(in HandTweak to, float by) {
        static float Go(float from, float to, float by, float near) => MathF.Abs(to - from) < near ? to : from + (to - from) * by;
        var round = to.Turn - Turn;
        round -= 360f * MathF.Round(round / 360f);
        var turn = MathF.Abs(round) < .05f ? to.Turn : Turn + round * by;
        turn -= 360f * MathF.Round(turn / 360f);
        return new(Go(Fingers, to.Fingers, by, 1e-4f), Go(Thumb, to.Thumb, by, 1e-4f), Go(Lift, to.Lift, by, 1e-4f), turn, Go(Tilt, to.Tilt, by, .05f), Go(Roll, to.Roll, by, .05f), Go(Curl, to.Curl, by, .05f));
    }

    /// <summary>A hand on a surface so moved: where its palm goes, which way that faces and the fingers point. Side: 0 the left hand, 1 the right.
    /// Unit: a metre, in the space they're in.</summary>
    internal (Vector3 Palm, Vector3 Face, Vector3 Fingers) Put(int side, Vector3 palm, Vector3 face, Vector3 fingers, float unit) {
        face = BodyMath.Unit(face, -Vector3.UnitY);
        fingers = BodyMath.Unit(fingers - face * Vector3.Dot(fingers, face), Vector3.UnitZ);
        // (the thumb's side: a left hand, palm down, fingers ahead, has its thumb to the right)
        var thumb = Vector3.Cross(face, fingers) * (side == 0 ? 1f : -1f);
        palm += (fingers * Fingers + thumb * Thumb - face * Lift) * unit;
        // (flat on it round its own middle, then up off it, then over)
        var turn = Quaternion.CreateFromAxisAngle(face, (side == 0 ? 1f : -1f) * Turn * BodyMath.Deg);
        fingers = Vector3.Transform(fingers, turn); thumb = Vector3.Transform(thumb, turn);
        var tilt = Quaternion.CreateFromAxisAngle(thumb, (side == 0 ? 1f : -1f) * Tilt * BodyMath.Deg);
        fingers = Vector3.Transform(fingers, tilt); face = Vector3.Transform(face, tilt);
        var roll = Quaternion.CreateFromAxisAngle(fingers, (side == 0 ? -1f : 1f) * Roll * BodyMath.Deg);
        face = Vector3.Transform(face, roll);
        return (palm, BodyMath.Unit(face, -Vector3.UnitY), BodyMath.Unit(fingers, Vector3.UnitZ));
    }
}
