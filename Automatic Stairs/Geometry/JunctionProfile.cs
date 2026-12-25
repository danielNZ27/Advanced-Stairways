using Colossal.Mathematics;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    internal static class JunctionProfile
    {
        // Native shape validation samples eight strips. A handle pointing
        // back into the previous strip can invert one even on a straight join.
        internal static bool Folded(Game.Net.Segment segment)
        {
            var left = segment.m_Left.a;
            var right = segment.m_Right.a;
            for (int i = 1; i <= 8; i++)
            {
                var nextLeft = MathUtils.Position(segment.m_Left, i / 8f);
                var nextRight = MathUtils.Position(segment.m_Right, i / 8f);
                var a = nextLeft - left;
                var b = nextRight - right;
                if ((math.lengthsq(a) >= 0.0001f && math.cross(a, right - left).y < 0) ||
                    (math.lengthsq(b) >= 0.0001f && math.cross(b, nextRight - nextLeft).y < 0)) return true;
                left = nextLeft;
                right = nextRight;
            }
            return false;
        }

        internal static bool StraightenFold(ref Game.Net.Segment segment, float2? anchor = null, float2 approach = default)
        {
            if (!Folded(segment)) return false;
            var fit = segment;
            void Straighten(ref Bezier4x3 curve)
            {
                curve.b.xz = math.lerp(curve.a.xz, curve.d.xz, 1f / 3);
                curve.c.xz = math.lerp(curve.a.xz, curve.d.xz, 2f / 3);
            }
            Straighten(ref fit.m_Left);
            Straighten(ref fit.m_Right);
            if (Folded(fit))
            {
                if (!anchor.HasValue || math.lengthsq(approach) < 0.99f) return false;
                // Nearly coincident ends can overshoot the shared cut by a
                // few centimetres. Bring both lips back to the node plane.
                bool Project(ref Bezier4x3 curve)
                {
                    float correction = math.dot(anchor.Value - curve.d.xz, approach);
                    if (math.abs(correction) > 0.25f) return false;
                    curve.d.xz += correction * approach;
                    Straighten(ref curve);
                    return true;
                }
                if (!Project(ref fit.m_Left) || !Project(ref fit.m_Right) || Folded(fit)) return false;
            }
            fit.m_Length = new float2(MathUtils.Length(fit.m_Left), MathUtils.Length(fit.m_Right));
            segment = fit;
            return true;
        }

        // Node curves always run from the body cut towards the common node.
        // At the start of an edge this reverses the body's left and right.
        internal struct Approach
        {
            internal Game.Net.Segment Body;
            internal Game.Net.EdgeNodeGeometry Node;
            internal bool End;
            internal float2 Toward;
            internal bool IsFolded => Folded(Node.m_Left) || Folded(Node.m_Right);
        }

        internal static bool FitStraightJoin(ref Approach first, ref Approach second, float3 anchor, float width)
        {
            if (math.dot(first.Toward, second.Toward) > -0.995f || width <= 0 ||
                !math.all(math.isfinite(anchor)) || !math.isfinite(width) ||
                first.Node.m_MiddleRadius > 0 || second.Node.m_MiddleRadius > 0) return false;
            if (!first.IsFolded && !second.IsFolded)
                return StraightenFold(ref first.Body) | StraightenFold(ref second.Body);

            var axis = math.normalizesafe(first.Toward - second.Toward);
            var side = new float3(axis.y, 0, -axis.x) * (width * 0.5f);
            var a = first;
            var b = second;
            // Commit both approaches together. The seam is exactly reversed
            // for the second arm, including when both edges end at the node.
            if (!FitApproach(ref a, anchor, axis, side) || !FitApproach(ref b, anchor, -axis, -side)) return false;
            first = a;
            second = b;
            return true;
        }

        private static bool FitApproach(ref Approach arm, float3 anchor, float2 axis, float3 side)
        {
            var body = arm.Body;
            bool end = arm.End;
            float3 left = end ? body.m_Left.d : body.m_Right.a;
            float3 right = end ? body.m_Right.d : body.m_Left.a;
            if (math.dot(right.xz - left.xz, side.xz) <= 0) return false;

            // On a perfectly tangent continuation the native cut can land on
            // or beyond the seam. Leave enough depth for eight positive strips.
            float depth = math.min(math.dot(anchor.xz - left.xz, axis), math.dot(anchor.xz - right.xz, axis));
            if (!math.isfinite(depth)) return false;
            if (depth < 0.4f)
            {
                var delta = axis * (depth - 0.4f);
                MoveCut(ref body.m_Left, end, delta);
                MoveCut(ref body.m_Right, end, delta);
                left.xz += delta;
                right.xz += delta;
            }
            if (Folded(body) && !StraightenFold(ref body)) return false;
            body.m_Length = new float2(MathUtils.Length(body.m_Left), MathUtils.Length(body.m_Right));

            Bezier4x3 Line(float3 from, float3 to) =>
                new Bezier4x3(from, math.lerp(from, to, 1f/3), math.lerp(from, to, 2f/3), to);
            Game.Net.Segment Strip(Bezier4x3 l, Bezier4x3 r) => new Game.Net.Segment
            {
                m_Left = l, m_Right = r, m_Length = new float2(MathUtils.Length(l), MathUtils.Length(r))
            };
            var node = arm.Node;
            node.m_Middle = Line((left + right) * 0.5f, anchor);
            node.m_Left = Strip(Line(left, anchor - side), node.m_Middle);
            node.m_Right = Strip(node.m_Middle, Line(right, anchor + side));
            node.m_Bounds.min = math.min(node.m_Bounds.min, math.min(math.min(left, right), anchor - math.abs(side)));
            node.m_Bounds.max = math.max(node.m_Bounds.max, math.max(math.max(left, right), anchor + math.abs(side)));
            arm.Node = node;
            arm.Body = body;
            return !arm.IsFolded;
        }

        // Allow for the widest trestle foot and its concrete base. Ignore
        // underground roads and spans entirely above the proposed support.
        internal const float FootRadius = 1.55f;
        internal static bool BlocksFooting(Bezier4x3 road, float width, float3 seat, float ground)
        {
            float distance = MathUtils.Distance(road.xz, seat.xz, out float t);
            if (distance > width * 0.5f + FootRadius) return false;
            float height = MathUtils.Position(road, t).y;
            return height >= ground - 1f && height <= seat.y + 0.5f;
        }

        // The path end mesh has a fixed row of posts. Give it a normal
        // panel length while retaining space for the adjoining path body.
        internal static float RailRun(float available) => math.min(4.5f, (available - 0.3f) * 0.8f);

        // The native end panel projects about 60 cm past its last upright
        // on an 8 m mouth. Keep a small overlap with the stair post.
        internal static float RailSetback(float width, float available) =>
            math.min(math.max(0, available - 1f), math.clamp(width * 0.082f, 0.18f, 0.72f));

        // TerrainSystem adds 30 cm at both faces of its clipping volume.
        // Skip clear spans and keep the top just above the sampled terrain.
        internal static float ClipHeight(float excess) =>
            !math.isfinite(excess) || excess < -0.08f ? -1f : math.max(0, excess);

        // Move a shared cross-section as one piece. Taper the displacement
        // to zero at the fixed end, retaining any curvature and elevation.
        internal static void MoveCut(ref Bezier4x3 curve, bool end, float2 delta)
        {
            if (end) curve.d.xz += delta;
            else curve.a.xz += delta;
            curve.b.xz += delta * (end ? 1f / 3f : 2f / 3f);
            curve.c.xz += delta * (end ? 2f / 3f : 1f / 3f);
        }

        internal static void MovePathSection(ref Game.Net.Segment body, bool end,
            ref Game.Net.EdgeNodeGeometry node, float2 delta)
        {
            MoveCut(ref body.m_Left, end, delta);
            MoveCut(ref body.m_Right, end, delta);
            MoveCut(ref node.m_Left.m_Left, false, delta);
            MoveCut(ref node.m_Left.m_Right, false, delta);
            MoveCut(ref node.m_Right.m_Left, false, delta);
            MoveCut(ref node.m_Right.m_Right, false, delta);
            if (!node.m_Middle.Equals(default(Bezier4x3))) MoveCut(ref node.m_Middle, false, delta);
        }

        // Distance is measured along the stair's lateral axis. Intersect
        // each side with the path lip independently, including offset decks.
        internal static float2 Opening(float2 origin, float2 inward, float2 lip, float2 path,
            float side, float shift, float width)
        {
            float2 lateral = new float2(inward.y, -inward.x);
            float distance = shift + side * (width * 0.5f + 0.09f);
            return lip + path * ((distance - math.dot(lip - origin, lateral)) / math.dot(path, lateral));
        }

        internal static bool NearLanding(Bezier4x3 curve, float3 point, float2 inward, float radius, out float t)
        {
            float gap = MathUtils.Distance(curve.xz, point.xz, out t);
            if (gap > radius || !math.isfinite(t)) return false;
            float3 closest = MathUtils.Position(curve, t);
            float2 tangent = math.normalizesafe(MathUtils.Tangent(curve, t).xz);
            return math.abs(closest.y - point.y) < 0.35f && math.abs(math.dot(tangent, inward)) < 0.55f &&
                math.dot(closest.xz - point.xz, inward) < 0.15f &&
                math.min(math.distance(point.xz, curve.a.xz), math.distance(point.xz, curve.d.xz)) > 5f;
        }

        internal static void Grade(ref Bezier4x3 curve, float3 start, float3 end)
        {
            float2 span = end.xz - start.xz;
            float2 projection = span / math.max(0.001f, math.lengthsq(span));
            float Height(float3 p) => math.lerp(start.y, end.y, math.saturate(math.dot(p.xz - start.xz, projection)));
            curve.a.y = Height(curve.a);
            curve.b.y = Height(curve.b);
            curve.c.y = Height(curve.c);
            curve.d.y = Height(curve.d);
        }

        internal static bool IncludeNeighbor(bool preview, bool temporary, bool hidden, bool deleting) =>
            preview ? !hidden && !deleting : !temporary;

        // Node curves run from the cut path (a) to the landing (d). Keep the
        // last handle level so the game cannot curl the path up to the steps.
        internal static void MeetLanding(ref Bezier4x3 curve, float height, bool flat = false)
        {
            if (!math.isfinite(height) || !math.all(math.isfinite(curve.a)) ||
                !math.all(math.isfinite(curve.d))) return;
            if (flat) curve.a.y = height;
            curve.b.y = math.clamp(curve.b.y, math.min(curve.a.y, height), math.max(curve.a.y, height));
            curve.c.y = height;
            curve.d.y = height;
        }

        // Remove the inherited stair tangent from the adjoining edge itself.
        // Its far end and the saved path curve are never changed.
        internal static void LevelApproach(ref Bezier4x3 curve, bool atEnd, float y)
        {
            if (atEnd) curve.d.y = curve.c.y = y;
            else curve.a.y = curve.b.y = y;
        }

        internal static void KeepClear(ref Bezier4x3 curve, float2 anchor, float2 outward)
        {
            // The inner corner of a bend may project backwards into the last
            // steps. Move only the generated path lip, retaining its tangent.
            float setback = -math.dot(curve.d.xz - anchor, outward);
            if (setback <= 0.05f || setback > 3f) return;
            float2 shift = outward * (setback - 0.05f);
            curve.d.xz += shift;
            curve.c.xz += shift;
        }
    }
}
