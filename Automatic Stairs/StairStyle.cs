using Colossal.Serialization.Entities;
using Unity.Entities;

namespace Automatic_Stairs
{
    public enum RailType { Twin, Picket, Cable, None, Cross, Slats, Rustic, Parapet }
    public enum FinishType { Concrete, Stone, Timber, Brick, Slate, Terracotta, Marble, CheckerPlate }
    public enum SupportType { Pier, Steel, None, Round, Fork, Trestle }

    // Stored on each placed edge. Zero is also the style for pre-existing stairs.
    public struct StairStyle : IComponentData, ISerializable
    {
        public int Value;
        public int Finishes;
        public long Key => ((long)Finishes << 32) | (uint)Value;
        public int DeckMap => (Finishes & 255) == 0 ? (int)Finish : (Finishes & 255) - 1;
        public int RailMap => ((Finishes >> 8) & 255) - 1;
        public int SupportMap => ((Finishes >> 16) & 255) - 1;
        // Original saves use bits 0..5. Add a high bit for each field in bits 6..8.
        private int Get(int group) => ((Value >> (group * 2)) & 3) | (((Value >> (6 + group)) & 1) << 2);
        public RailType Rail => (RailType)Get(0);
        public FinishType Finish => (FinishType)Get(1);
        public SupportType Support => (SupportType)Get(2);
        // Half-metre increments. Encode the original 3 m deck as zero.
        public int WidthIndex => ((Value >> 9) & 15) ^ 2;
        public float Width => 2f + WidthIndex * 0.5f;
        public int SpacingIndex => (Value >> 13) & 31;
        public int Side => (Value >> 18) & 3;
        // Signed quarter metres. Moving one edge half a metre shifts the centre by half that.
        private int QuarterShift => (Value << 7) >> 27;
        public float Shift => QuarterShift * 0.25f;
        public bool Repair => (Value & (1 << 25)) != 0;
        internal bool Resize(int index, int side)
        {
            if ((uint)index > 12 || (uint)side > 2) return false;
            int shift = side == 0 ? 0 : QuarterShift + (index - WidthIndex) * (side == 1 ? -1 : 1);
            if (System.Math.Abs(shift) > index + 2) return false;
            Value = (Value & (511 | (31 << 13) | (1 << 25))) | ((index ^ 2) << 9) | (side << 18) | ((shift & 31) << 20);
            return true;
        }
        public int SupportSpacing => SpacingIndex == 0 ? 0 : 2 + 2 * SpacingIndex;
        internal float WalkWidth(float nativeWidth) =>
            Unity.Mathematics.math.clamp(nativeWidth + Width - 3f, 0.9f, Width - 0.2f);

        internal void Select(int group, int option)
        {
            if (group >= 9 && group <= 11 && (uint)option <= 160)
            {
                int bit = (group - 9) * 8;
                Finishes = (Finishes & ~(255 << bit)) | (option << bit);
                return;
            }
            if (group == 4 && (uint)option <= 12)
            {
                Resize(option, Side);
                return;
            }
            if (group == 5 && (uint)option <= 19)
            {
                Value = (Value & ~(31 << 13)) | (option << 13);
                return;
            }
            if (group == 6) { Resize(WidthIndex, option); return; }
            if (group == 8) { Value |= 1 << 25; return; }
            if (group < 0 || group > 2 || option < 0 || option > (group == 2 ? 5 : 7)) return;
            int shift = group * 2;
            int high = 6 + group;
            Value = (Value & ~((3 << shift) | (1 << high))) | ((option & 3) << shift) | ((option >> 2) << high);
        }

        internal void Randomize(System.Random rng)
        {
            Select(0, rng.Next(8));
            Select(2, rng.Next(6));
            Select(5, rng.Next(20));
            for (int group = 9; group <= 11; group++) Select(group, rng.Next(1, 161));
        }

        private const int Extra = 1 << 26;
        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(Finishes == 0 ? Value : Value | Extra);
            if (Finishes != 0) writer.Write(Finishes);
        }
        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out Value);
            Finishes = 0;
            if ((Value & Extra) != 0)
            {
                Value &= ~Extra;
                reader.Read(out Finishes);
                if (DeckMap >= 160 || RailMap >= 160 || SupportMap >= 160) Finishes = 0;
            }
            if ((uint)WidthIndex > 12 || SpacingIndex > 19 || (int)Support > 5 ||
                Side > 2 || System.Math.Abs(QuarterShift) > WidthIndex + 2) Value = 0;
        }
    }
}
