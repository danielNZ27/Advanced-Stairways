using System.Collections.Generic;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    internal sealed partial class StairGeometry
    {
        // Frame, cedar, foliage, leaf tips and lamp diffuser.
        internal List<int>[] Decor;
        internal List<float3> Lamps;
        internal float Reserve;
        internal int Benches, Planters;
        internal List<BenchSpot> BenchSpots;
        internal bool HasMiddleRow;
        internal const float MiddleWidth = 6.5f;
        private static readonly float3 Up = new float3(0, 1, 0);

        // Give each row its own reproducible offsets. Limiting movement inside
        // each bay preserves the end margins and a minimum gap even when packed.
        private float Station(float run, int count, int index, int row, SpacingVariation variation, int seed, float minimum)
        {
            float pitch = run / count;
            float middle = pitch * (index + 0.5f);
            if (variation == SpacingVariation.Even) return middle;
            float freedom = math.max(0, pitch - minimum) * (variation == SpacingVariation.Natural ? 0.28f : 0.49f);
            uint key = math.hash(new int4((int)math.round(Origin.x), (int)math.round(Origin.z), row + seed * 8, index));
            var random = Unity.Mathematics.Random.CreateFromIndex(key);
            return middle + freedom * random.NextFloat(-1,1);
        }

        private void Decorate(Section[] rows, float run, int furniture, int lighting, FurnitureLayout layout,
                              DecorDensity furnitureDensity, DecorDensity lightDensity, bool pairedLights, DecorPattern pattern)
        {
            if (Steps != 0 || m_Width < 4 || run < 4) furniture = 0;
            if (m_Width < MiddleWidth && (layout == FurnitureLayout.Middle || layout == FurnitureLayout.All))
                layout = FurnitureLayout.Sides;
            if (run < 1) lighting = 0;
            if (furniture == 0 && lighting == 0) return;
            Decor = new List<int>[5];
            for (int k = 0; k < Decor.Length; k++) Decor[k] = new List<int>();
            Section At(float distance)
            {
                float u = math.saturate(distance / run) * (rows.Length - 1);
                int i = math.min((int)u, rows.Length - 2);
                return Section.Lerp(rows[i], rows[i+1], u-i);
            }

            // Keep the landings open. Skip tight bends where a straight bench
            // would cut across a rail or hang outside the slab.
            float spacing = furnitureDensity == DecorDensity.Sparse ? 14f :
                furnitureDensity == DecorDensity.Busy ? 4.5f : furnitureDensity == DecorDensity.Packed ? 2.8f : 8f;
            int bays = math.max(1, (int)math.floor(run / spacing));
            void FurnishRow(int side, int kind)
            {
                int placed = 0;
                for (int i = 0; i < bays; i++)
                {
                    bool alternate = layout == FurnitureLayout.Alternating;
                    if (alternate && i % 2 != side) continue;
                    float d = Station(run, bays, i, side, pattern.Furniture, pattern.FurnitureSeed, 2.3f);
                    var row = At(d);
                    var before = At(d-1);
                    var after = At(d+1);
                    if (math.distance(row.Left, (before.Left + after.Left)*0.5f) > 0.09f ||
                        math.distance(row.Right, (before.Right + after.Right)*0.5f) > 0.09f ||
                        math.distance(before.Left,after.Left) < 1.65f ||
                        math.distance(before.Right,after.Right) < 1.65f) continue;
                    var across = math.normalizesafe(row.Right - row.Left);
                    var along = math.cross(across, Up);
                    bool middle = side == 2;
                    int phase = alternate ? i : placed + (side == 1 ? 1 : 0);
                    bool seat = kind == 1 || (kind == 3 && phase % 2 == 0);
                    int facing = middle ? (kind == 3 ? placed / 2 : placed) % 2 : side;
                    var inward = facing == 0 ? across : -across;
                    var p = middle ? row.Center : (side == 0 ? row.Left : row.Right) + inward * 0.54f;
                    if (middle && seat && pattern.BackToBack)
                    {
                        Bench(p + across * 0.37f, along, across);
                        Bench(p - across * 0.37f, along, -across);
                    }
                    else if (seat) Bench(p, along, inward);
                    else Planter(p, along, inward);
                    if (middle) HasMiddleRow = true;
                    else Reserve = 1.05f;
                    placed++;
                }
            }
            if (furniture != 0)
            {
                if (layout != FurnitureLayout.Middle)
                {
                    FurnishRow(0, furniture);
                    FurnishRow(1, furniture);
                }
                if (layout == FurnitureLayout.Middle || layout == FurnitureLayout.All)
                    FurnishRow(2, layout == FurnitureLayout.All && pattern.Middle != 0 ? pattern.Middle : furniture);
            }
            if (lighting == 0) return;
            Lamps = new List<float3>();
            float scale = lightDensity == DecorDensity.Sparse ? 1.6f :
                lightDensity == DecorDensity.Busy ? 0.65f : lightDensity == DecorDensity.Packed ? 0.4f : 1f;
            int count = math.clamp((int)math.ceil(run / ((lighting == 3 ? 5f : 10f) * scale)), 1,
                lightDensity == DecorDensity.Standard ? 32 : lightDensity == DecorDensity.Sparse ? 20 : 80);
            for (int i = 0; i < count; i++)
            {
                var row = At(Station(run, count, i, 3, pattern.Lights, pattern.LightSeed, 1f));
                var inward = math.normalizesafe(row.Right - row.Left);
                if (pairedLights || i%2 == 0) Lamp(row.Left + inward * 0.045f, inward, lighting);
                if (pairedLights || i%2 != 0) Lamp(row.Right - inward * 0.045f, -inward, lighting);
            }
            Reserve = math.max(Reserve, 0.18f);
        }

        private void Bench(float3 p, float3 along, float3 inward)
        {
            Benches++;
            if (m_Distant)
            {
                var seat = p + Up*0.45f;
                var back = p + Up*0.71f - inward*0.24f;
                Beam(seat-along*0.9f,seat+along*0.9f,0.49f,Decor[1],0.07f);
                Beam(back-along*0.9f,back+along*0.9f,0.07f,Decor[1],0.38f);
                Beam(p,p+Up*0.42f,1.42f,Decor[0],0.28f,along);
                return;
            }
            if (BenchSpots == null) BenchSpots = new List<BenchSpot>();
            BenchSpots.Add(new BenchSpot { Position = Origin + p, Facing = inward });
            for (int k = 0; k < 5; k++)
            {
                var slat = p + Up*0.45f + inward*((k-2)*0.10f);
                Beam(slat-along*0.9f, slat+along*0.9f, 0.086f, Decor[1], 0.055f);
            }
            for (int k = 0; k < 3; k++)
            {
                var slat = p + Up*(0.61f+0.125f*k) - inward*(0.22f+0.019f*k);
                Beam(slat-along*0.9f, slat+along*0.9f, 0.05f, Decor[1], 0.104f);
            }
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var leg = p + along*(sign*0.69f);
                Beam(leg-Up*0.04f,leg+Up*0.39f,0.09f,Decor[0],0.32f,along);
                Beam(leg+Up*0.39f-inward*0.25f,leg+Up*0.39f+inward*0.25f,0.09f,Decor[0],0.07f);
                Beam(leg+Up*0.38f-inward*0.24f,leg+Up*0.89f-inward*0.32f,0.06f,Decor[0]);
            }
        }

        private void Planter(float3 p, float3 along, float3 inward)
        {
            Planters++;
            if (m_Distant)
            {
                Beam(p-Up*0.035f,p+Up*0.54f,1.6f,Decor[1],0.655f,along);
                Beam(p+Up*0.54f,p+Up*0.8f,1.42f,Decor[2],0.52f,along);
                Beam(p+Up*0.8f,p+Up*0.87f,1.24f,Decor[3],0.37f,along);
                return;
            }
            Beam(p-Up*0.035f,p+Up*0.54f,1.58f,Decor[0],0.63f,along);
            for (int k=0;k<4;k++)
            {
                var slat = p+Up*(0.13f+k*0.11f);
                Beam(slat-along*0.8f,slat+along*0.8f,0.655f,Decor[1],0.086f);
            }
            for (int k=0;k<7;k++)
            {
                var root = p+along*((k-3)*0.205f)+Up*0.51f;
                for (int j=-1;j<=1;j++)
                {
                    var leaf = root + inward*(j*0.21f) + along*(0.07f*math.sin(k*7+j)) +
                               Up*(0.30f+0.11f*math.sin(k*4+j*3)-0.08f*math.abs(j));
                    Beam(root,leaf,0.16f,Decor[2+(k+j+1)%2],0.13f,along);
                }
            }
        }

        private void Lamp(float3 foot, float3 inward, int kind)
        {
            float h = kind == 3 ? 1.20f : kind == 2 ? 2.8f : 3.45f;
            var top = foot + Up*h;
            Beam(foot-Up*0.11f,top,0.085f,Decor[0],0.085f,inward);
            if (m_Distant)
            {
                var source = kind == 1 ? top+inward*0.62f-Up*0.18f :
                    top + (Up*0.675f + inward*0.6f)*(kind == 2 ? 0.31f : 0.14f);
                if (kind == 1) Beam(top,top+inward*0.92f,0.22f,Decor[4],0.11f);
                else Beam(top,top+Up*(kind == 2 ? 0.46f : 0.22f),kind == 2 ? 0.32f : 0.15f,Decor[4]);
                Lamps.Add(source);
                return;
            }
            Beam(foot-Up*0.06f,foot+Up*0.22f,0.145f,Decor[0],0.145f,inward);
            if (kind == 1)
            {
                Beam(top,top+inward*0.92f,0.23f,Decor[0],0.10f);
                Beam(top+inward*0.34f-Up*0.065f,top+inward*0.89f-Up*0.065f,0.19f,Decor[4],0.04f);
                Lamps.Add(top+inward*0.62f-Up*0.18f);
                return;
            }
            float size = kind == 2 ? 0.31f : 0.14f;
            var cap = top + Up*size*1.35f;
            Beam(top-Up*0.07f,top,size*1.2f,Decor[0],size*1.2f,inward);
            Beam(top,cap,size,Decor[4],size,inward);
            Beam(cap,cap+Up*0.07f,size*1.3f,Decor[0],size*1.3f,inward);
            if (kind == 2)
            {
                var along = math.cross(inward,Up);
                for (int j=0;j<4;j++)
                {
                    var corner = (inward*(j%2*2-1)+along*(j/2*2-1))*size*0.5f;
                    Beam(top+corner,cap+corner,0.028f,Decor[0]);
                }
                Beam(cap+Up*0.07f,cap+Up*0.14f,0.23f,Decor[0],0.23f,inward);
            }
            Lamps.Add((top+cap)*0.5f+inward*(size*0.6f));
        }
    }
}
