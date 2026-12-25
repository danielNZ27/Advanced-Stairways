using Colossal.Serialization.Entities;
using Unity.Entities;

namespace Automatic_Stairs
{
    public enum RailType { Twin, Picket, Cable, None, Cross, Slats, Rustic, Parapet }
    public enum FinishType { Concrete, Stone, Timber, Brick, Slate, Terracotta, Marble, CheckerPlate }
    public enum SupportType { Pier, Steel, None, Round, Fork, Trestle }
    public enum StairMode { Auto, Stairs, Overpass }
    public enum FurnitureLayout { Sides, Alternating, Middle, All }
    public enum DecorDensity { Standard, Sparse, Busy, Packed }
    public enum SpacingVariation { Even, Natural, Loose }

    internal readonly struct DecorPattern
    {
        internal readonly SpacingVariation Furniture, Lights;
        internal readonly int Middle, FurnitureSeed, LightSeed;
        internal readonly bool BackToBack;

        internal DecorPattern(int bits)
        {
            Furniture = (SpacingVariation)((bits >> 18) & 3);
            Lights = (SpacingVariation)((bits >> 20) & 3);
            Middle = (bits >> 22) & 3;
            BackToBack = (bits & (1 << 24)) != 0;
            FurnitureSeed = (bits >> 25) & 7;
            LightSeed = (bits >> 28) & 7;
        }
    }

    // Stored on each placed edge. Zero is also the style for pre-existing stairs.
    public struct StairStyle : IComponentData, ISerializable
    {
        public int Value;
        public int Finishes;
        public int Decorations;
        public (int, int, int) Key => (Value, Finishes, Decorations);
        public int DeckMap => (Finishes & 255) == 0 ? (int)Finish : (Finishes & 255) - 1;
        public int RailMap => ((Finishes >> 8) & 255) - 1;
        public int SupportMap => ((Finishes >> 16) & 255) - 1;
        public int Furniture => (Finishes >> 24) & 3;
        public int Lighting => (Finishes >> 26) & 3;
        public FurnitureLayout Layout => (FurnitureLayout)(Decorations & 3);
        public DecorDensity FurnitureDensity => (DecorDensity)((Decorations >> 2) & 3);
        public DecorDensity LightDensity => (DecorDensity)((Decorations >> 4) & 3);
        public bool PairedLights => (Decorations & (1 << 6)) != 0;
        public int LightTone => (Decorations >> 8) & 3;
        public int LampColorIndex => LightTone == 0 ? Lighting : LightTone;
        public int FurnitureMap => ((Decorations >> 10) & 255) - 1;
        internal DecorPattern Pattern => new DecorPattern(Decorations);
        private bool ValidDecorations => Decorations >= 0 && (Decorations & 128) == 0 &&
            FurnitureMap < 160 && Pattern.Furniture <= SpacingVariation.Loose && Pattern.Lights <= SpacingVariation.Loose;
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
        // Bit 26 marks the optional finishes word in a save. Older edges
        // have zeroes in bits 27-28 and therefore retain automatic grading.
        private const int ModeShift = 27;
        private const int ModeMask = 3 << ModeShift;
        public StairMode Mode => (StairMode)((Value & ModeMask) >> ModeShift);
        internal bool Resize(int index, int side)
        {
            if ((uint)index > 12 || (uint)side > 2) return false;
            int shift = side == 0 ? 0 : QuarterShift + (index - WidthIndex) * (side == 1 ? -1 : 1);
            if (System.Math.Abs(shift) > index + 2) return false;
            Value = (Value & (DesignMask | (1 << 25) | ModeMask)) | ((index ^ 2) << 9) | (side << 18) | ((shift & 31) << 20);
            return true;
        }
        public int SupportSpacing => SpacingIndex == 0 ? 0 : 2 + 2 * SpacingIndex;
        internal float WalkWidth(float nativeWidth) =>
            Unity.Mathematics.math.clamp(nativeWidth + Width - 3f, 0.9f, Width - 0.2f);

        internal float FurnishedWidth(float nativeWidth, float reserve) =>
            reserve == 0 && WidthIndex == 2 ? nativeWidth :
                Unity.Mathematics.math.min(WalkWidth(nativeWidth), Width - 2 * reserve);

