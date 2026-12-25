using Colossal.Mathematics;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // A tool stroke can become several definitions before any network nodes exist.
    internal static class StairCourse
    {
        internal static bool Eligible(NetCourse course)
        {
            const CoursePosFlags skip = CoursePosFlags.IsGrid | CoursePosFlags.IsFixed | CoursePosFlags.DontCreate;
            return course.m_FixedIndex < 0 &&
                ((course.m_StartPosition.m_Flags | course.m_EndPosition.m_Flags) & skip) == 0 &&
                course.m_StartPosition.m_CourseDelta == 0 && course.m_EndPosition.m_CourseDelta == 1 &&
                math.distancesq(course.m_Curve.a.xz, course.m_Curve.d.xz) > 0.0001f;
        }

        internal static bool Follows(int seed, CoursePos end, int nextSeed, CoursePos start)
        {
            // CourseSplitSystem increments the seed for each piece of one stroke.
            // Never collapse a snap, a fixed point, or the boundary between clicks.
            const CoursePosFlags mask = CoursePosFlags.IsFirst | CoursePosFlags.IsLast |
                CoursePosFlags.IsFixed | CoursePosFlags.FreeHeight | CoursePosFlags.DisableMerge;
            return nextSeed == unchecked(seed + 1) && end.m_Entity == Entity.Null && start.m_Entity == Entity.Null &&
                (end.m_Flags & mask) == CoursePosFlags.FreeHeight && (start.m_Flags & mask) == CoursePosFlags.FreeHeight &&
                math.distancesq(end.m_Position, start.m_Position) < 0.0001f;
        }

        internal static bool OnLine(Bezier4x3 curve, float2 origin, float2 direction)
        {
            var side = new float2(-direction.y, direction.x);
            return math.dot(curve.d.xz - curve.a.xz, direction) > 0 &&
                math.abs(math.dot(curve.a.xz - origin, side)) < 0.015f &&
                math.abs(math.dot(curve.b.xz - origin, side)) < 0.015f &&
                math.abs(math.dot(curve.c.xz - origin, side)) < 0.015f &&
                math.abs(math.dot(curve.d.xz - origin, side)) < 0.015f;
        }

        internal static NetCourse Span(NetCourse first, NetCourse last)
        {
            first.m_EndPosition = last.m_EndPosition;
            float3 a = first.m_Curve.a, d = last.m_Curve.d;
            first.m_Curve = new Bezier4x3(a, math.lerp(a, d, 1f / 3f), math.lerp(a, d, 2f / 3f), d);
            first.m_Length = math.distance(a, d);
            return first;
        }

        internal static void SetGrade(ref NetCourse course, float startY, float endY)
        {
            course.m_StartPosition.m_Position.y = course.m_Curve.a.y = startY;
            course.m_EndPosition.m_Position.y = course.m_Curve.d.y = endY;
            course.m_Curve.b.y = math.lerp(startY, endY, 1f / 3f);
            course.m_Curve.c.y = math.lerp(startY, endY, 2f / 3f);
            course.m_Length = MathUtils.Length(course.m_Curve);
        }
    }
}
