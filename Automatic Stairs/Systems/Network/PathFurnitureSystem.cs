using Game;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Prefabs;
using Game.Rendering;
using Game.Simulation;
using Game.Tools;
using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // Runs between human navigation and movement. Keep the original trip,
    // path elements and lane progress so normal navigation resumes after a rest.
    public partial class PathFurnitureSystem : GameSystemBase
    {
        private SimulationSystem m_Simulation;
        private EntityQuery m_Walkers;
        private NativeParallelMultiHashMap<Entity, BenchSpot> m_Benches;
        private NativeParallelHashSet<Entity> m_Middle;
        private Unity.Jobs.JobHandle m_LastJob;
        private bool m_Active;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Simulation = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Benches = new NativeParallelMultiHashMap<Entity, BenchSpot>(32, Allocator.Persistent);
            m_Middle = new NativeParallelHashSet<Entity>(16, Allocator.Persistent);
            m_Walkers = GetEntityQuery(ComponentType.ReadOnly<Human>(), ComponentType.ReadOnly<UpdateFrame>(),
                ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>(),
                ComponentType.ReadWrite<HumanCurrentLane>(), ComponentType.ReadWrite<HumanNavigation>(),
                ComponentType.Exclude<CurrentVehicle>(), ComponentType.Exclude<Stopped>(),
                ComponentType.Exclude<Stumbling>(), ComponentType.Exclude<Game.Events.InvolvedInAccident>(),
                ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>());
        }

        internal void Register(Entity edge, StairGeometry shape)
        {
            if (!shape.HasMiddleRow && shape.BenchSpots == null) return;
            m_LastJob.Complete();
            if (shape.HasMiddleRow) m_Middle.Add(edge);
            if (shape.BenchSpots != null)
                foreach (var bench in shape.BenchSpots) m_Benches.Add(edge, bench);
            m_Active = true;
        }

        internal void Unregister(Entity edge)
        {
            if (!m_Active) return;
            m_LastJob.Complete();
            m_Middle.Remove(edge);
            m_Benches.Remove(edge);
            m_Active = !m_Benches.IsEmpty || !m_Middle.IsEmpty;
        }

        protected override void OnDestroy()
        {
            m_LastJob.Complete();
            m_Active = false;
            m_Benches.Dispose();
            m_Middle.Dispose();
            base.OnDestroy();
        }

        protected override void OnUpdate()
        {
            if (!m_Active) return;
            uint frame = m_Simulation.frameIndex;
            m_Walkers.ResetFilter();
            m_Walkers.SetSharedComponentFilter(new UpdateFrame(frame % 16));
            // One job owns all claims, including when walkers on different
            // sublanes of the same edge reach a bench in the same frame.
            m_LastJob = Dependency = new FurnitureJob
            {
                Frame = frame, Benches = m_Benches, Middle = m_Middle,
                Entities = GetEntityTypeHandle(),
                Lanes = GetComponentTypeHandle<HumanCurrentLane>(),
                Navigation = GetComponentTypeHandle<HumanNavigation>(),
                Owners = GetComponentLookup<Owner>(true),
                Humans = GetComponentTypeHandle<Human>(true),
                Transforms = GetComponentTypeHandle<Transform>(true),
                Prefabs = GetComponentTypeHandle<PrefabRef>(true),
                Creatures = GetComponentLookup<CreatureData>(true),
                Members = GetComponentTypeHandle<GroupMember>(true),
                Groups = GetBufferTypeHandle<GroupCreature>(true),
                Seeds = GetComponentTypeHandle<PseudoRandomSeed>(true),
                Meshes = GetBufferTypeHandle<MeshGroup>(true),
                SubGroups = GetBufferLookup<SubMeshGroup>(true),
                Characters = GetBufferLookup<CharacterElement>(true),
                SubMeshes = GetBufferLookup<SubMesh>(true),
                Clips = GetBufferLookup<AnimationClip>(true),
                Motions = GetBufferLookup<AnimationMotion>(true)
            }.Schedule(m_Walkers, Dependency);
        }

        [BurstCompile]
        private struct FurnitureJob : IJobChunk
        {
            public uint Frame;
            public NativeParallelMultiHashMap<Entity, BenchSpot> Benches;
            [ReadOnly] public NativeParallelHashSet<Entity> Middle;
            [ReadOnly] public EntityTypeHandle Entities;
            public ComponentTypeHandle<HumanCurrentLane> Lanes;
            public ComponentTypeHandle<HumanNavigation> Navigation;
            [ReadOnly] public ComponentLookup<Owner> Owners;
            [ReadOnly] public ComponentTypeHandle<Human> Humans;
            [ReadOnly] public ComponentTypeHandle<Transform> Transforms;
            [ReadOnly] public ComponentTypeHandle<PrefabRef> Prefabs;
            [ReadOnly] public ComponentLookup<CreatureData> Creatures;
            [ReadOnly] public ComponentTypeHandle<GroupMember> Members;
            [ReadOnly] public BufferTypeHandle<GroupCreature> Groups;
            [ReadOnly] public ComponentTypeHandle<PseudoRandomSeed> Seeds;
            [ReadOnly] public BufferTypeHandle<MeshGroup> Meshes;
            [ReadOnly] public BufferLookup<SubMeshGroup> SubGroups;
            [ReadOnly] public BufferLookup<CharacterElement> Characters;
            [ReadOnly] public BufferLookup<SubMesh> SubMeshes;
            [ReadOnly] public BufferLookup<AnimationClip> Clips;
            [ReadOnly] public BufferLookup<AnimationMotion> Motions;

            public void Execute(in ArchetypeChunk chunk, int chunkIndex, bool useEnabledMask, in v128 mask)
            {
                var lanes = chunk.GetNativeArray(ref Lanes);
                var ids = chunk.GetNativeArray(Entities);
                var navigation = chunk.GetNativeArray(ref Navigation);
                var transforms = chunk.GetNativeArray(ref Transforms);
                var humans = chunk.GetNativeArray(ref Humans);
                var prefabs = chunk.GetNativeArray(ref Prefabs);
                var seeds = chunk.GetNativeArray(ref Seeds);
                var meshes = chunk.GetBufferAccessor(ref Meshes);
                var members = chunk.GetNativeArray(ref Members);
                var groups = chunk.GetBufferAccessor(ref Groups);
                for (int i = 0; i < chunk.Count; i++)
                {
                    var lane = lanes[i];
                    if (!Owners.TryGetComponent(lane.m_Lane, out var owner)) continue;
                    var edge = owner.m_Owner;
                    if (Middle.Contains(edge))
                    {
                        // Native lateral positions span -0.5..0.5 of usable width.
                        // Keep each pedestrian on their chosen side of the divider.
                        float lateral = lane.m_LanePosition;
                        if (math.abs(lateral) < 0.30f)
                        {
                            bool left = lateral < 0 || (lateral == 0 && (lane.m_Flags & CreatureLaneFlags.Backward) != 0);
                            lane.m_LanePosition = left ? -0.30f : 0.30f;
                            lanes[i] = lane;
                        }
                    }
                    var walker = ids[i];
                    // Sample once per walker and edge, independent of simulation speed.
                    if (math.hash(new int3(walker.Index, walker.Version, edge.Index)) % 6 != 0 ||
                        !Benches.TryGetFirstValue(edge, out var spot, out var iterator)) continue;
                    var nav = navigation[i];
                    var human = humans[i];
                    var prefab = prefabs[i].m_Prefab;
                    if ((lane.m_Flags & ~(CreatureLaneFlags.Backward | CreatureLaneFlags.Hangaround |
                        CreatureLaneFlags.Checked | CreatureLaneFlags.ActivityDone)) != 0 ||
                        lane.m_QueueEntity != Entity.Null || nav.m_TargetActivity != 0 ||
                        (human.m_Flags & (HumanFlags.Run | HumanFlags.Emergency | HumanFlags.Dead |
                            HumanFlags.Carried | HumanFlags.Collapsed | HumanFlags.Waiting)) != 0 ||
                        (members.Length != 0 && members[i].m_Leader != Entity.Null) ||
                        (groups.Length != 0 && groups[i].Length > 0) ||
                        !Creatures.TryGetComponent(prefab, out var creature) ||
                        (creature.m_SupportedActivities.m_Mask & new ActivityMask(ActivityType.BenchSitting).m_Mask) == 0)
                        continue;

                    var position = transforms[i].m_Position;
                    float best = 2.5f * 2.5f;
                    var chosen = iterator;
                    BenchSpot seat = default;
                    do
                    {
                        if (spot.RecentlyUsedBy(walker, Frame))
                        {
                            if (spot.Visit(Frame, position, ref nav))
                            {
                                navigation[i] = nav;
                                Benches.SetValue(spot, iterator);
                            }
                            best = 0;
                            break;
                        }
                        if (spot.InUse(Frame)) continue;
                        var delta = position - spot.Position;
                        float distance = math.lengthsq(delta);
                        if (distance >= best || math.abs(delta.y) > 0.5f || math.dot(delta, spot.Facing) < 0.2f) continue;
                        chosen = iterator;
                        seat = spot;
                        best = distance;
                    } while (Benches.TryGetNextValue(out spot, ref iterator));
                    if (best == 0 || best >= 2.5f * 2.5f || nav.m_MaxSpeed < 0.1f || nav.m_LastActivity != 0) continue;

                    // Account for the character's own sit-down root motion.
                    var target = new Transform { m_Position = seat.Position, m_Rotation = quaternion.LookRotation(seat.Facing, math.up()) };
                    var cache = default(ObjectUtils.ActivityStartPositionCache);
                    var approach = ObjectUtils.GetActivityStartPosition(prefab, meshes.Length > 0 ? meshes[i] : default,
                        target, TransformState.Start, ActivityType.BenchSitting, seeds.Length > 0 ? seeds[i] : default,
                        AnimatedPropID.Any, CreatureUtils.GetConditions(human), ref SubGroups, ref Characters,
                        ref SubMeshes, ref Clips, ref Motions, ref cache);
                    seat.Claim(walker, Frame, approach);
                    seat.Visit(Frame, position, ref nav);
                    Benches.SetValue(seat, chosen);
                    navigation[i] = nav;
                }
            }
        }
    }
}
