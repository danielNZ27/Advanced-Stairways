using Colossal.Serialization.Entities;
using Colossal.Mathematics;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // A junction lane can join two independently edited flights. Only touch
    // the endpoint belonging to the flight being resized.
    public struct StairLaneShift : IComponentData, ISerializable
    {
        public float2 Start, End, AppliedStart, AppliedEnd;

        internal bool Fit(ref Bezier4x3 line, bool first, bool last, float2 start, float2 end)
        {
            if (!line.a.xz.Equals(AppliedStart)) Start = 0;
            if (!line.d.xz.Equals(AppliedEnd)) End = 0;
            var a = first ? start - Start : default;
            var b = last ? end - End : default;
            if (math.lengthsq(a) + math.lengthsq(b) < 1e-9f) return false;
            line.a.xz += a;
            line.b.xz += a;
            line.c.xz += b;
            line.d.xz += b;
            AppliedStart = line.a.xz;
            AppliedEnd = line.d.xz;
            if (first) Start = start;
            if (last) End = end;
            return true;
        }

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(Start); writer.Write(End); writer.Write(AppliedStart); writer.Write(AppliedEnd);
        }
        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out Start); reader.Read(out End); reader.Read(out AppliedStart); reader.Read(out AppliedEnd);
        }
    }
}
