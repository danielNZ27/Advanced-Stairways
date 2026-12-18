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
    public partial class StairCurveSystem : GameSystemBase
    {
        private StairPrefabSystem m_Prefabs;
        private EntityQuery m_Edges;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
            m_Edges = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Updated>(),
                    ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadWrite<Curve>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() }
            });
        }

        protected override void OnUpdate()
        {
            Entity prefab = m_Prefabs.StairEntity;
            if (prefab == Entity.Null) return;
            using (var entities = m_Edges.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    var temp = EntityManager.GetComponentData<Temp>(entity);
                    if ((temp.m_Flags & TempFlags.Create) == 0 ||
                        EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != prefab) continue;
                    var curve = EntityManager.GetComponentData<Curve>(entity);
                    var bezier = curve.m_Bezier;
                    if (!math.all(math.isfinite(bezier.a)) || !math.all(math.isfinite(bezier.d)))
                    {
                        Mod.log.Error($"Cannot straighten stair edge {entity}: invalid endpoints.");
                        continue;
                    }
                    bezier.b.y = math.lerp(bezier.a.y, bezier.d.y, 1f / 3f);
                    bezier.c.y = math.lerp(bezier.a.y, bezier.d.y, 2f / 3f);
                    curve.m_Bezier = bezier;
                    curve.m_Length = MathUtils.Length(bezier);
                    EntityManager.SetComponentData(entity, curve);
                }
            }
        }
    }
}