        internal void Select(int group, int option)
        {
            if (group == 17 && (uint)option <= (uint)StairMode.Overpass)
            {
                Value = (Value & ~ModeMask) | (option << ModeShift);
                return;
            }
            if (group >= 19 && group <= 23 && (uint)option < (group == 22 ? 2u : 4u))
            {
                int bit = (group - 19) * 2;
                Decorations = (Decorations & ~(3 << bit)) | (option << bit);
                return;
            }
            if (group == 24 && (uint)option <= 160)
            {
                Decorations = (Decorations & ~(255 << 10)) | (option << 10);
                return;
            }
            if (group >= 25 && group <= 27 && (uint)option <= (group == 27 ? 3u : 2u))
            {
                int bit = 18 + (group - 25) * 2;
                Decorations = (Decorations & ~(3 << bit)) | (option << bit);
                return;
            }
            if (group == 28 && (uint)option <= 1)
            {
                Decorations = (Decorations & ~(1 << 24)) | (option << 24);
                return;
            }
            if ((group == 29 || group == 30) && (uint)option < 8)
            {
                int bit = group == 29 ? 25 : 28;
                Decorations = (Decorations & ~(7 << bit)) | (option << bit);
                return;
            }
            if ((group == 15 || group == 16) && (uint)option < 4)
            {
                int bit = group == 15 ? 24 : 26;
                Finishes = (Finishes & ~(3 << bit)) | (option << bit);
                return;
            }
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

        // Replay the specific control used, even when it already had this
        // value on the first section. Mixed selections keep unrelated settings.
        internal void ApplyEdit(int group, int option, int seed, bool flat)
        {
            if (group == 17 && flat && option == (int)StairMode.Stairs) return;
            if (group == 12) Randomize(new System.Random(seed), option);
            else Select(group, option);
        }

        // One checkbox per appearance row. Include each item's own finish,
        // spacing and placement options, never the path's dimensions or grade.
        internal void Randomize(System.Random rng, int parts = 31)
        {
            if ((parts & 1) != 0) Select(9, rng.Next(1, 161));
            if ((parts & 2) != 0)
            {
                Select(0, rng.Next(8));
                Select(10, rng.Next(1, 161));
            }
            if ((parts & 4) != 0)
            {
                Select(2, rng.Next(6));
                Select(5, rng.Next(20));
                Select(11, rng.Next(1, 161));
            }
            if ((parts & 8) != 0)
            {
                Select(15, rng.Next(4));
                Select(19, rng.Next(4));
                Select(20, rng.Next(4));
                Select(24, rng.Next(161));
                Select(25, rng.Next(3));
                Select(27, rng.Next(4));
                Select(28, rng.Next(2));
                Select(29, rng.Next(8));
            }
            if ((parts & 16) != 0)
            {
                Select(16, rng.Next(4));
                Select(21, rng.Next(4));
                Select(22, rng.Next(2));
                Select(23, rng.Next(4));
                Select(26, rng.Next(3));
                Select(30, rng.Next(8));
            }
        }

        // Width, offset, mode and junction repair stay local.
        private const int DesignMask = 511 | (31 << 13);
        private const string Prefix = "AdvancedStairways-v1-";
        internal string CopyDesign() => Prefix + (Value & DesignMask).ToString("X6") +
            Finishes.ToString("X6") + (Decorations == 0 ? "" : "-" + Decorations.ToString("X5"));

        internal StairStyle WithDesignFrom(StairStyle source) => new StairStyle
        {
            Value = (Value & ~DesignMask) | (source.Value & DesignMask),
            Finishes = source.Finishes,
            Decorations = source.Decorations
        };

        internal bool PasteDesign(string text)
        {
            if (text == null || text.Length > Prefix.Length + 28) return false;
            text = text.Trim();
            if (!text.StartsWith(Prefix, System.StringComparison.Ordinal)) return false;
            const System.Globalization.NumberStyles hex = System.Globalization.NumberStyles.AllowHexSpecifier;
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            var parts = text.Substring(Prefix.Length).Split('-');
            int decor = 0;
            if (parts.Length > 2 || (parts.Length == 2 && (parts[1].Length < 5 || parts[1].Length > 8 ||
                !int.TryParse(parts[1], hex, invariant, out decor))) ||
                (parts[0].Length < 12 || parts[0].Length > 14) ||
                !int.TryParse(parts[0].Substring(0, 6), hex, invariant, out var fields) ||
                !int.TryParse(parts[0].Substring(6), hex, invariant, out var maps) ||
                (fields & ~(DesignMask | (7 << 18))) != 0) return false;
            var source = new StairStyle { Value = (fields & DesignMask) | ((fields >> 18) << 29),
                Finishes = maps, Decorations = decor };
            if (parts.Length == 1) source.UnpackTestDesign();
            else if ((fields & ~DesignMask) != 0 || parts[0].Length > 13) return false;
            var next = WithDesignFrom(source);
            if (!next.ValidDecorations || next.SpacingIndex > 19 || (int)next.Support > 5 || next.DeckMap >= 160 ||
                next.RailMap >= 160 || next.SupportMap >= 160) return false;
            this = next;
            return true;
        }

        private const int Extra = 1 << 26;
        // The first furniture test build used the high bits of the original
        // two words. Keep both its saves and its copied designs readable.
        private void UnpackTestDesign()
        {
            Decorations = ((Value >> 29) & 3) | (((Finishes >> 28) & 15) << 2) | ((Value >> 25) & 64);
            Value &= 0x1fffffff;
            Finishes &= 0x0fffffff;
        }

        // An all-ones finish word cannot represent a valid set of material IDs.
        private const int ExtendedDesign = -1;
        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(Finishes == 0 && Decorations == 0 ? Value : Value | Extra);
            if (Decorations != 0) writer.Write(ExtendedDesign);
            if (Finishes != 0 || Decorations != 0) writer.Write(Finishes);
            if (Decorations != 0) writer.Write(Decorations);
        }
        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out Value);
            Finishes = Decorations = 0;
            if ((Value & Extra) != 0)
            {
                Value &= ~Extra;
                reader.Read(out Finishes);
                if (Finishes == ExtendedDesign)
                {
                    reader.Read(out Finishes);
                    reader.Read(out Decorations);
                    if (!ValidDecorations) Decorations = 0;
                }
                if (DeckMap >= 160 || RailMap >= 160 || SupportMap >= 160) Finishes = 0;
            }
            if (Decorations == 0) UnpackTestDesign();
            if ((int)Mode > (int)StairMode.Overpass) Value &= ~ModeMask;
            if ((uint)WidthIndex > 12 || SpacingIndex > 19 || (int)Support > 5 ||
                Side > 2 || System.Math.Abs(QuarterShift) > WidthIndex + 2) Value = 0;
        }
    }
}
