using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // One place per bench. The reservation lives only in the simulation's
    // copy, never in the saved style or the distant mesh.
    internal struct BenchSpot
    {
        internal float3 Position, Facing;
        internal Entity Occupant;
        internal Transform Approach;
        private uint m_Started, m_LastSeen;
        private bool m_Sitting;

        internal bool InUse(uint frame) => Occupant != Entity.Null && frame - m_LastSeen < 120;
        internal bool RecentlyUsedBy(Entity walker, uint frame) =>
            Occupant == walker && frame - m_Started < 1800;

        internal void Claim(Entity walker, uint frame, Transform approach)
        {
            Occupant = walker;
            m_Started = m_LastSeen = frame;
            Approach = approach;
            m_Sitting = false;
        }

        internal bool Visit(uint frame, float3 position, ref HumanNavigation navigation)
        {
            // Match HumanMoveSystem's 16-frame movement step. Let the next
            // native navigation target take over on timeout or departure.
            if (!InUse(frame) || frame - m_Started >= (m_Sitting ? 480u : 240u)) return false;
            m_LastSeen = frame;
            float distance = math.distance(position, Approach.m_Position);
            if (!m_Sitting && distance > 0.06f)
            {
                navigation.m_TargetPosition = Approach.m_Position;
                navigation.m_TargetDirection = default;
                navigation.m_MaxSpeed = math.min(1.4f, distance * (60f / 16));
                return true;
            }
            if (!m_Sitting)
            {
                m_Sitting = true;
                m_Started = frame;
            }
            navigation.m_MaxSpeed = 0;
            navigation.m_TargetPosition = position;
            navigation.m_TargetDirection = navigation.m_LastActivity == (byte)ActivityType.BenchSitting
                ? default : math.forward(Approach.m_Rotation).xz;
            navigation.m_TargetActivity = (byte)ActivityType.BenchSitting;
            return true;
        }
    }
}
