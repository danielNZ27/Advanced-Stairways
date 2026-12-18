using Colossal.Serialization.Entities;
using Unity.Entities;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    public struct StairData : IComponentData, ISerializable
    {
        public float3 Start;
        public float3 End;
        public float Width;
        public float MaximumTread;
        public float MaximumRiser;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(Start);
            writer.Write(End);
            writer.Write(Width);
            writer.Write(MaximumTread);
            writer.Write(MaximumRiser);
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out Start);
            reader.Read(out End);
            reader.Read(out Width);
            reader.Read(out MaximumTread);
            reader.Read(out MaximumRiser);
        }
    }
}
