using System.Collections.Generic;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Automatic_Stairs
{
    public partial class StairRenderSystem
    {
        private Entity m_Editing;
        // The clicked section remains the reference for the controls.
        private readonly HashSet<Entity> m_ConnectedSelection = new HashSet<Entity>();
        private readonly Plane[] m_SelectionPlanes = new Plane[6];
        // One snapshot per modified section for the lifetime of this edit session.
        private readonly Dictionary<Entity, StairStyle> m_OriginalDesigns = new Dictionary<Entity, StairStyle>();
        private readonly StairPanel m_Panel = new StairPanel();
        private (int, int, int) m_Selection;

        // DefaultToolSystem switches actions when it acquires a vanilla
        // target. Observe its active bindings without enabling or rebinding any.
        private readonly List<Game.Input.ProxyAction> m_SelectActions = new List<Game.Input.ProxyAction>();
        private readonly List<Game.Input.ProxyAction> m_CancelActions = new List<Game.Input.ProxyAction>();

        private void LoadSelectionActions()
        {
            m_SelectActions.Clear();
            m_CancelActions.Clear();
            var collection = Resources.Load<Game.Input.UIInputActionCollection>("Input/Tool Input Actions");
            if (collection == null || collection.m_InputActions == null)
            {
                Mod.log.Warn("Tool input actions unavailable. Using mouse selection for stairs.");
                return;
            }
            foreach (var binding in collection.m_InputActions)
            {
                if (binding == null) continue;
                List<Game.Input.ProxyAction> actions;
                switch (binding.aliasName)
                {
                    case "Default Tool":
                    case "Mouse Apply": actions = m_SelectActions; break;
                    case "Mouse Cancel": actions = m_CancelActions; break;
                    default: continue;
                }
                if (binding.actionParts == null) continue;
                foreach (var part in binding.actionParts)
                    if (part != null && part.m_Action != null && part.TryGetProxyAction(out var action) &&
                        action != null && !actions.Contains(action)) actions.Add(action);
            }
            Mod.log.Info($"Stair editor found {m_SelectActions.Count} select and {m_CancelActions.Count} cancel actions.");
        }

        private static bool Pressed(List<Game.Input.ProxyAction> actions, bool fallback)
        {
            foreach (var action in actions)
                if (action.enabled && action.WasPressedThisFrame()) return true;
            return actions.Count == 0 && fallback;
        }

        private static void Outline(Game.Rendering.OverlayRenderSystem.Buffer buffer, Visual visual, Color color)
        {
            var points = visual.Shape.ClipOutline;
            var offset = new float3(0, 0.12f, 0);
            for (int i = 0; i < points.Length; i++)
            {
                var line = new Colossal.Mathematics.Line3.Segment(points[i] + offset,
                    points[(i + 1) % points.Length] + offset);
                buffer.DrawLine(color, line, 0.16f, true);
            }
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
                Outline(buffer, visual, new Color(1f, 0.47f, 0.06f, 1f));
            }
        }

        private Entity PickStair()
        {
            if (!m_Camera.TryGetViewer(out var viewer)) return Entity.Null;
            var line = ToolRaycastSystem.CalculateRaycastLine(viewer.camera);
            var direction = math.normalizesafe(line.b - line.a);
            var ray = new Ray(line.a, direction);
            float nearest = math.distance(line.a, line.b);
            Entity picked = Entity.Null;
            foreach (var pair in m_Visuals)
            {
                var visual = pair.Value;
                if (visual.Appearance != 0 || !visual.PickBounds.IntersectRay(ray, out float distance) ||
                    distance >= nearest || visual.Object == null || !visual.Object.activeSelf) continue;
                if (visual.Shape.Pick(line.a, direction, ref nearest)) picked = pair.Key;
            }
            if (picked == Entity.Null) return picked;
            // Buildings, vehicles and other native targets in front still win.
            // Terrain is tested separately because its raw height ignores cuts.
            if (m_Raycast.GetRaycastResult(out var hit) && !m_Visuals.ContainsKey(hit.m_Owner) &&
                !EntityManager.HasComponent<Game.Common.Terrain>(hit.m_Owner) &&
                math.distance(line.a, hit.m_Hit.m_HitPosition) + 0.04f < nearest) return Entity.Null;
            var terrain = m_Terrain.GetHeightData();
            if (terrain.isCreated && TerrainUtils.Raycast(ref terrain, line, false, out var t, out _, out _) &&
                m_Visuals[picked].Shape.TerrainBlocksPick(line.a, math.lerp(line.a,line.b,t), nearest)) return Entity.Null;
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
            if (m_Tools.activeTool is DefaultToolSystem && m_Editing != Entity.Null && m_ConnectedSelection.Count == 0 &&
                m_Visuals.TryGetValue(m_Editing, out var active) && active.Appearance == 0)
                Grips(active);
            // UI callbacks only update the pending style. Commit on the game thread
            // while the original edge is still alive, even on the final Done click.
            if (m_Editing != Entity.Null && m_Visuals.TryGetValue(m_Editing, out var edited) &&
                edited.Appearance == 0 && edited.Style.Key != m_Panel.Edited.Key &&
                EntityManager.HasComponent<StairStyle>(m_Editing))
            {
                bool refreshNeighbors = edited.Style.Width != m_Panel.Edited.Width || edited.Style.Shift != m_Panel.Edited.Shift ||
                    edited.Style.DeckMap != m_Panel.Edited.DeckMap || edited.Style.Mode != m_Panel.Edited.Mode ||
                    edited.Style.Rail != m_Panel.Edited.Rail;
                EntityManager.SetComponentData(m_Editing, m_Panel.Edited);
                UpdateEdge(m_Editing, prefab);
                if (refreshNeighbors)
                {
                    // Refresh both ends this frame instead of leaving stale
                    // landing geometry visible during the periodic recheck.
                    var ends = EntityManager.GetComponentData<Edge>(m_Editing);
                    m_Recheck.Clear();
                    CollectAdjacent(ends.m_Start);
                    CollectAdjacent(ends.m_End);
                    foreach (var neighbor in m_Recheck) UpdateEdge(neighbor, prefab);
                }
            }
            if (m_Panel.RevertConnectedDesignRequested)
            {
                m_Panel.RevertConnectedDesignRequested = false;
                RevertConnectedDesigns(prefab);
            }
            if (m_Panel.ConnectedEdits.Count > 0)
            {
                ChangeDesigns(m_ConnectedSelection, prefab, false);
                m_Panel.ConnectedEdits.Clear();
            }
            if (m_Panel.ToggleConnectedRequested)
            {
                m_Panel.ToggleConnectedRequested = false;
                m_DragSide = 0;
                if (m_ConnectedSelection.Count == 0)
                {
                    FindConnectedPaths(m_Editing, prefab, m_ConnectedSelection);
                    m_Panel.ConnectedSelection(1 + m_ConnectedSelection.Count);
                }
                else
                {
                    m_ConnectedSelection.Clear();
                    m_Panel.ConnectedSelection(0);
                }
            }
            if (m_Panel.ApplyConnectedDesignRequested)
            {
                m_Panel.ApplyConnectedDesignRequested = false;
                var connected = new HashSet<Entity>();
                FindConnectedPaths(m_Editing, prefab, connected);
                m_Panel.ConnectedDesignApplied(ChangeDesigns(connected, prefab, true));
            }
            Entity target = m_Editing;
            Entity hovered = Entity.Null;
            var mouse = Mouse.current;
            if (!(m_Tools.activeTool is DefaultToolSystem) || m_Panel.CloseRequested ||
                Keyboard.current?.escapeKey.wasPressedThisFrame == true || Pressed(m_CancelActions, mouse?.rightButton.wasPressedThisFrame == true))
                target = Entity.Null;
            else if (m_DragSide == 0 && Game.Input.InputManager.instance.controlOverWorld &&
                     (m_Raycast.raycastFlags & (Game.Common.RaycastFlags.UIDisable | Game.Common.RaycastFlags.DebugDisable)) == 0)
            {
                hovered = PickStair();
                if (Pressed(m_SelectActions, mouse?.leftButton.wasPressedThisFrame == true))
                {
                    target = hovered;
                    if (target != Entity.Null) m_Tools.selected = Entity.Null;
                }
            }
            if (target != Entity.Null && (!m_Visuals.TryGetValue(target, out var found) ||
                found.Appearance != 0 || found.Object == null || !found.Object.activeSelf)) target = Entity.Null;
            if (hovered != Entity.Null || target != Entity.Null)
            {
                var buffer = m_Overlay.GetBuffer(out var writers);
                writers.Complete();
                if (hovered != Entity.Null && hovered != target)
                    Outline(buffer, m_Visuals[hovered], new Color(0.12f, 0.83f, 1f, 1f));
                if (target != Entity.Null)
                    Outline(buffer, m_Visuals[target], new Color(1f, 1f, 1f, 1f));
                if (target == m_Editing && m_ConnectedSelection.Count > 0 && m_Camera.TryGetViewer(out var viewer))
                {
                    GeometryUtility.CalculateFrustumPlanes(viewer.camera, m_SelectionPlanes);
                    foreach (var edge in m_ConnectedSelection)
                        if (edge != hovered && m_Visuals.TryGetValue(edge, out var part) && part.Appearance == 0 &&
                            part.Object != null && part.Object.activeSelf &&
                            GeometryUtility.TestPlanesAABB(m_SelectionPlanes, part.PickBounds))
                            Outline(buffer, part, Color.white);
                }
            }
            if (target != m_Editing)
            {
                m_DragSide = 0;
                m_ConnectedSelection.Clear();
                m_OriginalDesigns.Clear();
                m_Editing = target;
                var selected = target == Entity.Null ? null : m_Visuals[target];
                float rise = selected == null ? 0 : selected.Route.d.y - selected.Route.a.y;
                float length = selected == null ? 0 : Colossal.Mathematics.MathUtils.Length(selected.Route.xz);
                bool grounded = selected != null && selected.Grounded;
                m_Panel.Edit(selected != null, selected?.Style ?? default,
                    selected != null && rise == 0, StairGeometry.IsLevel(rise, length, grounded: grounded),
                    StairGeometry.CanFurnish(rise, length, grounded));
                if (target != Entity.Null) Mod.log.Info($"Editing placed stair {target}.");
            }
            m_Panel.Update(m_Editing != Entity.Null ||
                (m_Tools.activeTool is NetToolSystem && m_Tools.activePrefab?.name == Mod.AssetName));
        }

        private void CollectAdjacent(Entity node)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return;
            foreach (var item in EntityManager.GetBuffer<ConnectedEdge>(node,true))
                if (item.m_Edge != m_Editing && m_Visuals.TryGetValue(item.m_Edge,out var v) &&
                    v.Appearance == 0 && !m_Recheck.Contains(item.m_Edge)) m_Recheck.Add(item.m_Edge);
        }

        private void QueueConnectedPaths(Entity node, HashSet<Entity> visited, List<Entity> pending)
        {
            if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return;
            foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                var edge = link.m_Edge;
                if (!EntityManager.HasComponent<Edge>(edge) || EntityManager.HasComponent<Deleted>(edge) ||
                    EntityManager.HasComponent<Hidden>(edge) || EntityManager.HasComponent<Temp>(edge) ||
                    !EntityManager.HasComponent<PrefabRef>(edge)) continue;
                var pathPrefab = EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab;
                if (!EntityManager.HasComponent<PathwayData>(pathPrefab) ||
                    !EntityManager.HasComponent<PlaceableNetData>(pathPrefab)) continue;
                if (visited.Add(edge)) pending.Add(edge);
            }
        }

        private bool CanEditDesign(Entity edge, Entity prefab) =>
            m_Visuals.TryGetValue(edge, out var visual) && visual.Appearance == 0 &&
            EntityManager.HasComponent<StairStyle>(edge) && EntityManager.HasComponent<PrefabRef>(edge) &&
            EntityManager.GetComponentData<PrefabRef>(edge).m_Prefab == prefab &&
            !EntityManager.HasComponent<Deleted>(edge) && !EntityManager.HasComponent<Temp>(edge) &&
            !EntityManager.HasComponent<Hidden>(edge);

        private void RefreshDesigns(HashSet<Entity> changed, Entity prefab)
        {
            // Shared posts and landing finishes depend on the final styles on both sides.
            // Resolve them only after all writes, including the unmodified neighbours.
            var refresh = new HashSet<Entity>(changed);
            foreach (var edge in changed)
            {
                var ends = EntityManager.GetComponentData<Edge>(edge);
                IncludeNeighbors(ends.m_Start);
                IncludeNeighbors(ends.m_End);
            }
            foreach (var edge in refresh) UpdateEdge(edge, prefab);

            void IncludeNeighbors(Entity node)
            {
                if (!EntityManager.HasBuffer<ConnectedEdge>(node)) return;
                foreach (var link in EntityManager.GetBuffer<ConnectedEdge>(node, true))
                    if (CanEditDesign(link.m_Edge, prefab)) refresh.Add(link.m_Edge);
            }
        }

        private void RevertConnectedDesigns(Entity prefab)
        {
            if (m_OriginalDesigns.Count == 0) return;
            var changed = new HashSet<Entity>();
            foreach (var original in m_OriginalDesigns)
            {
                if (!CanEditDesign(original.Key, prefab)) continue;
                var current = EntityManager.GetComponentData<StairStyle>(original.Key);
                var restored = original.Value;
                if (restored.Key == current.Key) continue;
                EntityManager.SetComponentData(original.Key, restored);
                changed.Add(original.Key);
            }
            m_OriginalDesigns.Clear();
            RefreshDesigns(changed, prefab);
        }

        private void FindConnectedPaths(Entity start, Entity prefab, HashSet<Entity> result)
        {
            if (!CanEditDesign(start, prefab)) return;

            var pending = new List<Entity> { start };
            var visited = new HashSet<Entity> { start };
            for (int cursor = 0; cursor < pending.Count; cursor++)
            {
                var edge = pending[cursor];
                if (edge != start && CanEditDesign(edge, prefab)) result.Add(edge);
                var ends = EntityManager.GetComponentData<Edge>(edge);
                QueueConnectedPaths(ends.m_Start, visited, pending);
                QueueConnectedPaths(ends.m_End, visited, pending);
            }
        }

        private int ChangeDesigns(HashSet<Entity> targets, Entity prefab, bool wholeDesign)
        {
            var changed = new HashSet<Entity>();
            foreach (var edge in targets)
            {
                if (!CanEditDesign(edge, prefab)) continue;
                var style = EntityManager.GetComponentData<StairStyle>(edge);
                var next = style;
                if (wholeDesign) next = style.WithDesignFrom(m_Panel.Edited);
                else
                {
                    var route = m_Visuals[edge].Route;
                    foreach (var edit in m_Panel.ConnectedEdits)
                    {
                        if (edit.Group == 14) next = next.WithDesignFrom(m_Panel.Edited);
                        else next.ApplyEdit(edit.Group, edit.Option, edit.Seed, route.a.y == route.d.y);
                    }
                }
                if (next.Key == style.Key) continue;
                if (!m_OriginalDesigns.ContainsKey(edge)) m_OriginalDesigns.Add(edge, style);
                EntityManager.SetComponentData(edge, next);
                changed.Add(edge);
            }
            RefreshDesigns(changed, prefab);
            return changed.Count;
        }
    }
}
