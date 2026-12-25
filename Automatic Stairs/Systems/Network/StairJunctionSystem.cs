using Colossal.Mathematics;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // Work only on derived junction geometry after the game has fitted its
    // curves. The original path, node positions and saved network stay intact.
    public partial class StairJunctionSystem : GameSystemBase
    {
        private StairPrefabSystem m_Prefabs;
        private EntityQuery m_Edges;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
            m_Edges = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(),
                    ComponentType.ReadOnly<StartNodeGeometry>(), ComponentType.ReadOnly<EndNodeGeometry>() },
                None = new[] { ComponentType.ReadOnly<Road>(), ComponentType.ReadOnly<Deleted>() }
            });
            m_Edges.SetChangedVersionFilter(ComponentType.ReadOnly<StartNodeGeometry>());
            m_Edges.AddChangedVersionFilter(ComponentType.ReadOnly<EndNodeGeometry>());
        }

        protected override void OnUpdate()
        {
            var stairs = m_Prefabs.StairEntity;
            if (stairs == Entity.Null) return;
            using var edges = m_Edges.ToEntityArray(Allocator.Temp);
            foreach (var entity in edges)
            {
                if (EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != stairs ||
                    !EntityManager.HasComponent<Curve>(entity)) continue;
                bool preview = EntityManager.HasComponent<Temp>(entity);
                if (preview && (EntityManager.GetComponentData<Temp>(entity).m_Flags & TempFlags.Delete) != 0) continue;
                Refit(entity, stairs, preview);
            }
        }

        internal void Refit(Entity entity, Entity stairs, bool preview)
        {
            var edge = EntityManager.GetComponentData<Edge>(entity);
            var curve = EntityManager.GetComponentData<Curve>(entity).m_Bezier;
            var axis = math.normalizesafe(curve.d.xz - curve.a.xz);
            AlignApproaches(edge.m_Start, preview, stairs, curve.a, math.normalizesafe(curve.a.xz - curve.b.xz, -axis));
            AlignApproaches(edge.m_End, preview, stairs, curve.d, math.normalizesafe(curve.d.xz - curve.c.xz, axis));
            RepairJoin(entity, edge.m_Start, false, stairs, preview);
            RepairJoin(entity, edge.m_End, true, stairs, preview);
        }

        private JunctionProfile.Approach ReadApproach(Entity id, bool end)
        {
            var curve = EntityManager.GetComponentData<Curve>(id).m_Bezier;
            var body = EntityManager.GetComponentData<EdgeGeometry>(id);
            float2 axis = math.normalizesafe(curve.d.xz - curve.a.xz);
            return new JunctionProfile.Approach
            {
                End = end,
                Toward = end ? math.normalizesafe(curve.d.xz - curve.c.xz, axis) :
                               math.normalizesafe(curve.a.xz - curve.b.xz, -axis),
                Body = end ? body.m_End : body.m_Start,
                Node = end ? EntityManager.GetComponentData<EndNodeGeometry>(id).m_Geometry :
                             EntityManager.GetComponentData<StartNodeGeometry>(id).m_Geometry
            };
        }

        private void WriteApproach(Entity id, JunctionProfile.Approach arm)
        {
            var body = EntityManager.GetComponentData<EdgeGeometry>(id);
            if (arm.End)
            {
                body.m_End = arm.Body;
                EntityManager.SetComponentData(id, new EndNodeGeometry { m_Geometry = arm.Node });
            }
            else
            {
                body.m_Start = arm.Body;
                EntityManager.SetComponentData(id, new StartNodeGeometry { m_Geometry = arm.Node });
            }
            body.m_Bounds |= MathUtils.TightBounds(arm.Body.m_Left) | MathUtils.TightBounds(arm.Body.m_Right);
            EntityManager.SetComponentData(id, body);
        }

        private void RepairJoin(Entity self, Entity vertex, bool end, Entity stairs, bool preview)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(vertex) || !EntityManager.HasComponent<Node>(vertex) ||
                !EntityManager.HasComponent<EdgeGeometry>(self)) return;
            var first = ReadApproach(self, end);
            if (!first.IsFolded && !JunctionProfile.Folded(first.Body)) return;

            // The raw buffer can contain hidden originals and deleted previews.
            // Resolve the same pair the game's network geometry pass sees.
            var edges = new EdgeIterator(self, vertex, GetBufferLookup<ConnectedEdge>(true),
                GetComponentLookup<Edge>(true), GetComponentLookup<Temp>(true), GetComponentLookup<Hidden>(true),
                includeMiddleConnections: true);
            Entity other = Entity.Null;
            bool otherEnd = false;
            while (edges.GetNext(out var link))
            {
                var id = link.m_Edge;
                if (id == self || EntityManager.HasComponent<Deleted>(id)) continue;
                if (link.m_Middle || other != Entity.Null || EntityManager.HasComponent<Temp>(id) != preview ||
                    !EntityManager.HasComponent<PrefabRef>(id) || EntityManager.GetComponentData<PrefabRef>(id).m_Prefab != stairs ||
                    !EntityManager.HasComponent<Curve>(id) || !EntityManager.HasComponent<EdgeGeometry>(id) ||
                    !EntityManager.HasComponent<StartNodeGeometry>(id) || !EntityManager.HasComponent<EndNodeGeometry>(id)) return;
                other = id;
                otherEnd = link.m_End;
            }
            if (other == Entity.Null) return;
            var second = ReadApproach(other, otherEnd);
            var anchor = EntityManager.GetComponentData<Node>(vertex).m_Position;
            float width = EntityManager.GetComponentData<NetGeometryData>(stairs).m_DefaultWidth;
            if (!JunctionProfile.FitStraightJoin(ref first, ref second, anchor, width)) return;
            WriteApproach(self, first);
            WriteApproach(other, second);
            if (preview) Mod.log.Info($"Rebuilt straight landing at {anchor} between {self} and {other}.");
        }

        private void AlignApproaches(Entity vertex, bool preview, Entity stairs, float3 anchor, float2 outward)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(vertex) || !math.all(math.isfinite(anchor))) return;
            var links = EntityManager.GetBuffer<ConnectedEdge>(vertex, true);
            if (links.Length < 2) return;
            foreach (var link in links)
            {
                var other = link.m_Edge;
                if (!EntityManager.HasComponent<Edge>(other) || !EntityManager.HasComponent<PrefabRef>(other) ||
                    EntityManager.HasComponent<Temp>(other) != preview || EntityManager.HasComponent<Deleted>(other) ||
                    EntityManager.HasComponent<Road>(other) || !EntityManager.HasComponent<Curve>(other)) continue;
                if (preview && (EntityManager.GetComponentData<Temp>(other).m_Flags & TempFlags.Delete) != 0) continue;
                var prefab = EntityManager.GetComponentData<PrefabRef>(other).m_Prefab;
                if (!EntityManager.HasComponent<PathwayData>(prefab) || !EntityManager.HasComponent<PlaceableNetData>(prefab))
                    continue;
                var edge = EntityManager.GetComponentData<Edge>(other);
                bool atEnd = edge.m_End == vertex;
                if (!atEnd && edge.m_Start != vertex) continue;
                if (!EntityManager.HasComponent<StartNodeGeometry>(other) || !EntityManager.HasComponent<EndNodeGeometry>(other))
                    continue;
                var node = atEnd ? EntityManager.GetComponentData<EndNodeGeometry>(other).m_Geometry
                                 : EntityManager.GetComponentData<StartNodeGeometry>(other).m_Geometry;
                if (node.m_MiddleRadius > 0 || node.m_Left.m_Length.x < 0 || node.m_Right.m_Length.y < 0) continue;

                var path = EntityManager.GetComponentData<Curve>(other).m_Bezier;
                // Short path pieces inherit steep handles from either stair.
                // Fit both halves to the same plane so refitting the opposite
                // junction cannot leave a hump at the midpoint.
                if (prefab != stairs && EntityManager.HasComponent<EdgeGeometry>(other) &&
                    math.distance(path.a.xz, path.d.xz) <= 32f &&
                    math.abs(path.a.y - path.d.y) <= 0.6f &&
                    math.abs((atEnd ? path.d.y : path.a.y) - anchor.y) <= 0.25f)
                {
                    var body = EntityManager.GetComponentData<EdgeGeometry>(other);
                    Grade(ref body.m_Start, path);
                    Grade(ref body.m_End, path);
                    EntityManager.SetComponentData(other, body);
                    Grade(ref node.m_Left, path);
                    Grade(ref node.m_Right, path);
                    JunctionProfile.Grade(ref node.m_Middle, path.a, path.d);
                    if (links.Length == 2)
                    {
                        JunctionProfile.KeepClear(ref node.m_Left.m_Left, anchor.xz, outward);
                        JunctionProfile.KeepClear(ref node.m_Left.m_Right, anchor.xz, outward);
                        JunctionProfile.KeepClear(ref node.m_Right.m_Left, anchor.xz, outward);
                        JunctionProfile.KeepClear(ref node.m_Right.m_Right, anchor.xz, outward);
                        JunctionProfile.KeepClear(ref node.m_Middle, anchor.xz, outward);
                        Measure(ref node.m_Left);
                        Measure(ref node.m_Right);
                    }
                    if (atEnd) EntityManager.SetComponentData(other, new EndNodeGeometry { m_Geometry = node });
                    else EntityManager.SetComponentData(other, new StartNodeGeometry { m_Geometry = node });
                    continue;
                }

                bool flat = prefab != stairs && math.abs(path.a.y - path.d.y) <= 0.15f &&
                            math.abs((atEnd ? path.d.y : path.a.y) - anchor.y) <= 0.25f &&
                            EntityManager.HasComponent<EdgeGeometry>(other);
                if (flat)
                {
                    var body = EntityManager.GetComponentData<EdgeGeometry>(other);
                    var part = atEnd ? body.m_End : body.m_Start;
                    JunctionProfile.LevelApproach(ref part.m_Left, atEnd, anchor.y);
                    JunctionProfile.LevelApproach(ref part.m_Right, atEnd, anchor.y);
                    Measure(ref part);
                    if (atEnd) body.m_End = part;
                    else body.m_Start = part;
                    body.m_Bounds.min.y = math.min(body.m_Bounds.min.y, anchor.y);
                    body.m_Bounds.max.y = math.max(body.m_Bounds.max.y, anchor.y);
                    EntityManager.SetComponentData(other, body);
                }

                // Multiple approaches share a junction. Only a one-to-one
                // path connection can safely move its horizontal seam.
                bool trim = links.Length == 2 && prefab != stairs;
                Fit(ref node.m_Left.m_Left, anchor, outward, flat, trim);
                Fit(ref node.m_Left.m_Right, anchor, outward, flat, trim);
                Fit(ref node.m_Right.m_Left, anchor, outward, flat, trim);
                Fit(ref node.m_Right.m_Right, anchor, outward, flat, trim);
                Fit(ref node.m_Middle, anchor, outward, flat, trim);
                Measure(ref node.m_Left);
                Measure(ref node.m_Right);
                node.m_Bounds.min = math.min(node.m_Bounds.min, math.min(node.m_Left.m_Left.d, node.m_Right.m_Right.d));
                node.m_Bounds.max = math.max(node.m_Bounds.max, math.max(node.m_Left.m_Left.d, node.m_Right.m_Right.d));
                if (atEnd) EntityManager.SetComponentData(other, new EndNodeGeometry { m_Geometry = node });
                else EntityManager.SetComponentData(other, new StartNodeGeometry { m_Geometry = node });
            }
        }

        private static void Fit(ref Bezier4x3 curve, float3 anchor, float2 outward, bool flat, bool trim)
        {
            JunctionProfile.MeetLanding(ref curve, anchor.y, flat);
            if (trim) JunctionProfile.KeepClear(ref curve, anchor.xz, outward);
        }

        private static void Grade(ref Segment part, Bezier4x3 path)
        {
            JunctionProfile.Grade(ref part.m_Left, path.a, path.d);
            JunctionProfile.Grade(ref part.m_Right, path.a, path.d);
            Measure(ref part);
        }

        private static void Measure(ref Segment part)
        {
            part.m_Length = new float2(MathUtils.Length(part.m_Left), MathUtils.Length(part.m_Right));
        }
    }
}

