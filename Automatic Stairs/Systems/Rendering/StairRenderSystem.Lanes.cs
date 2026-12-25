using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem
    {
        private readonly List<Entity> m_WalkLanes = new List<Entity>();
        private readonly List<Entity> m_Connectors = new List<Entity>();

        private void ShiftLane(Entity lane, bool first, bool last, float2 a, float2 b)
        {
            bool saved = EntityManager.HasComponent<StairLaneShift>(lane);
            if (!saved && math.lengthsq(a) + math.lengthsq(b) == 0) return;
            if (!EntityManager.HasComponent<Curve>(lane)) return;
            var data = saved ? EntityManager.GetComponentData<StairLaneShift>(lane) : default;
            var curve = EntityManager.GetComponentData<Curve>(lane);
            if (!data.Fit(ref curve.m_Bezier, first, last, a, b)) return;
            curve.m_Length = Colossal.Mathematics.MathUtils.Length(curve.m_Bezier);
            EntityManager.SetComponentData(lane, curve);
            if (saved) EntityManager.SetComponentData(lane, data);
            else EntityManager.AddComponentData(lane, data);
        }

        private void ShiftApproach(Entity edge, Entity node, float2 shift)
        {
            if (!EntityManager.HasBuffer<Game.Net.SubLane>(node)) return;
            m_Connectors.Clear();
            foreach (var item in EntityManager.GetBuffer<Game.Net.SubLane>(node, true))
            {
                var id = item.m_SubLane;
                if (EntityManager.HasComponent<Game.Net.PedestrianLane>(id) && EntityManager.HasComponent<Lane>(id) &&
                    !EntityManager.HasComponent<Temp>(id) && !EntityManager.HasComponent<Deleted>(id)) m_Connectors.Add(id);
            }
            foreach (var id in m_Connectors)
            {
                var link = EntityManager.GetComponentData<Lane>(id);
                bool first = link.m_StartNode.GetOwnerIndex() == edge.Index;
                bool last = link.m_EndNode.GetOwnerIndex() == edge.Index;
                if (first || last) ShiftLane(id, first, last, shift, shift);
            }
        }

        private void FitWalkingHeight(Entity lane, float4 targetY)
        {
            if (!EntityManager.HasComponent<Curve>(lane)) return;
            bool hasHeight = EntityManager.HasComponent<StairLaneHeight>(lane);
            var height = hasHeight ? EntityManager.GetComponentData<StairLaneHeight>(lane) : default;
            var previous = height;
            var laneCurve = EntityManager.GetComponentData<Curve>(lane);
            var bezier = laneCurve.m_Bezier;
            bool curveChanged = height.Fit(ref bezier, targetY, hasHeight);
            bool needed = math.cmax(math.abs(height.Correction)) > 0.00001f ||
                          (hasHeight && math.cmax(math.abs(previous.Correction)) > 0.00001f);
            if (curveChanged)
            {
                laneCurve.m_Bezier = bezier;
                laneCurve.m_Length = Colossal.Mathematics.MathUtils.Length(bezier);
                EntityManager.SetComponentData(lane, laneCurve);
            }
            if (!needed)
            {
                if (hasHeight) EntityManager.RemoveComponent<StairLaneHeight>(lane);
                return;
            }

            bool stateChanged = !hasHeight || !previous.Correction.Equals(height.Correction) ||
                                !previous.AppliedY.Equals(height.AppliedY);
            if (!stateChanged) return;
            if (hasHeight) EntityManager.SetComponentData(lane, height);
            else EntityManager.AddComponentData(lane, height);
        }

        private void AlignApproachHeight(Entity edge, Entity node, float targetY)
        {
            if (!EntityManager.HasBuffer<Game.Net.SubLane>(node)) return;
            m_Connectors.Clear();
            foreach (var item in EntityManager.GetBuffer<Game.Net.SubLane>(node, true))
            {
                var lane = item.m_SubLane;
                if (EntityManager.HasComponent<Game.Net.PedestrianLane>(lane) && EntityManager.HasComponent<Lane>(lane) &&
                    EntityManager.HasComponent<Curve>(lane) && !EntityManager.HasComponent<Temp>(lane) &&
                    !EntityManager.HasComponent<Deleted>(lane)) m_Connectors.Add(lane);
            }
            foreach (var lane in m_Connectors)
            {
                var path = EntityManager.GetComponentData<Lane>(lane);
                bool first = path.m_StartNode.GetOwnerIndex() == edge.Index;
                bool last = path.m_EndNode.GetOwnerIndex() == edge.Index;
                if (!first && !last) continue;
                bool hasHeight = EntityManager.HasComponent<StairLaneHeight>(lane);
                var height = hasHeight ? EntityManager.GetComponentData<StairLaneHeight>(lane) : default;
                var previous = height;
                var laneCurve = EntityManager.GetComponentData<Curve>(lane);
                var bezier = laneCurve.m_Bezier;
                bool changed = height.FitEndpoints(ref bezier, first, last, first ? targetY : 0,
                    last ? targetY : 0, hasHeight);
                if (changed)
                {
                    laneCurve.m_Bezier = bezier;
                    laneCurve.m_Length = Colossal.Mathematics.MathUtils.Length(bezier);
                    EntityManager.SetComponentData(lane, laneCurve);
                }
                bool needed = math.cmax(math.abs(height.Correction)) > 0.00001f ||
                              (hasHeight && math.cmax(math.abs(previous.Correction)) > 0.00001f);
                if (!needed)
                {
                    if (hasHeight) EntityManager.RemoveComponent<StairLaneHeight>(lane);
                }
                else if (!hasHeight || !previous.Correction.Equals(height.Correction) ||
                         !previous.AppliedY.Equals(height.AppliedY))
                {
                    if (hasHeight) EntityManager.SetComponentData(lane, height);
                    else EntityManager.AddComponentData(lane, height);
                }
            }
        }

        private void UpdateWalkingWidth(Entity edge, StairStyle style, float reserve, float surface, float2 lift)
        {
            if (!EntityManager.HasBuffer<Game.Net.SubLane>(edge)) return;
            m_WalkLanes.Clear();
            foreach (var item in EntityManager.GetBuffer<Game.Net.SubLane>(edge, true))
            {
                var lane = item.m_SubLane;
                if (!EntityManager.HasComponent<Game.Net.PedestrianLane>(lane) ||
                    !EntityManager.HasComponent<EdgeLane>(lane) || !EntityManager.HasComponent<PrefabRef>(lane) ||
                    EntityManager.HasComponent<Deleted>(lane) || EntityManager.HasComponent<Temp>(lane)) continue;
                m_WalkLanes.Add(lane);
            }
            // HumanNavigationSystem reads the two width offsets via CreatureUtils.GetLaneOffset.
            // Keep the EdgeLane and all its original path nodes. Only this flight's
            // pedestrian lanes get offsets, never the shared lane prefab or a path junction.
            const NodeLaneFlags flags = NodeLaneFlags.StartWidthOffset | NodeLaneFlags.EndWidthOffset;
            var route = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            float2 SideAt(float t)
            {
                var tangent = math.normalizesafe(Colossal.Mathematics.MathUtils.Tangent(route.xz, t),
                    math.normalizesafe(route.d.xz - route.a.xz));
                return new float2(tangent.y, -tangent.x) * style.Shift;
            }
            bool align = style.Shift != 0;
            float4 targetY = StairLaneHeight.BuildTarget(route, new float2(0, 1), surface, lift);
            float startHeight = targetY.x;
            float endHeight = targetY.w;
            foreach (var lane in m_WalkLanes)
            {
                var edgeDelta = EntityManager.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                FitWalkingHeight(lane, StairLaneHeight.BuildTarget(route, edgeDelta, surface, lift));
                if (style.Shift != 0 || EntityManager.HasComponent<StairLaneShift>(lane))
                {
                    ShiftLane(lane, true, true, SideAt(edgeDelta.x), SideAt(edgeDelta.y));
                    align = true;
                }
                var prefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
                if (!EntityManager.HasComponent<NetLaneData>(prefab)) continue;
                float original = EntityManager.GetComponentData<NetLaneData>(prefab).m_Width;
                float offset = style.FurnishedWidth(original, reserve) - original;
                bool exists = EntityManager.HasComponent<NodeLane>(lane);
                if (exists)
                {
                    var current = EntityManager.GetComponentData<NodeLane>(lane);
                    if (current.m_Flags != flags || current.m_WidthOffset.x != current.m_WidthOffset.y ||
                        current.m_WidthOffset.x == offset) continue;
                }
                if (offset == 0)
                {
                    if (exists) EntityManager.RemoveComponent<NodeLane>(lane);
                    continue;
                }
                var adjusted = new NodeLane { m_Flags = flags, m_WidthOffset = new float2(offset) };
                if (exists) EntityManager.SetComponentData(lane, adjusted);
                else EntityManager.AddComponentData(lane, adjusted);
                Mod.log.Info($"Stair {edge} deck {style.Width:F1} m, pedestrian lane {lane} changed from {original:F2} m to {original + offset:F2} m.");
            }
            var edgeEnds = EntityManager.GetComponentData<Edge>(edge);
            AlignApproachHeight(edge, edgeEnds.m_Start, startHeight);
            AlignApproachHeight(edge, edgeEnds.m_End, endHeight);
            if (align)
            {
                ShiftApproach(edge, edgeEnds.m_Start, SideAt(0));
                ShiftApproach(edge, edgeEnds.m_End, SideAt(1));
            }
        }

        private void ResetWalkingHeights(Entity edge)
        {
            if (!EntityManager.Exists(edge)) return;
            if (EntityManager.HasBuffer<Game.Net.SubLane>(edge))
            {
                // Removing a component invalidates live ECS buffers. Snapshot the IDs first.
                m_WalkLanes.Clear();
                foreach (var item in EntityManager.GetBuffer<Game.Net.SubLane>(edge, true))
                    m_WalkLanes.Add(item.m_SubLane);
                foreach (var lane in m_WalkLanes) RestoreWalkingHeight(lane, false, false);
            }
            if (!EntityManager.HasComponent<Edge>(edge)) return;
            var ends = EntityManager.GetComponentData<Edge>(edge);
            RestoreApproachHeight(edge, ends.m_Start);
            RestoreApproachHeight(edge, ends.m_End);
        }

        private void RestoreApproachHeight(Entity edge, Entity node)
        {
            if (!EntityManager.HasBuffer<Game.Net.SubLane>(node)) return;
            m_Connectors.Clear();
            foreach (var item in EntityManager.GetBuffer<Game.Net.SubLane>(node, true))
            {
                var lane = item.m_SubLane;
                if (EntityManager.HasComponent<Game.Net.PedestrianLane>(lane) &&
                    EntityManager.HasComponent<Lane>(lane) && EntityManager.HasComponent<StairLaneHeight>(lane) &&
                    !EntityManager.HasComponent<Temp>(lane) && !EntityManager.HasComponent<Deleted>(lane))
                    m_Connectors.Add(lane);
            }
            foreach (var lane in m_Connectors)
            {
                var path = EntityManager.GetComponentData<Lane>(lane);
                bool first = path.m_StartNode.GetOwnerIndex() == edge.Index;
                bool last = path.m_EndNode.GetOwnerIndex() == edge.Index;
                if (first || last) RestoreWalkingHeight(lane, first, last);
            }
        }

        private void RestoreWalkingHeight(Entity lane, bool first, bool last)
        {
            if (!EntityManager.HasComponent<StairLaneHeight>(lane) || !EntityManager.HasComponent<Curve>(lane)) return;
            var height = EntityManager.GetComponentData<StairLaneHeight>(lane);
            var laneCurve = EntityManager.GetComponentData<Curve>(lane);
            var bezier = laneCurve.m_Bezier;
            bool changed = first || last ? height.RestoreEndpoints(ref bezier, first, last) : height.Restore(ref bezier);
            if (changed)
            {
                laneCurve.m_Bezier = bezier;
                laneCurve.m_Length = Colossal.Mathematics.MathUtils.Length(bezier);
                EntityManager.SetComponentData(lane, laneCurve);
            }
            if (!first && !last || math.cmax(math.abs(height.Correction)) < 0.00001f)
                EntityManager.RemoveComponent<StairLaneHeight>(lane);
            else EntityManager.SetComponentData(lane, height);
        }
    }
}
