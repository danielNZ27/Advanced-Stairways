using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Automatic_Stairs
{
    // Register before saved prefab references are resolved. The game owns the
    // nodes, edges, lanes, costs and persistence of this network like any path.
    public partial class StairPrefabSystem : GameSystemBase
    {
        private PrefabSystem m_Prefabs;
        private EntityQuery m_Paths;
        private PathwayPrefab m_Stairs;
        internal Entity StairEntity => m_Stairs != null && m_Prefabs.TryGetEntity(m_Stairs, out var entity)
            ? entity : Entity.Null;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Paths = GetEntityQuery(ComponentType.ReadOnly<PathwayData>(), ComponentType.ReadOnly<PrefabData>());
        }

        protected override void OnWorldReady() => Register();
        protected override void OnUpdate() => Register();

        private void Register()
        {
            if (m_Stairs != null) return;
            using var paths = m_Paths.ToEntityArray(Allocator.Temp);
            foreach (var entity in paths)
            {
                if (!m_Prefabs.TryGetPrefab<PathwayPrefab>(entity, out var path) ||
                    path.name != "Pavement Path" || !path.isBuiltin ||
                    !path.Has<PlaceableNet>() || !path.HasPedestrianLanes()) continue;

                var stairs = (PathwayPrefab)path.Clone(Mod.AssetName);
                // Legacy IDs must continue to resolve to the original path.
                stairs.Remove<ObsoleteIdentifiers>();
                stairs.m_MaxSlopeSteepness = 1f; // rise / horizontal run
                if (!stairs.TryGet<UIObject>(out var ui) || ui.m_Group == null)
                {
                    Mod.log.Error("Pavement Path has no build menu group.");
                    return;
                }
                ui.m_Priority++;
                if (Mod.Icon != null) ui.m_Icon = Mod.Icon;
                if (!m_Prefabs.AddPrefab(stairs))
                {
                    Mod.log.Error("Could not register the Stairs network.");
                    return;
                }
                m_Stairs = stairs;
                Mod.log.Info($"Registered Stairs in {ui.m_Group.name}. Slope limits: Stairs {stairs.m_MaxSlopeSteepness}, Pavement Path {path.m_MaxSlopeSteepness}.");
                return;
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            if (mode != GameMode.Game) return;
            var entity = StairEntity;
            if (entity == Entity.Null || !EntityManager.HasComponent<UIObjectData>(entity))
            {
                Mod.log.Error("Stairs unavailable. Check the built-in Pavement Path and prefab initialization.");
                return;
            }

            var data = EntityManager.GetComponentData<NetGeometryData>(entity);
            var group = EntityManager.GetComponentData<UIObjectData>(entity).m_Group;
            foreach (var entry in EntityManager.GetBuffer<UIGroupElement>(group, true))
            {
                if (entry.m_Prefab != entity) continue;
                Mod.log.Info($"Stairs menu entry ready. Width {data.m_DefaultWidth} m, slope limit {data.m_MaxSlopeSteepness}.");
                return;
            }
            Mod.log.Error("Stairs missing from the path menu.");
        }
    }
}
