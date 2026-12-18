using System.Collections.Generic;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using SubObject = Game.Objects.SubObject;

namespace Automatic_Stairs
{
    // Hide only the pillar objects attached to visible stair edges and their
    // junctions. The game retains ownership, collision and path connectivity.
    internal sealed class StairPillars
    {
        private readonly HashSet<Entity> m_Owners = new HashSet<Entity>();
        private readonly HashSet<Entity> m_Wanted = new HashSet<Entity>();
        private readonly HashSet<Entity> m_Hidden = new HashSet<Entity>();
        private readonly List<Entity> m_Done = new List<Entity>();
        private bool m_Reported;

        internal void Begin() => m_Owners.Clear();
        internal void Include(Entity entity) => m_Owners.Add(entity);

        private void Gather(EntityManager em, Entity owner, bool pillar)
        {
            if (!em.HasBuffer<SubObject>(owner)) return;
            foreach (var entry in em.GetBuffer<SubObject>(owner, true))
            {
                var obj = entry.m_SubObject;
                if (!em.HasComponent<PrefabRef>(obj) || em.HasComponent<Deleted>(obj)) continue;
                if (!pillar && !em.HasComponent<PillarData>(em.GetComponentData<PrefabRef>(obj).m_Prefab)) continue;
                if (m_Wanted.Add(obj)) Gather(em, obj, true);
            }
        }

        internal void Clear(EntityManager em)
        {
            Begin();
            Sync(em);
        }

        internal void Sync(EntityManager em)
        {
            m_Wanted.Clear();
            foreach (var owner in m_Owners) Gather(em, owner, false);
            if (!m_Reported && m_Wanted.Count != 0)
            {
                Mod.log.Info($"Replacing {m_Wanted.Count} native stair pillar parts.");
                m_Reported = true;
            }
            // Finish reading buffers before structural changes invalidate them.
            foreach (var obj in m_Wanted)
            {
                if (em.HasComponent<Hidden>(obj)) continue;
                em.AddComponent<Hidden>(obj);
                em.AddComponent<BatchesUpdated>(obj);
                m_Hidden.Add(obj);
            }
            m_Done.Clear();
            foreach (var obj in m_Hidden)
            {
                if (m_Wanted.Contains(obj)) continue;
                m_Done.Add(obj);
                if (!em.HasComponent<Hidden>(obj) || em.HasComponent<Deleted>(obj)) continue;
                if (em.HasComponent<Owner>(obj) && em.HasComponent<Hidden>(em.GetComponentData<Owner>(obj).m_Owner)) continue;
                em.RemoveComponent<Hidden>(obj);
                em.AddComponent<BatchesUpdated>(obj);
            }
            foreach (var obj in m_Done) m_Hidden.Remove(obj);
        }
    }
}
