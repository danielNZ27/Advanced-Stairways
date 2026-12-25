using Game;
using Game.Areas;
using Game.Common;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;
using Colossal.Mathematics;

namespace Automatic_Stairs
{
    // TerrainSystem consumes clip polygons only when its area mesh is rebuilt.
    // Supply them for that pass only, so they never become city areas or save data.
    internal struct StairClipTag : IComponentData { }

    public partial class StairClipSystem : GameSystemBase
    {
        private StairRenderSystem m_Render;
        private TerrainSystem m_Terrain;
        private EntityQuery m_Changed;
        private EntityArchetype m_Clip;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Render = World.GetOrCreateSystemManaged<StairRenderSystem>();
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_Changed = GetEntityQuery(new EntityQueryDesc {
                All = new[] { ComponentType.ReadOnly<Clip>() },
                Any = new[] { ComponentType.ReadOnly<Created>(), ComponentType.ReadOnly<Updated>(), ComponentType.ReadOnly<Deleted>() },
                None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>() }
            });
            m_Clip = EntityManager.CreateArchetype(typeof(StairClipTag), typeof(Clip), typeof(Area),
                typeof(Node), typeof(Triangle), typeof(Updated));
        }

        protected override void OnUpdate()
        {
            bool dirty = m_Render.ClipDirty;
            if (!dirty && m_Changed.IsEmptyIgnoreFilter) return;
            var terrain = m_Terrain.GetHeightData();
            if (!terrain.isCreated || terrain.resolution.x <= 2)
            {
                m_Render.ClipDirty = true;
                return;
            }
            bool any = false;
            foreach (var shape in m_Render.VisibleDecks())
            {
                var outline = shape.ClipOutline;
                if (shape.ClipHeights == null) shape.ClipHeights = new float[outline.Length / 2 - 1];
                // The game uses one maximum height per area. Keep hillside
                // cuts local so a high bank cannot mask the entire flight.
                for (int i = 0; i + 1 < outline.Length / 2; i++)
                {
                    int j = outline.Length - 1 - i;
                    float3 a = outline[i], b = outline[i+1], c = outline[j-1], d = outline[j];
                    int rows = math.max(1, (int)math.ceil(2 * math.max(math.distance(a,b),math.distance(d,c))));
                    int cols = math.max(1, (int)math.ceil(2 * math.max(math.distance(a,d),math.distance(b,c))));
                    float excess = float.NegativeInfinity;
                    for (int row = 0; row <= rows; row++)
                    {
                        float t = (float)row / rows;
                        var left = math.lerp(a,b,t);
                        var right = math.lerp(d,c,t);
                        for (int col = 0; col <= cols; col++)
                        {
                            var p = math.lerp(left,right,(float)col / cols);
                            excess = math.max(excess, TerrainUtils.SampleHeight(ref terrain, p) - p.y);
                        }
                    }
                    float height = JunctionProfile.ClipHeight(excess);
                    shape.ClipHeights[i] = height;
                    if (height < 0) continue;
                    any = true;
                    var id = EntityManager.CreateEntity(m_Clip);
                    var nodes = EntityManager.GetBuffer<Node>(id);
                    nodes.Add(new Node { m_Position = a });
                    nodes.Add(new Node { m_Position = b });
                    nodes.Add(new Node { m_Position = c });
                    nodes.Add(new Node { m_Position = d });
                    var triangles = EntityManager.GetBuffer<Triangle>(id);
                    var range = new Bounds1(0, height);
                    triangles.Add(new Triangle(0, 3, 1) { m_HeightRange = range });
                    triangles.Add(new Triangle(1, 3, 2) { m_HeightRange = range });
                }
            }
            // Invalidate the previous stencil when the final flight disappears.
            if (!any && dirty) EntityManager.CreateEntity(m_Clip);
            m_Render.ClipDirty = false;
        }
    }

    public partial class StairClipCleanup : GameSystemBase
    {
        private EntityQuery m_Query;
        private TerrainSystem m_Terrain;
        protected override void OnCreate()
        {
            base.OnCreate();
            m_Query = GetEntityQuery(ComponentType.ReadOnly<StairClipTag>());
            m_Terrain = World.GetOrCreateSystemManaged<TerrainSystem>();
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdate()
        {
            // Reading this property completes the game's asynchronous mesh job.
            try { _ = m_Terrain.areaClipMesh; }
            finally { EntityManager.DestroyEntity(m_Query); }
        }
    }
}
