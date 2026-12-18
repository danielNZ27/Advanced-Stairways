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
using UnityEngine.InputSystem;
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
            public float2 Lift;
            public StairStyle Style;
            public float[] Ground;
            public int Supports;
            public GameObject Object;
            public Mesh Mesh;
            public StairGeometry Shape;
            public int Appearance = -1;
        }

        private readonly Dictionary<Entity, Visual> m_Visuals = new Dictionary<Entity, Visual>();
        internal bool ClipDirty;
        internal IEnumerable<float3[]> VisibleDecks()
        {
            foreach (var v in m_Visuals.Values)
                if (v.Object != null && v.Object.activeSelf && v.Appearance != 2) yield return v.Shape.ClipOutline;
        }
        private readonly List<Entity> m_Removed = new List<Entity>();
        private readonly List<Entity> m_Recheck = new List<Entity>();
        private int m_Frame, m_ReportCount;
        private StairPrefabSystem m_Prefabs;
        private TerrainSystem m_Terrain;
        private EntityQuery m_Edges;
        private EntityQuery m_ToolEdges;
        private readonly HashSet<Entity> m_Demolition = new HashSet<Entity>();
        private Game.Rendering.OverlayRenderSystem m_Overlay;
        private Material[][] m_Materials;
        private Material[][] m_PreviewMaterials;
        private Material[] m_ErrorMaterials;
        private ToolSystem m_Tools;
        private ToolRaycastSystem m_Raycast;
        private Game.Rendering.CameraUpdateSystem m_Camera;
        private Entity m_Editing;
        private readonly StairPanel m_Panel = new StairPanel();
        private long m_Selection;
        private readonly Dictionary<int, Material> m_Finishes = new Dictionary<int, Material>();
        private readonly StairPillars m_Pillars = new StairPillars();
        private bool m_GameActive, m_Refresh, m_MaterialError, m_LoggedLane, m_GeometryError;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Prefabs = World.GetOrCreateSystemManaged<StairPrefabSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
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
            m_Panel.Edit(false, default);
            m_Panel.Update(false);
            m_Pillars.Clear(EntityManager);
            Clear();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            m_GameActive = (mode & GameMode.GameOrEditor) != 0;
            m_Refresh = true;
            m_LoggedLane = false;
            m_ReportCount = 0;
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
            DrawDemolition();
        }

        private void DrawDemolition()
        {
            var buffer = default(Game.Rendering.OverlayRenderSystem.Buffer);
            bool ready = false;
            foreach (var entity in m_Demolition)
            {
                if (!m_Visuals.TryGetValue(entity, out var visual) || !visual.Object.activeSelf) continue;
                if (!ready)
                {
                    buffer = m_Overlay.GetBuffer(out var writers);
                    writers.Complete();
                    ready = true;
                }
                var points = visual.Shape.ClipOutline;
                var color = new Color(1f, 0.47f, 0.06f, 1f);
                for (int i = 0; i < points.Length; i++)
                {
                    var offset = new float3(0, 0.12f, 0);
                    var line = new Colossal.Mathematics.Line3.Segment(points[i] + offset,
                        points[(i + 1) % points.Length] + offset);
                    buffer.DrawLine(color, line, 0.16f, true);
                }
            }
        }

        private Entity PickStair()
        {
            if (!m_Camera.TryGetViewer(out var viewer)) return Entity.Null;
            var line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera);
            var direction = math.normalizesafe(line.b - line.a);
            var ray = new Ray(line.a, direction);
            float nearest = math.distance(line.a, line.b);
            var terrain = m_Terrain.GetHeightData();
            if (terrain.isCreated && TerrainUtils.Raycast(ref terrain, line, false, out var t, out _, out _))
                nearest = t * nearest + 0.08f;
            if (m_Raycast.GetRaycastResult(out var hit) && !m_Visuals.ContainsKey(hit.m_Owner))
                nearest = math.min(nearest, math.distance(line.a, hit.m_Hit.m_HitPosition) + 0.04f);

            Entity picked = Entity.Null;
            foreach (var pair in m_Visuals)
            {
                var visual = pair.Value;
                if (visual.Appearance != 0 || visual.Object == null || !visual.Object.activeSelf) continue;
                var bounds = visual.Mesh.bounds;
                bounds.center += (Vector3)visual.Shape.Origin;
                if (bounds.IntersectRay(ray, out float distance) && distance < nearest &&
                    visual.Shape.Pick(line.a, direction, ref nearest)) picked = pair.Key;
            }
            return picked;
        }

        private int m_DragSide;
        private StairStyle m_DragStart;
        private Vector2 m_DragMouse, m_PixelsPerMetre;

        private void Grips(Visual visual)
        {
            var mouse = Mouse.current;
            if (mouse == null || !m_Camera.TryGetViewer(out var viewer)) return;
            var camera = viewer.camera;
            var shape = visual.Shape;
            var axis = math.normalizesafe(shape.RightGrip - shape.LeftGrip);
            float3 up = new float3(0, 0.6f, 0);
            var left = camera.WorldToScreenPoint(shape.LeftGrip + up - axis * 0.45f);
            var right = camera.WorldToScreenPoint(shape.RightGrip + up + axis * 0.45f);
            if (left.z <= 0 || right.z <= 0 || camera.pixelWidth == 0 || camera.pixelHeight == 0)
            {
                m_Panel.Position("");
                m_DragSide = m_Panel.Grip = 0;
                return;
            }
            var scale = 100f / camera.pixelWidth;
            var sy = 100f / camera.pixelHeight;
            m_Panel.Position(System.FormattableString.Invariant($"{left.x * scale:F3},{100-left.y * sy:F3},{right.x * scale:F3},{100-right.y * sy:F3}"));
            if (!mouse.leftButton.isPressed) { m_DragSide = m_Panel.Grip = 0; return; }
            var cursor = mouse.position.ReadValue();
            if (m_Panel.Grip == 1 || m_Panel.Grip == 2)
            {
                m_DragSide = m_Panel.Grip;
                m_Panel.Grip = 0;
                m_DragStart = m_Panel.Edited;
                m_DragMouse = cursor;
                m_PixelsPerMetre = (Vector2)(right - left) * ((m_DragSide == 1 ? -1 : 1) / (m_DragStart.Width + 0.9f));
            }
            if (m_DragSide == 0 || m_PixelsPerMetre.sqrMagnitude < 1) return;
            float metres = Vector2.Dot(cursor - m_DragMouse, m_PixelsPerMetre) / m_PixelsPerMetre.sqrMagnitude;
            var next = m_DragStart;
            int index = math.clamp(next.WidthIndex + (int)math.round(metres * 2), 0, 12);
            while (!next.Resize(index, m_DragSide) && index < next.WidthIndex) index++;
            m_Panel.Resize(next);
        }

        private void UpdateEditor(Entity prefab)
        {
            if (m_Tools.activeTool is DefaultToolSystem && m_Editing != Entity.Null &&
                m_Visuals.TryGetValue(m_Editing, out var active) && active.Appearance == 0)
                Grips(active);
            // UI callbacks only update the pending style. Commit on the game thread
            // while the original edge is still alive, even on the final Done click.
            if (m_Editing != Entity.Null && m_Visuals.TryGetValue(m_Editing, out var edited) &&
                edited.Appearance == 0 && (m_Panel.FixRequested || edited.Style.Key != m_Panel.Edited.Key) &&
                EntityManager.HasComponent<StairStyle>(m_Editing))
            {
                EntityManager.SetComponentData(m_Editing, m_Panel.Edited);
                if (m_Panel.FixRequested)
                {
                    m_Panel.FixRequested = false;
                    World.GetOrCreateSystemManaged<StairJunctionSystem>().Refit(m_Editing, prefab, false);
                    Remove(m_Editing);
                }
                UpdateEdge(m_Editing, prefab);
            }
            Entity target = m_Editing;
            var mouse = Mouse.current;
            if (!(m_Tools.activeTool is DefaultToolSystem) || m_Panel.CloseRequested ||
                Keyboard.current?.escapeKey.wasPressedThisFrame == true || mouse?.rightButton.wasPressedThisFrame == true)
                target = Entity.Null;
            else if (m_DragSide == 0 && mouse?.leftButton.wasPressedThisFrame == true && Game.Input.InputManager.instance.controlOverWorld &&
                     !Game.Input.InputManager.instance.mouseOverUI &&
                     (m_Raycast.raycastFlags & (Game.Common.RaycastFlags.UIDisable | Game.Common.RaycastFlags.DebugDisable)) == 0)
            {
                target = PickStair();
                if (target != Entity.Null) m_Tools.selected = Entity.Null;
            }
            if (target != Entity.Null && (!m_Visuals.TryGetValue(target, out var found) ||
                found.Appearance != 0 || found.Object == null || !found.Object.activeSelf)) target = Entity.Null;
            if (target != m_Editing)
            {
                m_DragSide = 0;
                m_Editing = target;
                m_Panel.Edit(target != Entity.Null, target == Entity.Null ? default : m_Visuals[target].Style);
                if (target != Entity.Null) Mod.log.Info($"Editing placed stair {target}.");
            }
            m_Panel.Update(m_Editing != Entity.Null ||
                (m_Tools.activeTool is NetToolSystem && m_Tools.activePrefab?.name == Mod.AssetName));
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

        private StairGeometry.Join Seam(Entity self, Entity vertex, EdgeNodeGeometry node, bool preview, StairStyle style)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(vertex)) return default;

            // A permanent edge can be Hidden while the tool displays a replacement.
            // It still owns its side of the joint until the edit is committed.
            int neighbors = 0;
            bool through = false;
            Entity neighbor = Entity.Null;
            var other = default(EdgeNodeGeometry);
            foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(vertex, true))
            {
                Entity edge = link.m_Edge;
                if (edge == self || !EntityManager.HasComponent<Edge>(edge) ||
                    EntityManager.HasComponent<Deleted>(edge)) continue;
                bool temp = EntityManager.HasComponent<Temp>(edge);
                if (!JunctionProfile.IncludeNeighbor(preview, temp, EntityManager.HasComponent<Hidden>(edge),
                      temp && (EntityManager.GetComponentData<Temp>(edge).m_Flags & TempFlags.Delete) != 0)) continue;
                var ends = EntityManager.GetComponentData<Edge>(edge);
                neighbors++;
                neighbor = edge;
                if (ends.m_Start == vertex && EntityManager.HasComponent<StartNodeGeometry>(edge))
                    other = EntityManager.GetComponentData<StartNodeGeometry>(edge).m_Geometry;
                else if (ends.m_End == vertex && EntityManager.HasComponent<EndNodeGeometry>(edge))
                    other = EntityManager.GetComponentData<EndNodeGeometry>(edge).m_Geometry;
                else through = true;
            }

            if (neighbors == 1 && !through && EntityManager.HasComponent<PrefabRef>(neighbor) &&
                EntityManager.GetComponentData<PrefabRef>(neighbor).m_Prefab == m_Prefabs.StairEntity &&
                EntityManager.HasComponent<Curve>(neighbor) && EntityManager.HasComponent<Node>(vertex))
            {
                var point = EntityManager.GetComponentData<Node>(vertex).m_Position.xz;
                var adjacent = EntityManager.HasComponent<Temp>(neighbor) ? StyleFor(neighbor, true) :
                    EntityManager.HasComponent<StairStyle>(neighbor) ? EntityManager.GetComponentData<StairStyle>(neighbor) : default;
                var selfAxis = IntoEdge(self, vertex);
                var otherAxis = IntoEdge(neighbor, vertex);
                float shiftA = EntityManager.GetComponentData<Edge>(self).m_Start == vertex ? style.Shift : -style.Shift;
                float shiftB = EntityManager.GetComponentData<Edge>(neighbor).m_Start == vertex ? adjacent.Shift : -adjacent.Shift;
                var bisector = math.normalizesafe(selfAxis - otherAxis);
                point += new float2(bisector.y, -bisector.x) * ((shiftA - shiftB) * 0.5f);
                return StairGeometry.SharedJoin(point, selfAxis, otherAxis, math.min(style.Width, adjacent.Width));
            }

            // Use the actual rendered path lip on a simple permanent join. For
            // intersections each branch has a different lip, so use our own.
            if (!preview && neighbors == 1 && !through && ValidLip(other))
                node = other;
            if (neighbors == 0) return default;
            if (!preview && neighbors >= 2 && !EntityManager.HasComponent<Hidden>(self) &&
                TryOpening(self, vertex, style, out var opening)) return opening;
            if (!ValidLip(node))
            {
                if (!style.Repair || !EntityManager.HasComponent<Node>(vertex)) return default;
                var p = EntityManager.GetComponentData<Node>(vertex).m_Position.xz;
                var axis = IntoEdge(self, vertex);
                var side = new float2(axis.y, -axis.x) * math.min(1.5f, style.Width / 2);
                return new StairGeometry.Join(p - side, p + side, false, repair: true);
            }
            float2? center = neighbors > 1 && !through ? node.m_Middle.d.xz : (float2?)null;
            return new StairGeometry.Join(node.m_Left.m_Left.d.xz, node.m_Right.m_Right.d.xz,
                                          neighbors == 1 && !through, center, repair: style.Repair);
        }

        private float2 IntoEdge(Entity edge, Entity vertex)
        {
            var curve = EntityManager.GetComponentData<Curve>(edge).m_Bezier;
            bool start = EntityManager.GetComponentData<Edge>(edge).m_Start == vertex;
            return start ? math.normalizesafe(curve.b.xz - curve.a.xz, math.normalizesafe(curve.d.xz - curve.a.xz))
                         : math.normalizesafe(curve.c.xz - curve.d.xz, math.normalizesafe(curve.a.xz - curve.d.xz));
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

        private static bool ValidLip(EdgeNodeGeometry node)
        {
            float2 a = node.m_Left.m_Left.d.xz;
            float2 b = node.m_Right.m_Right.d.xz;
            return node.m_Left.m_Length.x >= 0 && node.m_Right.m_Length.y >= 0 &&
                   math.all(math.isfinite(a)) && math.all(math.isfinite(b)) && math.distancesq(a, b) > 0.01f;
        }
        private StairStyle StyleFor(Entity entity, bool preview)
        {
            if (preview)
            {
                var original = EntityManager.GetComponentData<Temp>(entity).m_Original;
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

        private static float Footing(ref TerrainHeightData terrain, float3 seat)
        {
            return terrain.isCreated ? TerrainUtils.SampleHeight(ref terrain, seat) : seat.y;
        }

        private static bool SameFootings(ref TerrainHeightData terrain, Visual old)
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
            int supports = (OwnsSeat(entity, ends.m_Start, prefab, preview) ? 1 : 0) |
                           (OwnsSeat(entity, ends.m_End, prefab, preview) ? 2 : 0);
            float width = style.Width;
            var start = Seam(entity, ends.m_Start, EntityManager.GetComponentData<StartNodeGeometry>(entity).m_Geometry, preview, style);
            var end = Seam(entity, ends.m_End, EntityManager.GetComponentData<EndNodeGeometry>(entity).m_Geometry, preview, style);
            var data = EntityManager.GetComponentData<NetGeometryData>(prefab);
            if (!preview) UpdateWalkingWidth(entity, style);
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
                    old.Style.Key == style.Key && old.Supports == supports &&
                    SameFootings(ref terrain, old)) return;
                Remove(entity);
            }

            bool supported = style.Support != SupportType.None;
            var shape = StairGeometry.Build(route, width, surface, start, end, lift, style.Rail,
                supported ? style.SupportSpacing : 0, style.Shift);
            if (shape == null)
            {
                if (!m_GeometryError && !EntityManager.HasComponent<Temp>(entity))
                {
                    Mod.log.Error($"Cannot render stair edge {entity}: its geometry is invalid or exceeds {StairGeometry.MaximumSteps} steps.");
                    m_GeometryError = true;
                }
                return;
            }

            int metalEnd = shape.Metal.Count, pierEnd = shape.Piers.Count, woodEnd = shape.Wood.Count;
            var ground = supported ? new float[shape.Seats.Length] : System.Array.Empty<float>();
            for (int i = 0; i < ground.Length; i++)
            {
                ground[i] = Footing(ref terrain, shape.Seats[i]);
                // Only the two end seats can be shared by adjoining stairs.
                if (i >= 2 || (supports & (1 << i)) != 0) shape.AddSupport(i, ground[i], style.Support);
            }
            var mesh = new Mesh { name = "Stairs" };
            if (shape.Vertices.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
            var vertices = new Vector3[shape.Vertices.Count];
            for (int i = 0; i < vertices.Length; i++) vertices[i] = shape.Vertices[i];
            mesh.vertices = vertices;
            mesh.subMeshCount = 8;
            mesh.SetTriangles(shape.Concrete, 0);
            mesh.SetTriangles(shape.Trim, 1);
            mesh.SetTriangles(shape.Metal, 0, metalEnd, 2);
            mesh.SetTriangles(shape.Piers, 0, pierEnd, 3);
            mesh.SetTriangles(shape.Wood, 0, woodEnd, 4);
            mesh.SetTriangles(shape.Metal, metalEnd, shape.Metal.Count - metalEnd, 5);
            mesh.SetTriangles(shape.Piers, pierEnd, shape.Piers.Count - pierEnd, 6);
            mesh.SetTriangles(shape.Wood, woodEnd, shape.Wood.Count - woodEnd, 7);
            mesh.RecalculateNormals();
            StairTextures.Map(mesh, shape, math.normalizesafe(route.d.xz - route.a.xz, new float2(0, 1)));
            mesh.RecalculateBounds();
            mesh.UploadMeshData(true);

            var obj = new GameObject("Pedestrian stairs");
            obj.transform.position = shape.Origin;
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            obj.AddComponent<MeshRenderer>();
            var visual = new Visual { Route = route, StartJoin = start, EndJoin = end,
                                      Style = style, Supports = supports, Ground = ground, Shape = shape,
                                      Width = width, Surface = surface, Lift = lift, Object = obj, Mesh = mesh };
            UpdateAppearance(entity, visual);
            m_Visuals.Add(entity, visual);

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

        private void UpdateWalkingWidth(Entity edge, StairStyle style)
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
            foreach (var lane in m_WalkLanes)
            {
                if (style.Shift != 0 || EntityManager.HasComponent<StairLaneShift>(lane))
                {
                    var delta = EntityManager.GetComponentData<EdgeLane>(lane).m_EdgeDelta;
                    ShiftLane(lane, true, true, SideAt(delta.x), SideAt(delta.y));
                    align = true;
                }
                var prefab = EntityManager.GetComponentData<PrefabRef>(lane).m_Prefab;
                if (!EntityManager.HasComponent<NetLaneData>(prefab)) continue;
                float original = EntityManager.GetComponentData<NetLaneData>(prefab).m_Width;
                float offset = style.WidthIndex == 2 ? 0 : style.WalkWidth(original) - original;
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
            if (align)
            {
                var ends = EntityManager.GetComponentData<Edge>(edge);
                ShiftApproach(edge, ends.m_Start, SideAt(0));
                ShiftApproach(edge, ends.m_End, SideAt(1));
            }
        }

        private void UpdateAppearance(Entity entity, Visual visual)
        {
            if (visual.Object == null) return;
            bool preview = EntityManager.HasComponent<Temp>(entity);
            bool visible = !EntityManager.HasComponent<Hidden>(entity) || m_Demolition.Contains(entity);
            if (preview)
            {
                var flags = EntityManager.GetComponentData<Temp>(entity).m_Flags;
                visible &= (flags & (TempFlags.Delete | TempFlags.Hidden)) == 0;
            }
            if (visual.Object.activeSelf != visible) { visual.Object.SetActive(visible); ClipDirty = true; }
            int appearance = !preview ? 0 : EntityManager.HasComponent<Game.Tools.Error>(entity) ? 2 : 1;
            if (visual.Appearance == appearance) return;
            ClipDirty = true;
            var style = visual.Style;
            var baseSet = appearance == 0 ? m_Materials[(int)style.Finish] :
                appearance == 1 ? m_PreviewMaterials[(int)style.Finish] : m_ErrorMaterials;
            var set = new[] { baseSet[0], baseSet[1], baseSet[2], baseSet[3], baseSet[4], baseSet[2], baseSet[3], baseSet[4] };
            if (appearance != 2)
            {
                set[0] = Finish(style.DeckMap, baseSet[0]);
                if (style.DeckMap < 8 && appearance == 0) set[1] = m_Materials[style.DeckMap][1];
                for (int i = 2; i <= 4; i++)
                {
                    set[i] = Finish(style.RailMap, set[i]);
                    set[i + 3] = Finish(style.SupportMap, set[i + 3]);
                }
            }
            visual.Object.GetComponent<MeshRenderer>().sharedMaterials = set;
            visual.Appearance = appearance;
        }

        private Material Finish(int index, Material fallback)
        {
            if (index < 0 || Mod.TextureFolder == null) return fallback;
            if (m_Finishes.TryGetValue(index, out var existing)) return existing ?? fallback;
            Texture2D texture = null;
            try
            {
                var bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(Mod.TextureFolder, index + ".png"));
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!ImageConversion.LoadImage(texture, bytes, true)) throw new System.IO.InvalidDataException("Bad finish PNG");
                texture.wrapMode = TextureWrapMode.Repeat;
                texture.filterMode = FilterMode.Trilinear;
                texture.anisoLevel = 4;
                var material = CreateMaterial(fallback.shader, Color.white);
                material.SetTexture("_BaseColorMap", texture);
                int family = index / 8;
                if (family == 13 || family == 15 || index == 7) material.SetFloat("_Metallic", 0.62f);
                if (family == 5 || family == 8 || family == 13 || family == 16 || index == 6)
                    material.SetFloat("_Smoothness", 0.52f);
                m_Finishes[index] = material;
                return material;
            }
            catch (System.Exception ex)
            {
                if (texture != null) Object.Destroy(texture);
                m_Finishes[index] = null;
                Mod.log.Warn($"Finish {index} unavailable: {ex.Message}");
                return fallback;
            }
        }

        private bool EnsureMaterials()
        {
            if (m_Materials != null) return true;
            var shader = Shader.Find("HDRP/Lit");
            if (shader == null || !shader.isSupported)
            {
                if (!m_MaterialError)
                    Mod.log.Error("The HDRP/Lit shader is unavailable. Stairs will retain the pedestrian path surface.");
                m_MaterialError = true;
                return false;
            }
            m_MaterialError = false;
            var colors = new[] { new Color(0.58f, 0.58f, 0.56f), new Color(0.46f, 0.51f, 0.57f), new Color(0.68f, 0.42f, 0.22f),
                new Color(0.66f, 0.27f, 0.17f), new Color(0.25f, 0.3f, 0.36f), new Color(0.85f, 0.46f, 0.25f),
                new Color(0.87f, 0.85f, 0.8f), new Color(0.52f, 0.57f, 0.6f) };
            var trims = new[] { new Color(0.78f, 0.76f, 0.69f), new Color(0.63f, 0.67f, 0.70f), new Color(0.78f, 0.54f, 0.32f),
                new Color(0.78f, 0.48f, 0.33f), new Color(0.46f, 0.52f, 0.57f), new Color(0.91f, 0.69f, 0.43f),
                new Color(0.63f, 0.55f, 0.37f), new Color(0.94f, 0.66f, 0.15f) };
            var metal = CreateMaterial(shader, new Color(0.24f, 0.27f, 0.29f));
            var pier = CreateMaterial(shader, new Color(0.48f, 0.49f, 0.48f));
            var wood = CreateMaterial(shader, new Color(0.5f, 0.29f, 0.13f));
            m_Materials = new Material[colors.Length][];
            m_PreviewMaterials = new Material[colors.Length][];
            var preview = CreateMaterial(shader, new Color(0.25f, 0.72f, 0.9f));
            for (int i = 0; i < colors.Length; i++)
            {
                var deck = CreateMaterial(shader, colors[i]);
                var texture = StairTextures.Create((FinishType)i);
                deck.SetTexture("_BaseColorMap", texture);
                if (i == (int)FinishType.Timber) wood.SetTexture("_BaseColorMap", texture);
                if (i == (int)FinishType.Marble) deck.SetFloat("_Smoothness", 0.54f);
                if (i == (int)FinishType.CheckerPlate)
                {
                    deck.SetFloat("_Metallic", 0.57f);
                    deck.SetFloat("_Smoothness", 0.41f);
                }
                m_Materials[i] = new[] { deck, CreateMaterial(shader, trims[i]), metal, pier, wood };
                var sample = CreateMaterial(shader, Color.Lerp(colors[i], new Color(0.25f, 0.72f, 0.9f), 0.55f));
                sample.SetTexture("_BaseColorMap", texture);
                m_PreviewMaterials[i] = new[] { sample, preview, preview, preview, preview };
            }
            var error = CreateMaterial(shader, new Color(0.9f, 0.22f, 0.18f));
            m_ErrorMaterials = new[] { error, error, error, error, error };
            return true;
        }

        private static Material CreateMaterial(Shader shader, Color color)
        {
            var material = new Material(shader) { name = "Stair concrete" };
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.18f);
            return material;
        }

        private void Remove(Entity entity)
        {
            ClipDirty = true;
            var visual = m_Visuals[entity];
            if (visual.Object != null)
            {
                visual.Object.SetActive(false);
                Object.Destroy(visual.Object);
            }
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
            foreach (var material in m_Finishes.Values)
            {
                if (material == null) continue;
                Object.Destroy(material.GetTexture("_BaseColorMap"));
                Object.Destroy(material);
            }
            Clear();
            if (m_Materials != null)
            {
                foreach (var set in m_Materials)
                {
                    Object.Destroy(set[0].GetTexture("_BaseColorMap"));
                    Object.Destroy(set[0]);
                    Object.Destroy(set[1]);
                }
                Object.Destroy(m_Materials[0][2]);
                Object.Destroy(m_Materials[0][3]);
                Object.Destroy(m_Materials[0][4]);
                foreach (var set in m_PreviewMaterials) Object.Destroy(set[0]);
                Object.Destroy(m_PreviewMaterials[0][1]);
                Object.Destroy(m_ErrorMaterials[0]);
            }
            base.OnDestroy();
        }
    }
}



