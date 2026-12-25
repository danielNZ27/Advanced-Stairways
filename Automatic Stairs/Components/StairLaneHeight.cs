using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    public struct StairLaneHeight : IComponentData, ISerializable
    {
        public float4 Correction;
        public float4 AppliedY;

        internal static float4 BuildTarget(Bezier4x3 route, float2 edgeDelta, float surface, float2 lift)
        {
            float rise = route.d.y - route.a.y;
            float t0 = math.saturate(edgeDelta.x);
            float t1 = math.saturate(math.lerp(edgeDelta.x, edgeDelta.y, 1f / 3f));
            float t2 = math.saturate(math.lerp(edgeDelta.x, edgeDelta.y, 2f / 3f));
            float t3 = math.saturate(edgeDelta.y);
            float Height(float t) => route.a.y + surface + StairGeometry.Clearance + rise * t + math.lerp(lift.x, lift.y, t);
            return new float4(Height(t0), Height(t1), Height(t2), Height(t3));
        }

        internal bool Fit(ref Bezier4x3 curve, float4 targetY, bool hasPrevious)
        {
            float4 currentY = new float4(curve.a.y, curve.b.y, curve.c.y, curve.d.y);
            float4 baseY = RestoreBase(currentY, hasPrevious);
            float4 nextY = math.max(baseY, targetY);
            Correction = nextY - baseY;
            AppliedY = nextY;
            SetY(ref curve, nextY);
            return !math.all(math.abs(nextY - currentY) < 0.000001f);
        }

        internal bool FitEndpoints(ref Bezier4x3 curve, bool first, bool last, float startY, float endY, bool hasPrevious)
        {
            float4 currentY = new float4(curve.a.y, curve.b.y, curve.c.y, curve.d.y);
            if (!hasPrevious)
            {
                Correction = default;
                AppliedY = currentY;
            }

            var nextY = currentY;
            if (!first)
            {
                if (math.abs(currentY.x - AppliedY.x) >= 0.0001f) Correction.x = 0;
                if (math.abs(currentY.y - AppliedY.y) >= 0.0001f) Correction.y = 0;
            }
            if (!last)
            {
                if (math.abs(currentY.z - AppliedY.z) >= 0.0001f) Correction.z = 0;
                if (math.abs(currentY.w - AppliedY.w) >= 0.0001f) Correction.w = 0;
            }
            if (first)
            {
                float baseA = math.abs(currentY.x - AppliedY.x) < 0.0001f ? currentY.x - Correction.x : currentY.x;
                float baseB = math.abs(currentY.y - AppliedY.y) < 0.0001f ? currentY.y - Correction.y : currentY.y;
                float alignedY = math.max(baseA, startY);
                float delta = alignedY - baseA;
                nextY.x = alignedY;
                nextY.y = baseB + delta;
                Correction.x = nextY.x - baseA;
                Correction.y = nextY.y - baseB;
            }
            if (last)
            {
                float baseC = math.abs(currentY.z - AppliedY.z) < 0.0001f ? currentY.z - Correction.z : currentY.z;
                float baseD = math.abs(currentY.w - AppliedY.w) < 0.0001f ? currentY.w - Correction.w : currentY.w;
                float alignedY = math.max(baseD, endY);
                float delta = alignedY - baseD;
                nextY.z = baseC + delta;
                nextY.w = alignedY;
                Correction.z = nextY.z - baseC;
                Correction.w = nextY.w - baseD;
            }

            AppliedY = nextY;
            SetY(ref curve, nextY);
            return !math.all(math.abs(nextY - currentY) < 0.000001f);
        }

        internal bool Restore(ref Bezier4x3 curve)
        {
            float4 currentY = new float4(curve.a.y, curve.b.y, curve.c.y, curve.d.y);
            var nextY = currentY;
            for (int i = 0; i < 4; i++)
            {
                if (math.abs(currentY[i] - AppliedY[i]) < 0.0001f)
                    nextY[i] -= Correction[i];
            }
            SetY(ref curve, nextY);
            return !math.all(math.abs(nextY - currentY) < 0.000001f);
        }

        internal bool RestoreEndpoints(ref Bezier4x3 curve, bool first, bool last)
        {
            float4 currentY = new float4(curve.a.y, curve.b.y, curve.c.y, curve.d.y);
            var nextY = currentY;
            if (first)
            {
                if (math.abs(currentY.x - AppliedY.x) < 0.0001f) nextY.x -= Correction.x;
                if (math.abs(currentY.y - AppliedY.y) < 0.0001f) nextY.y -= Correction.y;
                Correction.x = Correction.y = 0;
                AppliedY.x = nextY.x;
                AppliedY.y = nextY.y;
            }
            if (last)
            {
                if (math.abs(currentY.z - AppliedY.z) < 0.0001f) nextY.z -= Correction.z;
                if (math.abs(currentY.w - AppliedY.w) < 0.0001f) nextY.w -= Correction.w;
                Correction.z = Correction.w = 0;
                AppliedY.z = nextY.z;
                AppliedY.w = nextY.w;
            }
            SetY(ref curve, nextY);
            return !math.all(math.abs(nextY - currentY) < 0.000001f);
        }

        private float4 RestoreBase(float4 currentY, bool hasPrevious)
        {
            if (hasPrevious)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (math.abs(currentY[i] - AppliedY[i]) < 0.0001f)
                        currentY[i] -= Correction[i];
                }
            }
            return currentY;
        }

        private static void SetY(ref Bezier4x3 curve, float4 y)
        {
            curve.a.y = y.x;
            curve.b.y = y.y;
            curve.c.y = y.z;
            curve.d.y = y.w;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(Correction);
            writer.Write(AppliedY);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out Correction);
            reader.Read(out AppliedY);
        }
    }
}
