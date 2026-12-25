using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Colossal.Mathematics;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem
    {
        private struct Arm
        {
            public Entity Id;
            public bool End, Left;
            public float2 Target, Direction, Post;
            public float Run;
            public EdgeNodeGeometry Node;
            public EdgeGeometry Body;
        }

        private bool TryOpening(Entity stair, Entity vertex, StairStyle style, out StairGeometry.Join result)
        {
            result = default;
            if (!EntityManager.HasComponent<Node>(vertex)) return false;
            var edge = EntityManager.GetComponentData<Edge>(stair);
            var route = EntityManager.GetComponentData<Curve>(stair).m_Bezier;
            bool start = edge.m_Start == vertex;
            float drop = start ? route.a.y - route.d.y : route.d.y - route.a.y;
            if (drop < 0.15f || StairGeometry.IsLevel(drop, MathUtils.Length(route.xz), style.Mode, OnGround(route))) return false;
            float2 center = (start ? route.a : route.d).xz;
            float2 inward = IntoEdge(stair, vertex);
            float2 lateral = new float2(inward.y, -inward.x);
            float shift = start ? style.Shift : -style.Shift;
            Arm minus = default, plus = default;
            foreach (var item in EntityManager.GetBuffer<ConnectedEdge>(vertex, true))
            {
                var id = item.m_Edge;
                if (id == stair || EntityManager.HasComponent<Temp>(id) || EntityManager.HasComponent<Deleted>(id)) continue;
                if (!EntityManager.HasComponent<PrefabRef>(id) || EntityManager.HasComponent<Road>(id) ||
                    !EntityManager.HasComponent<EdgeGeometry>(id) || !EntityManager.HasComponent<Curve>(id) ||
                    !EntityManager.HasComponent<Edge>(id) || !EntityManager.HasComponent<StartNodeGeometry>(id) ||
                    !EntityManager.HasComponent<EndNodeGeometry>(id)) continue;
                var prefab = EntityManager.GetComponentData<PrefabRef>(id).m_Prefab;
                if (prefab == m_Prefabs.StairEntity || !EntityManager.HasComponent<PathwayData>(prefab)) continue;
                var ends = EntityManager.GetComponentData<Edge>(id);
                bool end = ends.m_End == vertex;
                if (!end && ends.m_Start != vertex) continue;
                var axis = IntoEdge(id, vertex);
                float dot = math.dot(axis, lateral);
                if (math.abs(dot) < 0.65f) continue;
                var n = end ? EntityManager.GetComponentData<EndNodeGeometry>(id).m_Geometry :
                              EntityManager.GetComponentData<StartNodeGeometry>(id).m_Geometry;
                if (n.m_MiddleRadius > 0 || !ValidLip(n)) continue;
                bool left = math.dot(n.m_Left.m_Left.a.xz - n.m_Right.m_Right.a.xz, inward) > 0;
                var lip = left ? n.m_Left.m_Left : n.m_Right.m_Right;
                float2 target = JunctionProfile.Opening(center, inward, lip.a.xz, axis, math.sign(dot), shift, style.Width);
                var body = EntityManager.GetComponentData<EdgeGeometry>(id);
                var half = end ? body.m_End : body.m_Start;
                float2 middle = end ? (half.m_Left.a.xz + half.m_Right.a.xz)*0.5f : (half.m_Left.d.xz + half.m_Right.d.xz)*0.5f;
                if (!math.all(math.isfinite(target)) || math.distance(target, center) > 10 ||
                    math.dot(middle - target, axis) < 0.85f || math.distance(lip.d.xz, target) > 7) continue;
                float available = math.dot(middle - target, axis);
                float setback = JunctionProfile.RailSetback(style.Width, available);
                float2 normal = new float2(-axis.y, axis.x);
                if (math.dot(normal, inward) > 0) normal = -normal;
                var arm = new Arm { Id = id, End = end, Left = left, Node = n, Body = body,
                    Target = target + axis * setback, Direction = axis, Post = target + normal * 0.18f,
                    Run = JunctionProfile.RailRun(available - setback) };
                if (dot < 0) minus = arm;
                else plus = arm;
            }
            if (minus.Id == Entity.Null || plus.Id == Entity.Null || math.dot(minus.Direction, plus.Direction) > -0.65f)
                return false;
            FitArm(minus);
            FitArm(plus);
            result = new StairGeometry.Join(minus.Target, plus.Target, true, center, repair: true,
                posts: new float4(minus.Post, plus.Post));
            return true;
        }

        private void FitArm(Arm arm)
        {
            ref var lip = ref (arm.Left ? ref arm.Node.m_Left.m_Left : ref arm.Node.m_Right.m_Right);
            ref var half = ref (arm.End ? ref arm.Body.m_End : ref arm.Body.m_Start);
            float2 cut = arm.Target + arm.Direction * arm.Run;
            float2 delta = cut - lip.a.xz;
            if (math.lengthsq(delta) < 0.000001f && math.distancesq(lip.d.xz, arm.Target) < 0.000001f) return;
            JunctionProfile.MovePathSection(ref half, arm.End, ref arm.Node, delta);
            lip.b.xz = math.lerp(cut, arm.Target, 0.33f);
            lip.c.xz = math.lerp(cut, arm.Target, 0.67f);
            lip.d.xz = arm.Target;
            half.m_Length = new float2(MathUtils.Length(half.m_Left), MathUtils.Length(half.m_Right));
            arm.Node.m_Left.m_Length = new float2(MathUtils.Length(arm.Node.m_Left.m_Left), MathUtils.Length(arm.Node.m_Left.m_Right));
            arm.Node.m_Right.m_Length = new float2(MathUtils.Length(arm.Node.m_Right.m_Left), MathUtils.Length(arm.Node.m_Right.m_Right));
            float2 far = arm.Left ? arm.Node.m_Right.m_Right.a.xz : arm.Node.m_Left.m_Left.a.xz;
            float2 low = math.min(cut, far), high = math.max(cut, far);
            arm.Body.m_Bounds.min.xz = math.min(arm.Body.m_Bounds.min.xz, low);
            arm.Body.m_Bounds.max.xz = math.max(arm.Body.m_Bounds.max.xz, high);
            arm.Node.m_Bounds.min.xz = math.min(arm.Node.m_Bounds.min.xz, math.min(low, arm.Target));
            arm.Node.m_Bounds.max.xz = math.max(arm.Node.m_Bounds.max.xz, math.max(high, arm.Target));
            EntityManager.SetComponentData(arm.Id, arm.Body);
            if (arm.End) EntityManager.SetComponentData(arm.Id, new EndNodeGeometry { m_Geometry = arm.Node });
            else EntityManager.SetComponentData(arm.Id, new StartNodeGeometry { m_Geometry = arm.Node });
            if (!EntityManager.HasComponent<BatchesUpdated>(arm.Id)) EntityManager.AddComponent<BatchesUpdated>(arm.Id);
        }
    }
}
