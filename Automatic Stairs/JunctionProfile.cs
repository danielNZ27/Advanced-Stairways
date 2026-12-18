using Colossal.Mathematics;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    internal static class JunctionProfile
    {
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
