using Game;
using Game.Prefabs;
using Unity.Entities;
using UnityEngine;

namespace Automatic_Stairs
{
    // Replace the stair prefab's stock visuals while keeping its sections and lanes.
    public partial class StairSurfaceSystem : GameSystemBase
    {
        private StairPrefabSystem m_Prefabs;
        private bool m_ShaderError;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
        }

        private bool IsPillar(Entity prefab)
        {
            if (EntityManager.HasComponent<PillarData>(prefab)) return true;
            if (!EntityManager.HasBuffer<PlaceholderObjectElement>(prefab)) return false;
            foreach (var candidate in EntityManager.GetBuffer<PlaceholderObjectElement>(prefab, true))
                if (EntityManager.HasComponent<PillarData>(candidate.m_Object)) return true;
            return false;
        }

        // A hidden pavement-path pillar still collides during tool validation.
        // Remove its placement rule on our cloned prefab before nodes are built.
        private void RemoveStockPillars(Entity stairs)
        {
            if (!EntityManager.HasBuffer<SubObject>(stairs)) return;
            var objects = EntityManager.GetBuffer<SubObject>(stairs, true);
            for (int i = objects.Length - 1; i >= 0; i--)
            {
                if (!IsPillar(objects[i].m_Prefab)) continue;
                EntityManager.GetBuffer<SubObject>(stairs).RemoveAt(i);
                Mod.log.Info("Removed a native pillar placement rule from Stairs.");
            }
        }

        protected override void OnUpdate()
        {
            var entity = m_Prefabs.StairEntity;
            if (entity == Entity.Null || !EntityManager.HasBuffer<NetGeometrySection>(entity) ||
                !EntityManager.HasComponent<NetGeometryData>(entity)) return;
            RemoveStockPillars(entity);
            var geometry = EntityManager.GetComponentData<NetGeometryData>(entity);
            const Game.Net.GeometryFlags stairFlags = Game.Net.GeometryFlags.SmoothElevation | Game.Net.GeometryFlags.StraightEnds;
            // The inherited pavement grading builds an embankment beneath the first
            // non-elevated section. Our freestanding mesh needs neither fill nor holes.
            const Game.Net.GeometryFlags grading = Game.Net.GeometryFlags.FlattenTerrain | Game.Net.GeometryFlags.ClipTerrain;
            var flags = (geometry.m_Flags | stairFlags) & ~grading;
            // A regular path waits until 2 m to transition away from ground.
            // On moderate slopes this leaves a separate, terrain-snapped stub.
            if (geometry.m_Flags != flags || geometry.m_ElevationLimit != StairGeometry.ElevationLimit)
            {
                geometry.m_Flags = flags;
                geometry.m_ElevationLimit = StairGeometry.ElevationLimit;
                EntityManager.SetComponentData(entity, geometry);
            }
            var shader = Shader.Find("HDRP/Lit");
            if (shader == null || !shader.isSupported)
            {
                if (!m_ShaderError)
                    Mod.log.Error("The HDRP/Lit shader is unavailable; retaining native path visuals.");
                m_ShaderError = true;
                return;
            }

            const NetSectionFlags hiddenLayers = NetSectionFlags.HiddenSurface | NetSectionFlags.HiddenBottom |
                                                 NetSectionFlags.HiddenTop | NetSectionFlags.HiddenSide;
            var sections = EntityManager.GetBuffer<NetGeometrySection>(entity, true);
            bool needsUpdate = false;
            for (int i = 0; i < sections.Length; i++)
                needsUpdate |= (sections[i].m_Flags & hiddenLayers) != hiddenLayers;
            if (!needsUpdate) return;

            // Do not set Hidden itself: it participates in section selection.
            sections = EntityManager.GetBuffer<NetGeometrySection>(entity);
            for (int i = 0; i < sections.Length; i++)
            {
                var section = sections[i];
                section.m_Flags |= hiddenLayers;
                sections[i] = section;
            }
            Mod.log.Info("Stair decks and landing rails enabled. Native stair terrain grading disabled.");
        }
    }
}

