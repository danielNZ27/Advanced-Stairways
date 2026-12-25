using System.Collections.Generic;
using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // Runs after the tool has resolved snaps and before it creates nodes and lanes.
    public partial class StairCourseSystem : GameSystemBase
    {
        private EntityQuery m_Query;
        private EntityQuery m_Placed;
        private StairPrefabSystem m_Prefabs;
        private TerrainSystem m_Terrain;
        private readonly List<(Entity id, int seed, NetCourse course)> m_Parts = new List<(Entity, int, NetCourse)>();
        private int m_Reports;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Placed = GetEntityQuery(ComponentType.ReadOnly<StairStyle>(), ComponentType.ReadOnly<Game.Net.Edge>(),
                ComponentType.ReadOnly<Game.Net.Curve>(), ComponentType.Exclude<Temp>(), ComponentType.Exclude<Deleted>());
            m_Query = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<CreationDefinition>(), ComponentType.ReadOnly<Updated>(),
                              ComponentType.ReadWrite<NetCourse>() },
                None = new[] { ComponentType.ReadOnly<OwnerDefinition>(), ComponentType.ReadOnly<Deleted>() }
            });
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdate()
        {
            var prefab = m_Prefabs.StairEntity;
            if (prefab == Entity.Null) return;
            m_Parts.Clear();
            using (var entities = m_Query.ToEntityArray(Allocator.Temp))
            {
                foreach (var id in entities)
                {
                    var def = EntityManager.GetComponentData<CreationDefinition>(id);
                    if (def.m_Prefab != prefab && def.m_Original == Entity.Null && def.m_Owner == Entity.Null &&
                        (def.m_Flags & (CreationFlags.SubElevation | CreationFlags.Delete)) == CreationFlags.SubElevation &&
                        EntityManager.HasComponent<PathwayData>(def.m_Prefab) && EntityManager.HasComponent<NetGeometryData>(def.m_Prefab)
                        && !m_Placed.IsEmptyIgnoreFilter)
                        JoinLandings(id, def);
                    if (def.m_Prefab != prefab || def.m_Original != Entity.Null || def.m_Owner != Entity.Null ||
                        (def.m_Flags & (CreationFlags.SubElevation | CreationFlags.Delete)) != CreationFlags.SubElevation) continue;
                    var course = EntityManager.GetComponentData<NetCourse>(id);
                    if (StairCourse.Eligible(course)) m_Parts.Add((id, def.m_RandomSeed, course));
                }
            }
            if (m_Parts.Count == 0) return;
            var terrain = m_Terrain.GetHeightData();
            float limit = EntityManager.GetComponentData<NetGeometryData>(prefab).m_EdgeLengthRange.max;
            m_Parts.Sort((a, b) => a.seed.CompareTo(b.seed));
            for (int first = 0; first < m_Parts.Count;)
            {
                int last = first;
                while (last + 1 < m_Parts.Count)
                {
                    var a = m_Parts[last];
                    var b = m_Parts[last + 1];
                    if (!StairCourse.Follows(a.seed, a.course.m_EndPosition, b.seed, b.course.m_StartPosition)) break;
                    last++;
                }
                Grade(first, last, limit, ref terrain);
                first = last + 1;
            }
        }

        // Turn an elevated path brushing an exposed stair end into a native
        // T junction before the game builds railings, lanes and pedestrian links.
        private void JoinLandings(Entity id, CreationDefinition def)
        {
            var course = EntityManager.GetComponentData<NetCourse>(id);
            if (!StairCourse.Eligible(course) || math.cmax(course.m_Elevation) < 1 ||
                ((course.m_StartPosition.m_Flags | course.m_EndPosition.m_Flags) &
                 (CoursePosFlags.DisableMerge | CoursePosFlags.IsParallel)) != 0) return;
            float radius = math.min(3.5f, EntityManager.GetComponentData<NetGeometryData>(def.m_Prefab).m_DefaultWidth * 0.5f + 1.4f);
            using var stairs = m_Placed.ToEntityArray(Allocator.Temp);
            var hits = new List<(float t, Entity node, float3 pos)>();
            foreach (var stair in stairs)
            {
                var edge = EntityManager.GetComponentData<Game.Net.Edge>(stair);
                var line = EntityManager.GetComponentData<Game.Net.Curve>(stair).m_Bezier;
                for (int k = 0; k < 2; k++)
                {
                    var node = k == 0 ? edge.m_Start : edge.m_End;
                    if (node == course.m_StartPosition.m_Entity || node == course.m_EndPosition.m_Entity ||
                        !EntityManager.HasBuffer<Game.Net.ConnectedEdge>(node) ||
                        EntityManager.GetBuffer<Game.Net.ConnectedEdge>(node, true).Length != 1) continue;
                    float3 p = k == 0 ? line.a : line.d;
                    if (p.y < (k == 0 ? line.d.y : line.a.y) - 0.1f) continue;
                    var inward = math.normalizesafe((k == 0 ? line.b - line.a : line.c - line.d).xz);
                    if (JunctionProfile.NearLanding(course.m_Curve, p, inward, radius, out var t))
                        hits.Add((t, node, p));
                }
            }
            if (hits.Count == 0) return;
            hits.Sort((a,b) => a.t.CompareTo(b.t));
            float previous = 0;
            var original = course.m_Curve;
            foreach (var hit in hits)
            {
                if (math.distance(course.m_Curve.a.xz, hit.pos.xz) < 5f) continue;
                var first = course;
                float t = (hit.t - previous) / (1 - previous);
                first.m_Curve = MathUtils.Cut(course.m_Curve, new Bounds1(0, t));
                course.m_Curve = MathUtils.Cut(course.m_Curve, new Bounds1(t, 1));
                first.m_Curve.c += hit.pos - first.m_Curve.d;
                course.m_Curve.b += hit.pos - course.m_Curve.a;
                first.m_Curve.d = course.m_Curve.a = hit.pos;
                var snap = new CoursePos { m_Entity = hit.node, m_Position = hit.pos,
                    m_Rotation = Game.Net.NetUtils.GetNodeRotation(MathUtils.Tangent(original, hit.t)),
                    m_Elevation = course.m_Elevation, m_ParentMesh = -1, m_CourseDelta = 1 };
                first.m_EndPosition = snap;
                snap.m_CourseDelta = 0;
                course.m_StartPosition = snap;
                first.m_Length = MathUtils.Length(first.m_Curve);
                course.m_Length = MathUtils.Length(course.m_Curve);
                var part = EntityManager.Instantiate(id);
                EntityManager.SetComponentData(part, first);
                EntityManager.SetComponentData(part, def);
                def.m_RandomSeed = unchecked(def.m_RandomSeed + 1);
                previous = hit.t;
            }
            EntityManager.SetComponentData(id, course);
            EntityManager.SetComponentData(id, def);
        }

        private void Grade(int first, int last, float limit, ref TerrainHeightData terrain)
        {
            var start = m_Parts[first].course;
            var end = m_Parts[last].course;
            float3 a = start.m_Curve.a, d = end.m_Curve.d;
            var direction = math.normalizesafe(d.xz - a.xz);
            bool straight = math.distance(a.xz, d.xz) <= limit;
            float run = 0;
            for (int i = first; i <= last; i++)
            {
                var curve = m_Parts[i].course.m_Curve;
                straight &= StairCourse.OnLine(curve, a.xz, direction);
                run += MathUtils.Length(curve.xz);
            }
            if (!math.isfinite(run) || run < 0.01f) return;
            if (first != last && straight)
            {
                // These are disposable tool definitions only. No placed edge is removed.
                var span = StairCourse.Span(start, end);
                SetElevation(ref span, ref terrain);
                EntityManager.SetComponentData(m_Parts[first].id, span);
                for (int i = first + 1; i <= last; i++) EntityManager.DestroyEntity(m_Parts[i].id);
                if (m_Reports++ < 8)
                    Mod.log.Info($"Joined {last - first + 1} stair sections into a {run:F1} m run from {a.y:F2} to {d.y:F2}.");
                return;
            }

            // Preserve horizontal bends and mandatory length splits. Their internal
            // nodes use distance along the route instead of the terrain profile.
            float distance = 0, y = a.y;
            for (int i = first; i <= last; i++)
            {
                var part = m_Parts[i];
                var course = part.course;
                distance += MathUtils.Length(course.m_Curve.xz);
                float next = i == last ? d.y : math.lerp(a.y, d.y, distance / run);
                StairCourse.SetGrade(ref course, y, next);
                if (i > first) SetInternalElevation(ref course.m_StartPosition, ref terrain);
                if (i < last) SetInternalElevation(ref course.m_EndPosition, ref terrain);
                SetElevation(ref course, ref terrain);
                EntityManager.SetComponentData(part.id, course);
                y = next;
            }
        }

        private static float Clearance(float3 point, ref TerrainHeightData terrain)
        {
            float height = point.y - TerrainUtils.SampleHeight(ref terrain, point);
            return math.max(2 * StairGeometry.ElevationLimit, height);
        }

        private static void SetInternalElevation(ref CoursePos pos, ref TerrainHeightData terrain)
        {
            pos.m_Flags &= ~(CoursePosFlags.LeftTransition | CoursePosFlags.RightTransition);
            pos.m_Elevation = Clearance(pos.m_Position, ref terrain);
        }

        private static void SetElevation(ref NetCourse course, ref TerrainHeightData terrain)
        {
            // Zero edge elevation makes GenerateEdgesSystem re-sample the ground.
            // Leave both clicked node elevations intact so paths can still snap.
            float3 mid = MathUtils.Position(course.m_Curve, 0.5f);
            if (math.abs(course.m_Curve.d.y - course.m_Curve.a.y) > 0.05f ||
                math.abs(mid.y - TerrainUtils.SampleHeight(ref terrain, mid)) >= StairGeometry.ElevationLimit)
                course.m_Elevation = Clearance(mid, ref terrain);
        }
    }
}
