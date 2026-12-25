using System.Collections.Generic;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem : GameSystemBase
    {
        private sealed class Visual
        {
            public Colossal.Mathematics.Bezier4x3 Route;
            public StairGeometry.Join StartJoin;
            public StairGeometry.Join EndJoin;
            public float Width, Surface;
            public bool Grounded;
            public float2 Lift;
            public StairStyle Style;
            public float[] Ground;
            public int Supports;
            public GameObject Object;
            public Mesh Mesh;
            public UnityEngine.Bounds PickBounds;
            public Mesh FarMesh;
            public MeshRenderer FarRenderer;
            public StairGeometry Shape;
            public int Appearance = -1;
        }

        private readonly Dictionary<Entity, Visual> m_Visuals = new Dictionary<Entity, Visual>();
        internal bool ClipDirty;
        internal IEnumerable<StairGeometry> VisibleDecks()
        {
            foreach (var v in m_Visuals.Values)
                if (v.Object != null && v.Object.activeSelf && v.Appearance != 2) yield return v.Shape;
        }
        private readonly List<Entity> m_Removed = new List<Entity>();
        private readonly List<Entity> m_Recheck = new List<Entity>();
        private int m_Frame, m_ReportCount, m_LastShapeReport;
        private StairPrefabSystem m_Prefabs;
        private PathFurnitureSystem m_Furniture;
        private TerrainSystem m_Terrain;
        private Game.Net.SearchSystem m_NetSearch;
        private EntityQuery m_Edges;
        private EntityQuery m_ToolEdges;
        private readonly HashSet<Entity> m_Demolition = new HashSet<Entity>();
        private Game.Rendering.OverlayRenderSystem m_Overlay;
        private ToolSystem m_Tools;
        private ToolRaycastSystem m_Raycast;
        private Game.Rendering.CameraUpdateSystem m_Camera;
        private readonly StairPillars m_Pillars = new StairPillars();
        private bool m_GameActive, m_Refresh, m_MaterialError, m_LoggedLane, m_GeometryError;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
            m_Furniture = World.GetOrCreateSystemManaged<PathFurnitureSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_NetSearch = World.GetOrCreateSystemManaged<Game.Net.SearchSystem>();
            m_Tools = World.GetOrCreateSystemManaged<ToolSystem>();
            m_Overlay = World.GetOrCreateSystemManaged<Game.Rendering.OverlayRenderSystem>();
            m_ToolEdges = GetEntityQuery(ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Edge>(),
                ComponentType.Exclude<Deleted>());
            m_Raycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            m_Camera = World.GetOrCreateSystemManaged<Game.Rendering.CameraUpdateSystem>();
            m_Edges = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<Edge>(),
                    ComponentType.ReadOnly<StartNodeGeometry>(), ComponentType.ReadOnly<EndNodeGeometry>(),
                    ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Road>() }
            });
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            m_GameActive = false;
            m_Editing = Entity.Null;
            m_ConnectedSelection.Clear();
            m_OriginalDesigns.Clear();
            m_Panel.Edit(false, default);
            m_Panel.Update(false);
            m_Pillars.Clear(EntityManager);
            Clear();
            DisposeLights();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            m_GameActive = (mode & GameMode.GameOrEditor) != 0;
            if (m_GameActive) LoadSelectionActions();
            m_Refresh = true;
            m_LoggedLane = false;
            m_ReportCount = 0;
            m_LastShapeReport = m_Frame - 60;
            m_GeometryError = false;
        }

        protected override void OnUpdate()
        {
            if (!m_GameActive || !EnsureMaterials()) return;
            bool styleChanged = m_Selection != m_Panel.Selection.Key;
            m_Selection = m_Panel.Selection.Key;
            Entity prefab = m_Prefabs.StairEntity;
            if (prefab == Entity.Null || !EntityManager.HasComponent<NetGeometryData>(prefab)) return;

            m_Frame++;
            // The tool hides the source edge and marks its temporary copy for
            // deletion. Keep the exact placed mesh, including its custom width.
            m_Demolition.Clear();
            if (m_Tools.activeTool is BulldozeToolSystem)
            {
                using var pending = m_ToolEdges.ToComponentDataArray<Temp>(Allocator.Temp);
                foreach (var temp in pending)
                    if ((temp.m_Flags & TempFlags.Delete) != 0 && temp.m_Original != Entity.Null)
                        m_Demolition.Add(temp.m_Original);
            }
            m_Recheck.Clear();
            // Destruction and upgrades can move an edge out of our query entirely.
            foreach (var pair in m_Visuals)
            {
                var entity = pair.Key;
                if (!EntityManager.HasComponent<Curve>(entity) || EntityManager.HasComponent<Deleted>(entity) ||
                    !EntityManager.HasComponent<Edge>(entity) ||
                    EntityManager.HasComponent<Road>(entity) || !EntityManager.HasComponent<StartNodeGeometry>(entity) ||
                    !EntityManager.HasComponent<EndNodeGeometry>(entity) || !EntityManager.HasComponent<PrefabRef>(entity) ||
                    EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab != prefab)
                {
                    m_Removed.Add(entity);
                    continue;
                }
                var visual = pair.Value;
                int previous = visual.Appearance;
                bool visible = visual.Object != null && visual.Object.activeSelf;
                UpdateAppearance(entity, visual);
                // A placement can replace only a neighbouring path or its
                // ConnectedEdge buffer, without touching the stair chunk.
                if (visual.Object != null && visual.Object.activeSelf &&
                    ((visual.Appearance == 0 && (previous != 0 || !visible || ((m_Frame + entity.Index) & 15) == 0)) ||
                     (visual.Appearance != 0 && styleChanged)))
                    m_Recheck.Add(entity);
            }
            foreach (var entity in m_Removed) Remove(entity);
            m_Removed.Clear();

            foreach (var entity in m_Recheck) UpdateEdge(entity, prefab);

            // A query supports at most two changed component types, so scan the
            // edge and junction changes separately after the initial city scan.
            m_Edges.ResetFilter();
            if (!m_Refresh)
            {
                m_Edges.SetChangedVersionFilter(ComponentType.ReadOnly<Curve>());
                m_Edges.AddChangedVersionFilter(ComponentType.ReadOnly<PrefabRef>());
            }
            UpdateEdges(prefab);
            if (!m_Refresh)
            {
                m_Edges.SetChangedVersionFilter(ComponentType.ReadOnly<StartNodeGeometry>());
                m_Edges.AddChangedVersionFilter(ComponentType.ReadOnly<EndNodeGeometry>());
                UpdateEdges(prefab);
            }
            m_Refresh = false;
            UpdateEditor(prefab);
            m_Pillars.Begin();
            foreach (var pair in m_Visuals)
            {
                if (pair.Value.Object == null || !pair.Value.Object.activeSelf) continue;
                var edge = EntityManager.GetComponentData<Edge>(pair.Key);
                m_Pillars.Include(pair.Key);
                m_Pillars.Include(edge.m_Start);
                m_Pillars.Include(edge.m_End);
            }
            m_Pillars.Sync(EntityManager);
            UpdateLights();
            DrawDemolition();
        }

        private void UpdateEdges(Entity prefab)
        {
            using (var entities = m_Edges.ToEntityArray(Allocator.Temp))
            {
                foreach (var entity in entities)
                {
                    if (EntityManager.GetComponentData<PrefabRef>(entity).m_Prefab == prefab)
                        UpdateEdge(entity, prefab);
                }
            }
        }

        // The tool assigns artificial edge elevation even to slight grades.
        // Compare the original path anchors and route to the terrain instead.
        private bool OnGround(Colossal.Mathematics.Bezier4x3 route)
        {
            var terrain = m_Terrain.GetHeightData();
            if (!terrain.isCreated || terrain.resolution.x <= 2) return false;
            if (!StairGeometry.NearGround(route.a.y - TerrainUtils.SampleHeight(ref terrain, route.a), true) ||
                !StairGeometry.NearGround(route.d.y - TerrainUtils.SampleHeight(ref terrain, route.d), true)) return false;
            int samples = math.clamp((int)math.ceil(Colossal.Mathematics.MathUtils.Length(route.xz) / 5f), 2, 32);
            for (int i = 1; i < samples; i++)
            {
                float t = (float)i / samples;
                var point = Colossal.Mathematics.MathUtils.Position(route, t);
                point.y = math.lerp(route.a.y, route.d.y, t);
                if (!StairGeometry.NearGround(point.y - TerrainUtils.SampleHeight(ref terrain, point), false)) return false;
            }
            return true;
        }

        private void ReportRejectedShape(Entity entity, Visual visual)
        {
            if (m_Frame - m_LastShapeReport < 60 || !EntityManager.HasComponent<EdgeGeometry>(entity) ||
                !EntityManager.HasComponent<Composition>(entity)) return;
            var body = EntityManager.GetComponentData<EdgeGeometry>(entity);
            var start = EntityManager.GetComponentData<StartNodeGeometry>(entity).m_Geometry;
            var end = EntityManager.GetComponentData<EndNodeGeometry>(entity).m_Geometry;
            var composition = EntityManager.GetComponentData<Composition>(entity);
            bool Fixed(Entity id) => EntityManager.HasComponent<NetCompositionData>(id) &&
                (EntityManager.GetComponentData<NetCompositionData>(id).m_Flags.m_General &
                    CompositionFlags.General.FixedNodeSize) != 0;
            bool Fold(EdgeNodeGeometry node) => JunctionProfile.Folded(node.m_Left) || JunctionProfile.Folded(node.m_Right);
            bool folded = JunctionProfile.Folded(body.m_Start) || JunctionProfile.Folded(body.m_End);
            m_LastShapeReport = m_Frame;
            Mod.log.Info($"Rejected path preview {entity} {visual.Route.a} to {visual.Route.d}. " +
                $"Folded start/body/end {Fold(start)}/{folded}/{Fold(end)}. " +
                $"Fixed ends {Fixed(composition.m_StartNode)}/{Fixed(composition.m_EndNode)}.");
        }

        private static float FootClearance(ref TerrainHeightData terrain, float3 point, float width, float surface)
        {
            if (!terrain.isCreated || terrain.resolution.x <= 2) return 0;
            float ground = TerrainUtils.SampleHeight(ref terrain, point);
            if (ground < point.y - 1f) return 0;
            // A world-aligned footprint gives adjoining flights exactly the same
            // clearance at a shared node regardless of drawing direction.
            for (int x = -2; x <= 2; x++)
            for (int z = -2; z <= 2; z++)
            {
                if (x * x + z * z > 5) continue;
                float3 sample = point + new float3(x, 0, z) * (width * 0.25f);
                ground = math.max(ground, TerrainUtils.SampleHeight(ref terrain, sample));
            }
            return StairGeometry.GroundLift(point.y + surface, ground);
        }

        private static float LandingClearance(ref TerrainHeightData terrain, float3 p, float2 inward,
            float width, float surface, StairGeometry.Join join)
        {
            if (!join.Repair || math.distance(join.A, p.xz) > 12 || math.distance(join.B, p.xz) > 12) return 0;
            var side = new float2(inward.y, -inward.x) * (width * 0.5f);
            var a = join.A;
            var b = join.B;
            if (math.dot(b-a, side) < 0) (a,b) = (b,a);
            float ground = p.y - 1;
            var sample = p;
            for (int i = 0; i <= 10; i++)
            for (int j = 0; j <= 4; j++)
            {
                float f = i / 10f;
                sample.xz = math.lerp(math.lerp(a,b,f), p.xz + inward * 1.5f + side * (2*f-1), j / 4f);
                ground = math.max(ground, TerrainUtils.SampleHeight(ref terrain, sample));
            }
            return math.clamp(ground + 0.015f - p.y - surface, 0, 0.19f);
        }

        // Split edges have no original of their own. The new junction node
        // references the old bridge, and the other end identifies which half.
        private Entity SplitSource(Entity split, Entity far, bool firstHalf)
        {
            if (!EntityManager.HasComponent<Temp>(split)) return Entity.Null;
            var node = EntityManager.GetComponentData<Temp>(split);
            if ((node.m_Flags & TempFlags.Replace) == 0 || !EntityManager.HasComponent<Edge>(node.m_Original) ||
                !EntityManager.HasComponent<StairStyle>(node.m_Original)) return Entity.Null;
            var source = EntityManager.GetComponentData<Edge>(node.m_Original);
            var expected = firstHalf ? source.m_Start : source.m_End;
            if (far == expected || (EntityManager.HasComponent<Temp>(far) &&
                EntityManager.GetComponentData<Temp>(far).m_Original == expected)) return node.m_Original;
            return Entity.Null;
        }

        private StairStyle StyleFor(Entity entity, bool preview)
        {
            if (preview)
            {
                var temp = EntityManager.GetComponentData<Temp>(entity);
                var original = temp.m_Original;
                if (original == Entity.Null && (temp.m_Flags & (TempFlags.Essential | TempFlags.Create)) == TempFlags.Essential)
                {
                    var ends = EntityManager.GetComponentData<Edge>(entity);
                    original = SplitSource(ends.m_End, ends.m_Start, true);
                    if (original == Entity.Null) original = SplitSource(ends.m_Start, ends.m_End, false);
                }
                return EntityManager.HasComponent<StairStyle>(original) ?
                    EntityManager.GetComponentData<StairStyle>(original) : m_Panel.Selection;
            }
            if (EntityManager.HasComponent<StairStyle>(entity))
                return EntityManager.GetComponentData<StairStyle>(entity);
            var style = m_Refresh ? default : m_Panel.Selection;
            if (m_Visuals.TryGetValue(entity, out var old)) style = old.Style;
            EntityManager.AddComponentData(entity, style);
            return style;
        }

        private bool OwnsSeat(Entity entity, Entity node, Entity prefab, bool preview)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return true;
            foreach (var item in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                var other = item.m_Edge;
                if (other == entity || !EntityManager.HasComponent<PrefabRef>(other) ||
                    EntityManager.HasComponent<Deleted>(other) || EntityManager.HasComponent<Hidden>(other) ||
                    EntityManager.GetComponentData<PrefabRef>(other).m_Prefab != prefab) continue;
                bool temp = EntityManager.HasComponent<Temp>(other);
                if (temp && (EntityManager.GetComponentData<Temp>(other).m_Flags & (TempFlags.Delete | TempFlags.Hidden)) != 0) continue;
                if (temp == preview ? other.Index < entity.Index : preview) return false;
            }
            return true;
        }

        private struct RoadCheck : Colossal.Collections.INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public EntityManager Manager;
            public float3 Seat;
            public float Ground;
            public bool Blocked;

            public bool Intersect(QuadTreeBoundsXZ bounds) =>
                !Blocked && math.all(bounds.m_Bounds.min.xz <= Seat.xz + JunctionProfile.FootRadius) &&
                math.all(bounds.m_Bounds.max.xz >= Seat.xz - JunctionProfile.FootRadius);

            public void Iterate(QuadTreeBoundsXZ bounds, Entity entity)
            {
                if (!Intersect(bounds) || !Manager.HasComponent<Road>(entity) ||
                    !Manager.HasComponent<Curve>(entity) || !Manager.HasComponent<Composition>(entity) ||
                    Manager.HasComponent<Deleted>(entity) || Manager.HasComponent<Temp>(entity)) return;
                Entity composition = Manager.GetComponentData<Composition>(entity).m_Edge;
                if (!Manager.HasComponent<NetCompositionData>(composition)) return;
                float width = Manager.GetComponentData<NetCompositionData>(composition).m_Width;
                Blocked = JunctionProfile.BlocksFooting(Manager.GetComponentData<Curve>(entity).m_Bezier,
                    width, Seat, Ground);
            }
        }

        private float Footing(ref TerrainHeightData terrain, float3 seat)
        {
            if (!terrain.isCreated) return seat.y;
            float ground = TerrainUtils.SampleHeight(ref terrain, seat);
            if (seat.y - ground < 0.5f) return ground;
            var tree = m_NetSearch.GetNetSearchTree(true, out var dependencies);
            dependencies.Complete();
            var check = new RoadCheck { Manager = EntityManager, Seat = seat, Ground = ground };
            tree.Iterate(ref check);
            // A zero-height seat emits no support in either level of detail.
            return check.Blocked ? seat.y : ground;
        }

        private bool SameFootings(ref TerrainHeightData terrain, Visual old)
        {
            for (int i = 0; i < old.Ground.Length; i++)
                if (math.abs(old.Ground[i] - Footing(ref terrain, old.Shape.Seats[i])) >= 0.04f) return false;
            return true;
        }

        private void UpdateEdge(Entity entity, Entity prefab)
        {
            var route = EntityManager.GetComponentData<Curve>(entity).m_Bezier;
            var ends = EntityManager.GetComponentData<Edge>(entity);
            bool preview = EntityManager.HasComponent<Temp>(entity);
            var style = StyleFor(entity, preview);
            bool grounded = OnGround(route);
            int supports = (OwnsSeat(entity, ends.m_Start, prefab, preview) ? 1 : 0) |
                           (OwnsSeat(entity, ends.m_End, prefab, preview) ? 2 : 0);
            float width = style.Width;
            var start = Seam(entity, ends.m_Start, EntityManager.GetComponentData<StartNodeGeometry>(entity).m_Geometry, preview, style);
            var end = Seam(entity, ends.m_End, EntityManager.GetComponentData<EndNodeGeometry>(entity).m_Geometry, preview, style);
            var data = EntityManager.GetComponentData<NetGeometryData>(prefab);
            float surface = data.m_DefaultSurfaceHeight.max;
            var terrain = m_Terrain.GetHeightData();
            var left = route.a;
            var right = route.d;
            var axisA = IntoEdge(entity, ends.m_Start);
            var axisB = IntoEdge(entity, ends.m_End);
            left.xz += new float2(axisA.y,-axisA.x) * style.Shift;
            right.xz -= new float2(axisB.y,-axisB.x) * style.Shift;
            float2 lift = new float2(FootClearance(ref terrain, left, width, surface),
                                     FootClearance(ref terrain, right, width, surface));
            if (style.Repair && terrain.isCreated)
            {
                lift.x = math.max(lift.x, LandingClearance(ref terrain, left, axisA, width, surface, start));
                lift.y = math.max(lift.y, LandingClearance(ref terrain, right, axisB, width, surface, end));
            }
            if (m_Visuals.TryGetValue(entity, out var old))
            {
                if (old.Route.Equals(route) && old.StartJoin.Equals(start) && old.EndJoin.Equals(end) &&
                    old.Width == width && old.Surface == surface && old.Lift.Equals(lift) &&
                    old.Style.Key == style.Key && old.Supports == supports && old.Grounded == grounded &&
                    SameFootings(ref terrain, old))
                {
                    if (!preview) UpdateWalkingWidth(entity, style, old.Shape.Reserve, surface, lift);
                    return;
                }
            }

            bool supported = style.Support != SupportType.None;
            StairGeometry BuildDeck(bool distant) => StairGeometry.Build(route, width, surface, start, end, lift,
                style.Rail, supported ? style.SupportSpacing : 0, style.Shift, style.Furniture, style.Lighting,
                distant, style.Mode, style.Layout, style.FurnitureDensity, style.LightDensity, style.PairedLights,
                style.Pattern, grounded);
            var shape = BuildDeck(false);
            // Replacement meshes reuse the same lanes. Their saved corrections
            // let the next fit recover the original curve without removing components.
            if (old != null) Remove(entity, resetHeights: shape == null);
            if (shape == null)
            {
                if (!m_GeometryError && !EntityManager.HasComponent<Temp>(entity))
                {
                    Mod.log.Error($"Cannot render stair edge {entity}: its geometry is invalid or exceeds {StairGeometry.MaximumSteps} steps.");
                    m_GeometryError = true;
                }
                return;
            }

            if (!preview) UpdateWalkingWidth(entity, style, shape.Reserve, surface, lift);
            var far = preview ? null : BuildDeck(true);
            var axis = math.normalizesafe(route.d.xz - route.a.xz, new float2(0, 1));
            var ground = supported ? new float[shape.Seats.Length] : System.Array.Empty<float>();
            for (int i = 0; i < ground.Length; i++) ground[i] = Footing(ref terrain, shape.Seats[i]);
            Mesh Bake(StairGeometry part)
            {
                int metalEnd = part.Metal.Count, pierEnd = part.Piers.Count, woodEnd = part.Wood.Count;
                for (int i = 0; i < ground.Length; i++)
                    if (i >= 2 || (supports & (1 << i)) != 0) part.AddSupport(i, ground[i], style.Support);
                return MakeMesh(part, axis, metalEnd, pierEnd, woodEnd);
            }
            var mesh = Bake(shape);
            var obj = new GameObject("Pedestrian stairs");
            obj.transform.position = shape.Origin;
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var nearRenderer = obj.AddComponent<MeshRenderer>();
            var visual = new Visual { Route = route, StartJoin = start, EndJoin = end,
                                      Style = style, Supports = supports, Ground = ground, Shape = shape, Grounded = grounded,
                                      Width = width, Surface = surface, Lift = lift, Object = obj, Mesh = mesh };
            visual.PickBounds = mesh.bounds;
            visual.PickBounds.center += (Vector3)shape.Origin;
            if (far != null)
            {
                visual.FarMesh = Bake(far);
                var child = new GameObject("Distant stairs");
                child.transform.SetParent(obj.transform, false);
                child.AddComponent<MeshFilter>().sharedMesh = visual.FarMesh;
                visual.FarRenderer = child.AddComponent<MeshRenderer>();
                var lod = obj.AddComponent<LODGroup>();
                lod.SetLODs(new[] { new LOD(0.16f, new Renderer[]{ nearRenderer }),
                                      new LOD(0f, new Renderer[]{ visual.FarRenderer }) });
                lod.RecalculateBounds();
            }
            UpdateAppearance(entity, visual);
            m_Visuals.Add(entity, visual);
            if (!preview) m_Furniture.Register(entity, shape);
            if (!preview && m_ReportCount < 30)
            {
                m_ReportCount++;
                Mod.log.Info($"Placed {entity} ({shape.Steps} treads) {route.a} to {route.d}. Lift {lift}. Start {start.A}/{start.B} center={start.Center}, end {end.A}/{end.B} center={end.Center}.");
            }
            if (!preview && !m_LoggedLane && EntityManager.HasBuffer<Game.Net.SubLane>(entity))
            {
                foreach (var lane in EntityManager.GetBuffer<Game.Net.SubLane>(entity, true))
                {
                    if (!EntityManager.HasComponent<Game.Net.PedestrianLane>(lane.m_SubLane)) continue;
                    Mod.log.Info($"Built {shape.Steps} treads on {entity}. Native pedestrian lane {lane.m_SubLane}, methods {lane.m_PathMethods}, surface {surface} m.");
                    m_LoggedLane = true;
                    break;
                }
            }
        }

        private static Mesh MakeMesh(StairGeometry shape, float2 axis, int metalEnd, int pierEnd, int woodEnd)
        {
            var mesh = new Mesh { name = "Stairs" };
            if (shape.Vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            var vertices = new Vector3[shape.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = shape.Vertices[i];
            mesh.vertices = vertices;
            mesh.subMeshCount = 8 + (shape.Decor?.Length ?? 0) + (shape.LandingTop == null ? 0 : 1);
            mesh.SetTriangles(shape.Concrete, 0);
            mesh.SetTriangles(shape.Trim, 1);
            mesh.SetTriangles(shape.Metal, 0, metalEnd, 2);
            mesh.SetTriangles(shape.Piers, 0, pierEnd, 3);
            mesh.SetTriangles(shape.Wood, 0, woodEnd, 4);
            mesh.SetTriangles(shape.Metal, metalEnd, shape.Metal.Count - metalEnd, 5);
            mesh.SetTriangles(shape.Piers, pierEnd, shape.Piers.Count - pierEnd, 6);
            mesh.SetTriangles(shape.Wood, woodEnd, shape.Wood.Count - woodEnd, 7);
            if (shape.Decor != null)
                for (int i = 0; i < shape.Decor.Length; i++) mesh.SetTriangles(shape.Decor[i], 8 + i);
            if (shape.LandingTop != null) mesh.SetTriangles(shape.LandingTop, mesh.subMeshCount-1);
            mesh.RecalculateNormals();
            StairTextures.Map(mesh, shape, axis);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            return mesh;
        }

        private void Remove(Entity entity, bool resetHeights = true)
        {
            ClipDirty = true;
            if (resetHeights) ResetWalkingHeights(entity);
            var visual = m_Visuals[entity];
            if (visual.Appearance == 0 && (visual.Shape.HasMiddleRow || visual.Shape.BenchSpots != null))
                m_Furniture.Unregister(entity);
            if (visual.Object != null)
            {
                visual.Object.SetActive(false);
                Object.Destroy(visual.Object);
            }
            if (visual.FarMesh != null) Object.Destroy(visual.FarMesh);
            Object.Destroy(visual.Mesh);
            m_Visuals.Remove(entity);
        }

        private void Clear()
        {
            foreach (var entity in new List<Entity>(m_Visuals.Keys)) Remove(entity);
            m_Removed.Clear();
        }

        protected override void OnDestroy()
        {
            m_Panel.Dispose();
            Clear();
            DisposeMaterials();
            DisposeLights();
            base.OnDestroy();
        }
    }
}
