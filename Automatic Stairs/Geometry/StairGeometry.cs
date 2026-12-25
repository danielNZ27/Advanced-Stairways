using System.Collections.Generic;
using Colossal.Mathematics;
using Unity.Mathematics;

namespace Automatic_Stairs
{
    // Build the flight from the original route. Junction trimming only affects the outside of a landing.
    internal sealed partial class StairGeometry
    {
        internal const int MaximumSteps = 2048;
        internal const float Tread = 0.42f;
        internal const float Riser = 0.17f;
        internal const float ElevationLimit = 0.35f;
        private const int Samples = 256;
        internal const float Clearance = 0.028f;
        private const float JointDepth = 0.018f;
        private const float StructureDepth = 0.25f;
        private const float RailHeight = 1.0f;
        private const float RailWidth = 0.055f;
        private const float RailSegmentLength = 0.5f;
        private const float PostSpacing = 1.5f;

        internal readonly List<float3> Vertices = new List<float3>();
        internal readonly List<int> Concrete = new List<int>();
        internal List<int> LandingTop;
        internal DeckFinish LandingFinish;
        internal readonly struct DeckFinish
        {
            public readonly int Map;
            private readonly float2 m_Origin, m_Along;
            public DeckFinish(int map, Bezier4x3 curve)
            {
                Map = map;
                m_Origin = curve.a.xz;
                m_Along = math.normalizesafe(curve.d.xz - curve.a.xz, new float2(0,1));
            }
            public float2 UV(float2 origin, float2 local)
            {
                float2 p = (origin - m_Origin) + local;
                return new float2(math.dot(p, new float2(m_Along.y,-m_Along.x)), math.dot(p,m_Along))*0.5f;
            }
        }
        internal readonly List<int> Trim = new List<int>();
        internal readonly List<int> Metal = new List<int>();
        internal readonly List<int> Piers = new List<int>();
        internal readonly List<int> Wood = new List<int>();
        internal float3[] Seats { get; private set; }
        internal float3 LeftGrip, RightGrip;
        internal float3[] ClipOutline;
        internal float[] ClipHeights;
        private float3[] m_Across;
        private RailType m_Rail;
        private float m_Width;
        private bool m_Distant;

        // A heightmap ray can hit the bank that was cut away for these stairs.
        // Use the same triangles, height ranges and padding as the terrain cut.
        internal bool TerrainBlocksPick(float3 eye, float3 terrainHit, float pickedDistance)
        {
            return math.distance(eye, terrainHit) + 0.08f < pickedDistance && !CutsTerrainAt(terrainHit);
        }

        private bool CutsTerrainAt(float3 hit)
        {
            if (ClipHeights == null) return false;
            for (int i = 0; i < ClipHeights.Length; i++)
            {
                float height = ClipHeights[i];
                if (height < 0) continue;
                int j = ClipOutline.Length - 1 - i;
                var a = ClipOutline[i];
                var b = ClipOutline[i+1];
                var c = ClipOutline[j-1];
                var d = ClipOutline[j];
                if (InsideCut(a,d,b,height) || InsideCut(b,d,c,height)) return true;
            }
            return false;

            bool InsideCut(float3 a, float3 b, float3 c, float height)
            {
                float3 u = b-a, v = c-a, p = hit-a;
                float det = u.x*v.z - u.z*v.x;
                if (math.abs(det) < 1e-7f) return false;
                float s = (p.x*v.z - p.z*v.x)/det;
                float t = (u.x*p.z - u.z*p.x)/det;
                if (s < -0.0001f || t < -0.0001f || s+t > 1.0001f) return false;
                float above = p.y - s*u.y - t*v.y;
                return above >= -0.3f && above <= height + 0.3f;
            }
        }

        // Test only the visible triangles. A box alone would also catch clicks
        // through the empty space below an elevated flight.
        internal bool Pick(float3 eye, float3 direction, ref float nearest)
        {
            var origin = eye - Origin;
            float before = nearest;
            Hit(Concrete, origin, direction, ref nearest);
            if (LandingTop != null) Hit(LandingTop, origin, direction, ref nearest);
            Hit(Trim, origin, direction, ref nearest);
            Hit(Metal, origin, direction, ref nearest);
            Hit(Piers, origin, direction, ref nearest);
            Hit(Wood, origin, direction, ref nearest);
            if (Decor != null) foreach (var faces in Decor) Hit(faces, origin, direction, ref nearest);
            return nearest < before;
        }

        private void Hit(List<int> faces, float3 origin, float3 direction, ref float nearest)
        {
            for (int i = 0; i < faces.Count; i += 3)
            {
                var a = Vertices[faces[i]];
                var u = Vertices[faces[i + 1]] - a;
                var v = Vertices[faces[i + 2]] - a;
                var h = math.cross(direction, v);
                float det = math.dot(u, h);
                if (math.abs(det) < 1e-8f) continue;
                var s = origin - a;
                float x = math.dot(s, h) / det;
                if (x < 0 || x > 1) continue;
                var q = math.cross(s, u);
                float y = math.dot(direction, q) / det;
                if (y < 0 || x + y > 1) continue;
                float t = math.dot(v, q) / det;
                if (t > 0 && t < nearest) nearest = t;
            }
        }
        internal float3 Origin { get; private set; }
        internal int Steps { get; private set; }

        private readonly struct Section
        {
            public readonly float3 Left, Right;
            public float Height => math.max(Left.y, Right.y);
            public float3 Center => (Left + Right) * 0.5f;

            public Section(float3 left, float3 right)
            {
                Left = left;
                Right = right;
            }

            public Section At(float y) => new Section(WithY(Left, y), WithY(Right, y));
            public static Section Lerp(Section a, Section b, float t) =>
                new Section(math.lerp(a.Left, b.Left, t), math.lerp(a.Right, b.Right, t));
        }

        // World-space ends of the adjoining path. These are deliberately optional:
        // a preview may not have a valid junction yet.
        internal readonly struct Join
        {
            public readonly float2 A, B;
            public readonly bool HasConnection, ContinueRails;
            public readonly float2? Center;
            public readonly float TurnRatio;
            public readonly float CornerPad;
            public readonly bool Repair;
            public readonly float4? Posts;
            public readonly DeckFinish? Bridge;
            public readonly bool Junction, SharedLeftPost;
            // Directions away from the node on the adjoining sides at A and B.
            public readonly float4? Bends;

            public Join(float2 a, float2 b, bool continueRails = true, float2? center = null, float turnRatio = 0, bool repair = false, float4? posts = null, float cornerPad = 0, DeckFinish? bridge = null, bool junction = false, bool sharedLeftPost = false, float4? bends = null)
            {
                A = a;
                B = b;
                HasConnection = true;
                ContinueRails = continueRails;
                Center = center;
                TurnRatio = turnRatio;
                CornerPad = cornerPad;
                Repair = repair;
                Posts = posts;
                Bridge = bridge;
                Junction = junction;
                SharedLeftPost = sharedLeftPost;
                Bends = bends;
            }
        }

        // All directions and offsets are measured looking away from the junction.
        internal readonly struct JunctionArm
        {
            public readonly float2 Axis;
            public readonly float Width, Shift, Along;
            public readonly bool HasPosts;
            public JunctionArm(float2 axis, float width, float shift, float2 endpointOffset = default,
                RailType rail = RailType.Twin)
            {
                Axis = math.normalizesafe(axis);
                Width = width;
                Along = math.dot(endpointOffset, Axis);
                Shift = shift + math.dot(endpointOffset, new float2(Axis.y, -Axis.x));
                HasPosts = rail != RailType.None && rail != RailType.Parapet;
            }
            public float2 Right => new float2(Axis.y, -Axis.x);

            public Join Landing(float2 node, float2 a, float2 b, float2? center, JunctionArm left,
                float4? bends = null, DeckFinish? bridge = null)
            {
                // The game's curve can start behind the snap point. Measure
                // from that actual endpoint or the near rail doubles back.
                float depth = math.max(math.dot(a, Axis), math.dot(b, Axis)) - Along;
                float margin = bends.HasValue ? CornerTrim + 0.2f : 0.55f;
                return new Join(node + a, node + b, center: center, cornerPad: math.max(0, depth) + margin,
                    junction: true, sharedLeftPost: left.HasPosts, bends: bends, bridge: bridge);
            }
        }

        private const float CornerTrim = 0.6f;

        internal static Join TurnLanding(float2 node, JunctionArm self, JunctionArm other, DeckFinish? bridge)
        {
            var turn = FittedTurn(node, self.Axis, other.Axis, self.Width, self.Shift, other.Width, other.Shift);
            if (turn.CornerPad > 0)
                return self.Landing(node, turn.A-node, turn.B-node, null, other,
                    new float4(other.Axis, other.Axis), bridge);

            // Parallel edges can also be extended behind the snap point.
            float depth = math.max(math.dot(turn.A-node,self.Axis),math.dot(turn.B-node,self.Axis)) - self.Along;
            return new Join(turn.A, turn.B, turnRatio:turn.TurnRatio, cornerPad:math.max(0,depth+0.12f),
                bridge:bridge, sharedLeftPost:other.HasPosts);
        }

        // The two through arms share the rear post. Their landing triangles
        // meet at the middle of the branch lip, leaving the whole mouth open.
        internal static bool TryTee(float2 node, JunctionArm self, JunctionArm a, JunctionArm b, out Join join)
        {
            join = default;
            float ab = math.dot(a.Axis, b.Axis);
            float sa = math.dot(self.Axis, a.Axis);
            float sb = math.dot(self.Axis, b.Axis);
            if (math.min(ab, math.min(sa, sb)) > -0.85f) return false;
            bool branch = ab <= sa && ab <= sb;
            JunctionArm spur = branch ? self : sa < sb ? b : a;
            JunctionArm one = branch ? a : self;
            JunctionArm two = branch ? b : sa < sb ? a : b;
            float side1 = math.dot(one.Axis, spur.Right);
            float side2 = math.dot(two.Axis, spur.Right);
            if (side1 * side2 >= 0 || math.min(math.abs(side1), math.abs(side2)) < 0.55f) return false;

            float2 Corner(JunctionArm arm, float side, out float2 back)
            {
                float half = math.sign(side) * arm.Width * 0.5f;
                back = arm.Right * (arm.Shift + half);
                float2 front = arm.Right * (arm.Shift - half);
                float edge = spur.Shift + math.sign(side) * spur.Width * 0.5f;
                return front + arm.Axis * ((edge - math.dot(front, spur.Right)) / side);
            }
            float2 first = Corner(one, side1, out var rear1);
            float2 second = Corner(two, side2, out var rear2);
            float2 rear = (rear1 + rear2) * 0.5f;
            if (branch)
                join = self.Landing(node, first, second, null, side1 < 0 ? one : two);
            else
                join = self.Landing(node, first, rear, node + (first + second) * 0.5f, side1 > 0 ? spur : two);
            return true;
        }

        // Sort clockwise so both owners of a corner intersect exactly the
        // same pair of rail lines in the same order, regardless of link order.
        internal static bool TryCross(float2 node, JunctionArm self, JunctionArm a,
            JunctionArm b, JunctionArm c, out Join join)
        {
            join = default;
            float Angle(JunctionArm arm)
            {
                float angle = math.atan2(math.dot(arm.Axis, self.Right), math.dot(arm.Axis, self.Axis));
                return angle < 0 ? angle + 2 * math.PI : angle;
            }
            float x = Angle(a), y = Angle(b), z = Angle(c);
            if (x > y) { (a,b) = (b,a); (x,y) = (y,x); }
            if (y > z) { (b,c) = (c,b); (y,z) = (z,y); }
            if (x > y) (a,b) = (b,a);

            bool Corner(JunctionArm from, JunctionArm to, out float2 point)
            {
                point = default;
                float sine = math.dot(to.Axis, from.Right);
                if (sine < 0.45f) return false;
                point = (to.Axis * (from.Shift + from.Width * 0.5f) -
                         from.Axis * (to.Shift - to.Width * 0.5f)) / sine;
                return math.lengthsq(point) <= 256f;
            }
            if (!Corner(self,a,out var right) || !Corner(a,b,out var next) ||
                !Corner(b,c,out var far) || !Corner(c,self,out var left)) return false;
            float2 center = node + ((right + far) + (next + left)) * 0.25f;
            join = self.Landing(node, left, right, center, c);
            return true;
        }

        // Walk the perimeter clockwise. Each pair of neighbouring paths owns
        // one corner, even when none of the arms is a straight continuation.
        internal static bool TryFan(float2 node, List<JunctionArm> arms, out Join join)
        {
            join = default;
            if (arms.Count < 3) return false;
            var self = arms[0];
            arms.Sort((a,b) => math.atan2(a.Axis.x,a.Axis.y).CompareTo(math.atan2(b.Axis.x,b.Axis.y)));
            float2 left = default, right = default;
            JunctionArm previous = arms[arms.Count-1], leftArm = default, rightArm = default;
            foreach (var arm in arms)
            {
                float sine = math.dot(arm.Axis, previous.Right);
                // Reject the whole fan together if an arm is nearly coincident
                // or the centre does not lie inside the ring of corners.
                if (sine <= 0.15f) return false;
                var corner = (arm.Axis * (previous.Shift + previous.Width * 0.5f) -
                    previous.Axis * (arm.Shift - arm.Width * 0.5f)) / sine;
                if (math.lengthsq(corner) > 400f) return false;
                if (arm.Axis.Equals(self.Axis)) { left = corner; leftArm = previous; }
                if (previous.Axis.Equals(self.Axis)) { right = corner; rightArm = arm; }
                previous = arm;
            }
            join = self.Landing(node, left, right, node, leftArm, new float4(leftArm.Axis, rightArm.Axis));
            return true;
        }

        internal static Join UnresolvedJoin(float2 point, float2 inward, float width, float shift)
        {
            float2 right = new float2(inward.y, -inward.x);
            return new Join(point + right * (shift - width * 0.5f),
                            point + right * (shift + width * 0.5f), continueRails: false);
        }

        // Both sides of a stair-to-stair split use the same bisector and
        // nominal width, even if one side has an elevated path composition.
        internal static Join SharedJoin(float2 point, float2 intoA, float2 intoB, float width)
        {
            var delta = math.normalizesafe(intoA) - math.normalizesafe(intoB);
            float2 axis = math.normalizesafe(delta);
            // Intersect the two rail lines on the angle bisector. Limit spikes
            // at hairpins, where the mathematical intersection is unbounded.
            float sine = math.clamp(math.length(delta) * 0.5f, 0.4f, 1f);
            float2 half = new float2(-axis.y, axis.x) * (width * 0.5f / sine);
            return new Join(point - half, point + half, turnRatio: math.sqrt(1 - sine * sine) / sine);
        }

        internal static Join FittedTurn(float2 point, float2 a, float2 b, float widthA, float shiftA,
            float widthB, float shiftB)
        {
            a = math.normalizesafe(a);
            b = math.normalizesafe(b);
            float det = a.x*b.y - a.y*b.x;
            // Intersect the two actual pairs of side lines. Reversing the
            // incoming arm swaps the signs and yields the same two corners.
            if (math.abs(det) > 0.4f || (math.dot(a,b) > 0 && math.abs(det) > 0.15f))
            {
                float2 Corner(float side) =>
                    (b * (shiftA + side * widthA * 0.5f) - a * (shiftB - side * widthB * 0.5f)) / -det;
                float2 right = Corner(1), left = Corner(-1);
                float reach = math.max(math.length(right),math.length(left));
                if (reach <= 20f)
                {
                    float pad = math.max(0,math.max(math.dot(a,right),math.dot(a,left))) + 0.12f;
                    return new Join(point+right,point+left,cornerPad:pad);
                }
            }
            // Parallel runs and tight hairpins need a bounded transition.
            var bisector = math.normalizesafe(a-b);
            point += new float2(bisector.y,-bisector.x)*((shiftA-shiftB)*0.5f);
            return SharedJoin(point,a,b,math.min(widthA,widthB));
        }

        internal static float GroundLift(float surfaceY, float terrainY)
        {
            // Limit compensation to shallow surface overlap, never follow a hillside.
            if (!math.isfinite(terrainY)) return 0;
            return math.clamp(math.ceil((terrainY + 0.04f - surfaceY - Clearance) * 100) * 0.01f, 0, 0.14f);
        }

        // Keep a continuous deck on grades below 3%, even when a long span
        // accumulates more than one riser of elevation. Short stubs retain
        // their 5 cm tolerance for terrain noise.
        internal static bool IsLevel(float rise, float length, StairMode mode = StairMode.Auto, bool grounded = false)
        {
            if (mode == StairMode.Overpass || rise == 0) return true;
            if (mode == StairMode.Stairs) return false;
            return grounded || math.abs(rise) < math.max(0.05f, length * 0.03f);
        }

        internal static bool CanFurnish(float rise, float length, bool grounded) =>
            IsLevel(rise, length) || (grounded && math.abs(rise) <= 0.06f * length);

        internal static bool NearGround(float clearance, bool endpoint) =>
            math.isfinite(clearance) && math.abs(clearance) <= (endpoint ? 0.5f : 1f);

        internal static StairGeometry Build(Bezier4x3 curve, float width, float surface,
                                            Join startJoin = default, Join endJoin = default, float2 lift = default,
                                            RailType rail = RailType.Twin, int supportSpacing = 0, float shift = 0,
                                            int furniture = 0, int lighting = 0, bool distant = false,
                                            StairMode mode = StairMode.Auto, FurnitureLayout layout = FurnitureLayout.Sides,
                                            DecorDensity furnitureDensity = DecorDensity.Standard,
                                            DecorDensity lightDensity = DecorDensity.Standard, bool pairedLights = false,
                                            DecorPattern pattern = default, bool grounded = false)
        {
            if (!math.isfinite(width) || width < 0.3f || !math.isfinite(surface) ||
                !math.all(math.isfinite(curve.a)) || !math.all(math.isfinite(curve.d)) ||
                !math.all(math.isfinite(curve.b.xz)) || !math.all(math.isfinite(curve.c.xz))) return null;

            // Work in local coordinates for precision near the edge of the map.
            // Ignore smoothed control-point heights and variable-width edge outlines.
            float3 origin = curve.a + new float3(0, surface + Clearance, 0);
            float rise = curve.d.y - curve.a.y;
            var route = curve.xz;
            route.d -= route.a;
            route.c -= route.a;
            route.b -= route.a;
            route.a = 0;

            var points = new float2[Samples + 1];
            var distances = new double[Samples + 1];
            for (int i = 1; i <= Samples; i++)
            {
                points[i] = MathUtils.Position(route, (float)i / Samples);
                distances[i] = distances[i - 1] + math.distance(points[i - 1], points[i]);
            }
            float length = (float)distances[Samples];
            if (!math.isfinite(length) || length < 0.01f || !math.isfinite(rise)) return null;

            // Reserve the same space before and after a path is attached. Short
            // edges always keep at least three quarters of their run for steps.
            float landing = math.min(1.65f, length * 0.125f);
            // Allow room for an inside corner without losing contact with the walking grade.
            if (math.abs(rise) > 0) landing = math.min(landing, 2 * Riser * length / math.abs(rise));
            // Both flights must stop before the inside rail intersection.
            // Reserve only the affected end, keeping the opposite pad unchanged.
            float reach = width * 0.5f + math.abs(shift);
            float startPad = startJoin.TurnRatio <= 0 ? landing : math.max(landing, math.min(length * 0.45f, startJoin.TurnRatio * reach + 0.12f));
            float endPad = endJoin.TurnRatio <= 0 ? landing : math.max(landing, math.min(length * 0.45f, endJoin.TurnRatio * reach + 0.12f));
            if (startJoin.Repair) startPad = RepairPad(startJoin, curve.a.xz, math.normalizesafe(curve.b.xz - curve.a.xz), startPad, length);
            if (endJoin.Repair) endPad = RepairPad(endJoin, curve.d.xz, math.normalizesafe(curve.c.xz - curve.d.xz), endPad, length);
            // An off-centre turn can require most of the available landing
            // space at just one end. Share the budget across both ends.
            float extraStart = math.max(0, startJoin.CornerPad - startPad);
            float extraEnd = math.max(0, endJoin.CornerPad - endPad);
            float scale = math.saturate((length * 0.85f - startPad - endPad) / math.max(0.001f,extraStart + extraEnd));
            startPad += extraStart * scale;
            endPad += extraEnd * scale;
            bool level = IsLevel(rise, length, mode, grounded);
            // A short flat link has no treads to reserve. Borrow space from
            // the opposite landing before letting a fence double back.
            if (level && scale < 1 && (startJoin.Bends.HasValue || endJoin.Bends.HasValue))
            {
                float minStart = math.max(0.1f,startJoin.CornerPad);
                float minEnd = math.max(0.1f,endJoin.CornerPad);
                float spare = length - minStart - minEnd - 0.1f;
                if (spare >= 0)
                {
                    float x = math.max(0,startPad-minStart), y = math.max(0,endPad-minEnd);
                    float keep = math.saturate(spare / math.max(0.001f,x+y));
                    startPad = minStart + x * keep;
                    endPad = minEnd + y * keep;
                }
            }
            float run = length - startPad - endPad;
            float required = math.max(run / Tread, math.abs(rise) / Riser);
            if (required > MaximumSteps) return null;
            // Smoothing a steep flight doesn't create level ground for benches.
            if (!CanFurnish(rise, length, grounded)) furniture = 0;
            int steps = level ? 0 : (int)math.ceil(required);
            int divisions = level ? math.max(1, (int)math.ceil(run / RailSegmentLength)) : steps;
            int coarse = math.max(1, (int)math.ceil(run / 4f));
            if (distant && furniture == 0 && lighting == 0) divisions = coarse;
            // Split the horizontal route into equal bays, with a small tolerance for
            // length rounding at exact multiples. Seats 0 and 1 belong to landings.
            float supportedLength = run + 2 * landing;
            int bays = supportSpacing < 4 ? 1 : math.max(1, (int)math.ceil((supportedLength - 0.001f) / supportSpacing));
            var mesh = new StairGeometry {
                Origin = origin, Steps = steps, m_Rail = rail, m_Width = width, m_Distant = distant,
                Seats = new float3[bays + 1], m_Across = new float3[bays + 1]
            };

            // Invert horizontal arc length once per boundary. Heights are indexed
            // by step number, never sampled from the game's rounded slope.
            var sections = new Section[divisions + 1];
            int cursor = 1;
            for (int i = 0; i <= divisions; i++)
            {
                float f = (float)i / divisions;
                double target = startPad + run * (double)i / divisions;
                while (cursor < Samples && distances[cursor] < target) cursor++;
                double span = distances[cursor] - distances[cursor - 1];
                if (span <= 0) return null;
                float t = (float)((target - distances[cursor - 1]) / span);
                float2 center = math.lerp(points[cursor - 1], points[cursor], t);
                float2 tangent = MathUtils.Tangent(route, (cursor - 1 + t) / Samples);
                float2 forward = math.normalizesafe(tangent, math.normalize(points[cursor] - points[cursor - 1]));
                sections[i] = CrossSection(center, forward, width, math.lerp(lift.x, rise + lift.y, f), shift);
            }

            // Evaluate placement and bend clearance on the same samples in both LODs.
            mesh.Decorate(sections, run, furniture, lighting, layout, furnitureDensity, lightDensity, pairedLights, pattern);
            if (distant && coarse < divisions)
            {
                var reduced = new Section[coarse + 1];
                for (int i = 0; i <= coarse; i++)
                    reduced[i] = sections[(int)math.round((float)i * divisions / coarse)];
                sections = reduced;
                divisions = coarse;
            }
            float lastHeight = lift.x;
            for (int i = 0; i < divisions; i++)
            {
                var a = sections[i];
                var b = sections[i + 1];
                if (level || distant)
                {
                    mesh.Deck(a, b);
                    continue;
                }
                float height = math.max(a.Height, b.Height);
                mesh.RiserFace(a, lastHeight, height, b.Center - a.Center);
                mesh.Step(a, b, height);
                lastHeight = height;
            }
            if (!level && !distant)
                mesh.RiserFace(sections[divisions], lastHeight, rise + lift.y,
                               sections[divisions].Center - sections[divisions - 1].Center);

            // Landing extensions are separate from the rigid flight and its rails.
            mesh.Railings(sections);
            var mid = Section.Lerp(sections[divisions / 2], sections[(divisions + 1) / 2], 0.5f);
            mesh.LeftGrip = origin + mid.Left;
            mesh.RightGrip = origin + mid.Right;
            var first = CrossSection(route.a, math.normalizesafe(route.b, math.normalizesafe(points[1])), width, lift.x, shift);
            var last = CrossSection(route.d, math.normalizesafe(route.d - route.c,
                                    math.normalizesafe(route.d - points[Samples - 1])), width, rise + lift.y, shift);
            var head = mesh.Landing(sections[0], first, startJoin, !level && rise < -0.15f, 0);
            var tail = mesh.Landing(sections[divisions], last, endJoin, !level && rise > 0.15f, 1);
            // Clockwise outline, from the left lip down the flight and back on the right.
            mesh.ClipOutline = new float3[(sections.Length + 2) * 2];
            for (int i = 0; i < sections.Length + 2; i++)
            {
                var row = i == 0 ? head : i > sections.Length ? tail : sections[i - 1];
                float inset = math.min(0.1f, 0.025f / math.max(0.01f, math.distance(row.Left, row.Right)));
                mesh.ClipOutline[i] = origin + math.lerp(row.Left, row.Right, inset);
                mesh.ClipOutline[mesh.ClipOutline.Length - i - 1] = origin + math.lerp(row.Right, row.Left, inset);
            }
            // Interpolate the actual underside, including any ground clearance
            // correction. The same station works for bends and descending flights.
            for (int i = 1; i < bays; i++)
            {
                float station = math.saturate((supportedLength * i / bays - landing) / run) * divisions;
                int segment = math.min((int)station, divisions - 1);
                var at = Section.Lerp(sections[segment], sections[segment + 1], station - segment);
                mesh.Seats[i + 1] = origin + at.Center - new float3(0, StructureDepth, 0);
                mesh.m_Across[i + 1] = math.normalizesafe(at.Right - at.Left, mesh.m_Across[0]);
            }
            return mesh;
        }

        private static float RepairPad(Join join, float2 p, float2 inward, float pad, float length)
        {
            float overlap = math.max(math.dot(join.A - p, inward), math.dot(join.B - p, inward));
            return math.max(pad, math.min(math.min(length * 0.4f, 4f), overlap + 0.32f));
        }

        private static Section CrossSection(float2 center, float2 forward, float width, float height, float shift)
        {
            var side = new float3(forward.y, 0, -forward.x) * (width * 0.5f);
            var point = new float3(center.x, height, center.y) + side * (2 * shift / width);
            return new Section(point - side, point + side);
        }

        private Section Landing(Section inner, Section outer, Join join, bool upper, int index)
        {
            float2 outward = math.normalizesafe(outer.Center.xz - inner.Center.xz);
            float2 across = outer.Right.xz - outer.Left.xz;
            float width = math.length(across);
            float2 a = join.A - Origin.xz;
            float2 b = join.B - Origin.xz;
            if (math.dot(b - a, across) < 0) (a, b) = (b, a);
            var railLeft = new float3(a.x, inner.Height, a.y);
            var railRight = new float3(b.x, inner.Height, b.y);

            // Match both coordinates of each corner. Projecting the seam onto
            // the stair axis leaves a triangular gap at every turn.
            bool connected = math.all(math.isfinite(a)) && math.all(math.isfinite(b)) &&
                math.distance(a, b) > width * 0.12f &&
                (join.CornerPad > 0 || math.max(math.distance(a, outer.Left.xz), math.distance(b, outer.Right.xz)) < width * 2.5f);
            float2 center = join.Center.GetValueOrDefault() - Origin.xz;
            bool fill = false, sideRails = false;
            if (join.Junction)
            {
                // These corners already follow the visible deck outlines. A
                // native path's centre fan or lip clipping would narrow them.
                outer = new Section(railLeft, railRight);
                fill = join.Center.HasValue;
            }
            else if (connected)
            {
                // A short underlap covers rounding gaps without moving the handrail ends.
                if (join.Repair)
                {
                    a += outward * 0.075f;
                    b += outward * 0.075f;
                    center += outward * 0.075f;
                }
                // A through path can overlap the pad. Clip its seam against the
                // front of the flight so an inside corner cannot invert the slab.
                float plane = math.dot(inner.Center.xz, outward) + 0.04f;
                float da = math.dot(a, outward) - plane;
                float db = math.dot(b, outward) - plane;
                float dc = math.dot(center, outward) - plane;
                // At a stair junction carry the full width to the path centre.
                // The same outer section then closes the terrain stencil too.
                if (Steps > 0 && join.Center.HasValue && dc > 0 &&
                    math.distance(center, outer.Center.xz) < width * 2)
                {
                    float depth = upper ? dc + 0.04f : math.min(dc + 0.04f, math.distance(inner.Center.xz, outer.Center.xz) + 0.1f);
                    float3 offset = new float3(outward.x, 0, outward.y) * depth;
                    outer = new Section(inner.Left + offset, inner.Right + offset);
                    // End the rails at the original path lip, before the rectangular overlap.
                    sideRails = upper && da > 0 && db > 0;
                    connected = sideRails;
                }
                else
                {
                    float2 chord = b - a;
                    float2 normal = math.normalizesafe(new float2(-chord.y, chord.x));
                    if (math.dot(normal, outward) < 0) normal = -normal;
                    if (join.Center.HasValue && dc > 0.02f && math.distance(center, outer.Center.xz) < width * 2 &&
                        math.dot(center - a, normal) > 0.02f)
                    {
                        sideRails = upper && da > 0 && db > 0;
                        if (da < 0) a = math.lerp(a, center, -da / (dc - da));
                        if (db < 0) b = math.lerp(b, center, -db / (dc - db));
                        fill = math.distance(a, b) > 0.01f;
                        if (fill)
                            outer = new Section(new float3(a.x, inner.Height, a.y), new float3(b.x, inner.Height, b.y));
                    }
                    else if (math.max(da, db) > 0.001f)
                    {
                        if (da < 0) a = math.lerp(a, b, da / (da - db));
                        if (db < 0) b = math.lerp(b, a, db / (db - da));
                        outer = new Section(new float3(a.x, inner.Height, a.y), new float3(b.x, inner.Height, b.y));
                    }
                    else
                    {
                        // The native path already covers the approach. Avoid laying
                        // a visible concrete rectangle across the pedestrian path.
                        outer = Section.Lerp(inner, outer, math.min(1f, 0.04f / math.max(0.001f,
                            math.distance(inner.Center.xz, outer.Center.xz))));
                        connected = false;
                    }
                }
            }

            // Split a quadratic corner at its midpoint. Both adjoining paths
            // use the same control point and tangent lengths in reverse order.
            // Build the concrete and the fence from exactly the same samples.
            var bends = join.Bends.GetValueOrDefault();
            if (math.dot(join.B - join.A, across) < 0) bends = bends.zwxy;
            var inward = math.normalizesafe(new float2(-across.y,across.x)) * (index == 0 ? 1 : -1);
            Section Bend(float t)
            {
                float2 offset = inward * ((1-t)*(1-t)*CornerTrim);
                float2 l = a + offset + bends.xy * (t*t*CornerTrim);
                float2 r = b + offset + bends.zw * (t*t*CornerTrim);
                return new Section(new float3(l.x,inner.Height,l.y),new float3(r.x,inner.Height,r.y));
            }
            if (join.Bends.HasValue) outer = Bend(0);

            // Retain the structural mitre, but carry the neighbouring deck
            // material to the straight joint immediately above the last tread.
            if (Steps > 0 && upper && connected && join.Bridge.HasValue)
            {
                LandingFinish = join.Bridge.Value;
                LandingTop = new List<int>(6);
                Deck(inner, outer, joint:true, surface:LandingTop);
            }
            else Deck(inner, outer, joint: Steps != 0);
            if (join.Bends.HasValue)
            {
                LandingRail(inner.Left, outer.Left, math.distance(inner.Left,outer.Left) > 0.75f);
                LandingRail(inner.Right, outer.Right, math.distance(inner.Right,outer.Right) > 0.75f);
                for (int i = 1; i <= 3; i++)
                {
                    var next = Bend(i / 6f);
                    Deck(outer, next, surface: Steps > 0 && upper ? LandingTop : null);
                    LandingRail(outer.Left, next.Left, i == 3 && (index != 0 || !join.SharedLeftPost));
                    LandingRail(outer.Right, next.Right, i == 3 && (index != 1 || !join.SharedLeftPost));
                    outer = next;
                }
            }
            var drop = new float3(0, StructureDepth, 0);
            Seats[index] = Origin + math.lerp(inner.Center, outer.Center, 0.35f) - drop;
            m_Across[index] = math.normalizesafe(inner.Right - inner.Left);
            if (fill)
            {
                var tip = new float3(center.x, inner.Height, center.y);
                var left = outer.Left;
                var right = outer.Right;
                if (math.cross(right - left, tip - left).y < 0) (left, right) = (right, left);
                Triangle(left, right, tip);
                Triangle(left - drop, tip - drop, right - drop);
                if (!join.Junction)
                {
                    Quad(Concrete, left, tip, tip - drop, left - drop, left - right);
                    Quad(Concrete, right, tip, tip - drop, right - drop, right - left);
                }
            }
            else
                Quad(Concrete, outer.Left, outer.Right, outer.Right - drop, outer.Left - drop,
                     new float3(outward.x, 0, outward.y));

            if (!join.Bends.HasValue && connected && (join.ContinueRails || sideRails))
            {
                if (join.Posts.HasValue)
                {
                    var posts = join.Posts.Value;
                    if (math.dot(posts.zw - posts.xy, across) < 0) posts = posts.zwxy;
                    // Cover the short returns below the path rails without
                    // moving the stair posts out to the native mesh cut.
                    ReturnCorner(inner.Left, outer.Left, railLeft, drop);
                    ReturnCorner(inner.Right, outer.Right, railRight, drop);
                    railLeft.xz = posts.xy - Origin.xz;
                    railRight.xz = posts.zw - Origin.xz;
                }
                // Clipping an overlapping floor must not shorten its handrail.
                // The arm to our left supplies the shared corner post. Swap
                // sides at the far end, where the route faces into the node.
                LandingRail(inner.Left, railLeft, index != 0 || !join.SharedLeftPost);
                LandingRail(inner.Right, railRight, index != 1 || !join.SharedLeftPost);
            }
            else if (!join.HasConnection)
            {
                LandingRail(inner.Left, outer.Left, false);
                LandingRail(inner.Right, outer.Right, false);
                LandingRail(outer.Left, outer.Right, true);
            }
            return outer;
        }

        private void ReturnCorner(float3 a, float3 b, float3 corner, float3 drop)
        {
            float facing = math.cross(b - a, corner - a).y;
            if (math.abs(facing) < 0.0001f) return;
            if (facing < 0) (a,b) = (b,a);
            Triangle(a,b,corner);
            Triangle(a-drop,corner-drop,b-drop);
            Quad(Concrete,a,corner,corner-drop,a-drop,corner-b);
            Quad(Concrete,b,corner,corner-drop,b-drop,corner-a);
        }

        private void Triangle(float3 a, float3 b, float3 c)
        {
            int i = Vertices.Count;
            Vertices.Add(a);
            Vertices.Add(b);
            Vertices.Add(c);
            Concrete.Add(i);
            Concrete.Add(i + 1);
            Concrete.Add(i + 2);
        }

        private void LandingRail(float3 from, float3 to, bool endPost)
        {
            float length = math.distance(from, to);
            if (m_Rail == RailType.None || length < 0.001f) return;
            var up = new float3(0, RailHeight, 0);
            RailSpan(from, to);
            int posts = (int)math.ceil(length / PostSpacing);
            for (int i = 1; i <= (endPost ? posts : posts - 1); i++)
            {
                var point = math.lerp(from, to, (float)i / posts);
                Post(point, up);
            }
        }

        private static float3 WithY(float3 point, float y) => new float3(point.x, y, point.z);

        private void RiserFace(Section at, float from, float to, float3 forward)
        {
            if (math.abs(from - to) < 0.00001f) return;
            var a = at.At(from);
            var b = at.At(to);
            Quad(Concrete, a.Left, a.Right, b.Right, b.Left, to > from ? -forward : forward);
        }

        private void Step(Section start, Section end, float height)
        {
            var a = start.At(height);
            var b = end.At(height);
            var up = new float3(0, 1, 0);
            // A narrow light strip on the downhill edge makes each nosing legible.
            bool ascending = end.Height >= start.Height;
            var split = Section.Lerp(a, b, ascending ? 0.12f : 0.88f);
            Quad(ascending ? Trim : Concrete, a.Left, a.Right, split.Right, split.Left, up);
            Quad(ascending ? Concrete : Trim, split.Left, split.Right, b.Right, b.Left, up);
            var side = a.Right - a.Left;
            var bottomStart = start.At(start.Height - StructureDepth);
            var bottomEnd = end.At(end.Height - StructureDepth);
            Quad(Concrete, a.Left, b.Left, bottomEnd.Left, bottomStart.Left, -side);
            Quad(Concrete, a.Right, b.Right, bottomEnd.Right, bottomStart.Right, side);
            Quad(Concrete, bottomStart.Left, bottomEnd.Left, bottomEnd.Right, bottomStart.Right, -up);
        }

        private void Deck(Section start, Section end, bool joint = false, List<int> surface = null)
        {
            var up = new float3(0, 1, 0);
            var side = start.Right - start.Left;
            var drop = up * StructureDepth;
            // Separate the flush top tread from its landing with an inset
            // expansion joint. Split the surface so there are no coplanar faces.
            var top = start;
            if (joint)
            {
                top = new Section(JointPoint(start.Left, end.Left), JointPoint(start.Right, end.Right));
                Quad(Metal, start.Left, start.Right, top.Right, top.Left, up);
            }
            SlabFace(top.Left, top.Right, end.Right, end.Left, up, surface);
            SlabFace(start.Left - drop, end.Left - drop, end.Right - drop, start.Right - drop, -up);
            Quad(Concrete, start.Left, end.Left, end.Left - drop, start.Left - drop, -side);
            Quad(Concrete, start.Right, end.Right, end.Right - drop, start.Right - drop, side);
        }

        private void SlabFace(float3 a, float3 b, float3 c, float3 d, float3 normal, List<int> surface = null)
        {
            // At a sharp turn the pad can be concave. Choose the diagonal
            // inside the slab so its two triangles face the same way.
            float first = math.cross(b - a, c - a).y;
            float second = math.cross(c - a, d - a).y;
            if (first * second <= 0)
                Quad(surface ?? Concrete, b, c, d, a, normal);
            else
                Quad(surface ?? Concrete, a, b, c, d, normal);
        }

        private static float3 JointPoint(float3 a, float3 b) =>
            math.lerp(a, b, math.min(0.25f, JointDepth / math.max(0.001f, math.distance(a, b))));

        private void Railings(Section[] samples)
        {
            if (m_Rail == RailType.None) return;
            var up = new float3(0, 1, 0);
            float nextPost = 0;
            float distance = 0;
            var previous = samples[0];
            for (int i = 0; i < samples.Length; i++)
            {
                var section = samples[i];
                float segmentLength = math.distance(previous.Center.xz, section.Center.xz);
                if (i > 0 && i < samples.Length - 1 && segmentLength < RailSegmentLength) continue;
                var left = section.Left;
                var right = section.Right;
                if (i > 0)
                {
                    distance += segmentLength;
                    RailSpan(previous.Left, left);
                    RailSpan(previous.Right, right);
                }
                if (distance >= nextPost || i == samples.Length - 1)
                {
                    Post(left, up * RailHeight);
                    Post(right, up * RailHeight);
                    nextPost = distance + PostSpacing;
                }
                previous = section;
            }
        }

        private void Post(float3 point, float3 up)
        {
            if (m_Rail == RailType.Rustic) Beam(point, point + up * 1.08f, 0.115f, Wood);
            else if (m_Rail != RailType.Parapet) Beam(point, point + up);
        }

        private void RailSpan(float3 a, float3 b)
        {
            var up = new float3(0, RailHeight, 0);
            if (m_Distant && m_Rail != RailType.Parapet)
            {
                Beam(a + up, b + up, 0.09f, m_Rail == RailType.Rustic ? Wood : Metal);
                return;
            }
            if (m_Rail == RailType.Rustic)
            {
                Beam(a + up, b + up, 0.125f, Wood, 0.09f);
                Beam(a + up * 0.51f, b + up * 0.51f, 0.072f, Wood, 0.18f);
                return;
            }
            if (m_Rail == RailType.Parapet)
            {
                // Vertical ends keep consecutive panels closed on a slope.
                var side = math.normalizesafe(math.cross(b - a, up)) * 0.08f;
                var low = up * -0.06f;
                var high = up * 0.94f;
                Quad(Piers, a + side + low, b + side + low, b + side + high, a + side + high, side);
                Quad(Piers, a - side + low, b - side + low, b - side + high, a - side + high, -side);
                Quad(Piers, a - side + low, a + side + low, a + side + high, a - side + high, a - b);
                Quad(Piers, b - side + low, b + side + low, b + side + high, b - side + high, b - a);
                Quad(Piers, a - side + low, a + side + low, b + side + low, b - side + low, -up);
                Beam(a + up * 0.96f, b + up * 0.96f, 0.19f, Metal, 0.09f);
                return;
            }
            Beam(a + up, b + up);
            if (m_Rail == RailType.Cross)
            {
                Beam(a + up * 0.21f, b + up * 0.21f, 0.044f);
                int n = math.max(1, (int)math.ceil(math.distance(a, b) / 1.35f));
                for (int i = 0; i < n; i++)
                {
                    var p = math.lerp(a, b, (float)i / n);
                    var q = math.lerp(a, b, (float)(i + 1) / n);
                    Beam(p + up * 0.21f, q + up, 0.038f);
                    Beam(p + up, q + up * 0.21f, 0.038f);
                }
            }
            else if (m_Rail == RailType.Slats)
            {
                for (int i = 1; i <= 4; i++)
                    Beam(a + up * (i * 0.2f), b + up * (i * 0.2f), 0.065f, Wood, 0.12f);
            }
            else if (m_Rail == RailType.Picket)
            {
                Beam(a + up * 0.2f, b + up * 0.2f, 0.04f);
                int count = (int)math.ceil(math.distance(a.xz, b.xz) / 0.18f);
                for (int i = 0; i < count; i++)
                {
                    var p = math.lerp(a, b, (i + 0.5f) / count);
                    Beam(p + up * 0.2f, p + up, 0.031f);
                }
            }
            else if (m_Rail == RailType.Cable)
            {
                for (int i = 1; i <= 4; i++)
                    Beam(a + up * (i * 0.2f), b + up * (i * 0.2f), 0.017f);
            }
            else Beam(a + up * 0.5f, b + up * 0.5f);
        }

        internal void AddSupport(int index, float ground, SupportType type)
        {
            float height = Seats[index].y - ground;
            if (type == SupportType.None || !math.isfinite(height) || height < 0.5f || height > 4096) return;
            float3 seat = Seats[index] - Origin;
            var up = new float3(0, 1, 0);
            var across = m_Across[index];
            var top = seat - up * 0.12f;
            var bottom = seat - up * (height + 0.32f);
            var material = type == SupportType.Steel ? Metal : type == SupportType.Trestle ? Wood : Piers;
            // The cap extends 5 cm into the underside of the deck.
            float spreadCap = math.clamp(m_Width * 0.36f, 0.92f, 2.8f);
            Beam(top - across * spreadCap, top + across * spreadCap, 0.34f, material, 0.34f);
            if (m_Distant)
            {
                Beam(bottom, top, type == SupportType.Pier ? 1f : 0.65f, material, 0.65f, across);
                return;
            }
            if (type == SupportType.Round)
            {
                Column(bottom, top, 0.42f, 0.36f);
                Column(bottom, bottom + up * 0.48f, 0.65f, 0.57f);
                Column(top - up * math.min(height * 0.48f, 0.54f), top, 0.38f, 0.73f);
                return;
            }
            if (type == SupportType.Fork)
            {
                var fork = top - up * math.min(height * 0.55f, 2.45f);
                Beam(bottom, fork + up * 0.14f, 0.55f, Piers, 0.52f, across);
                Beam(bottom, bottom + up * 0.42f, 0.9f, Piers, 0.84f, across);
                for (int side = -1; side <= 1; side += 2)
                    Beam(fork, top + across * (side * 0.86f), 0.44f, Piers, 0.32f);
                return;
            }
            if (type == SupportType.Trestle)
            {
                var foot = bottom + up * 0.42f;
                var spread = math.min(1.08f, 0.65f + height * 0.06f);
                for (int side = -1; side <= 1; side += 2)
                {
                    var pad = bottom + across * (spread * side);
                    Beam(pad, pad + up * 0.5f, 0.53f, Piers, 0.53f, across);
                    Beam(pad + up * 0.38f, top + across * (0.6f * side), 0.3f, Wood, 0.26f);
                }
                int levels = (int)math.ceil(height / 2.6f);
                for (int i = 0; i < levels; i++)
                {
                    float f = (float)i / levels, g = (float)(i + 1) / levels;
                    var p = math.lerp(foot, top, f);
                    var q = math.lerp(foot, top, g);
                    var leg = math.lerp(spread, 0.6f, f) * across;
                    var nextLeg = math.lerp(spread, 0.6f, g) * across;
                    Beam(p - leg, p + leg, 0.18f, Wood);
                    Beam(p - leg, q + nextLeg, 0.14f, Wood);
                    Beam(p + leg, q - nextLeg, 0.14f, Wood);
                }
                return;
            }
            if (type == SupportType.Pier)
            {
                Beam(bottom, top, 1.04f, Piers, 0.79f, across);
                Beam(bottom, bottom + up * 0.48f, 1.38f, Piers, 1.1f, across);
                Beam(top - up * math.min(height * 0.5f, 0.55f), top, 1.42f, Piers, 0.86f, across);
                return;
            }
            var offset = across * 0.75f;
            for (int side = -1; side <= 1; side += 2)
            {
                var basePoint = bottom + offset * side;
                Beam(basePoint, top + offset * side, 0.2f, Metal, 0.2f, across);
                Beam(basePoint, basePoint + up * 0.49f, 0.57f, Piers, 0.57f, across);
            }
            int bays = (int)math.ceil(height / 3f);
            for (int i = 0; i < bays; i++)
            {
                var lo = math.lerp(bottom + up * 0.43f, top, (float)i / bays);
                var hi = math.lerp(bottom + up * 0.43f, top, (float)(i + 1) / bays);
                Beam(lo - offset, hi + offset, 0.087f);
                Beam(lo + offset, hi - offset, 0.087f);
            }
        }

        private void Column(float3 bottom, float3 top, float footRadius, float capRadius)
        {
            const int sides = 20;
            var a = new float3(1, 0, 0);
            for (int j = 1; j <= sides; j++)
            {
                float angle = 2f * math.PI * j / sides;
                var b = new float3(math.cos(angle), 0, math.sin(angle));
                Quad(Piers, bottom + a * footRadius, bottom + b * footRadius,
                     top + b * capRadius, top + a * capRadius, a + b);
                int n = Vertices.Count;
                Vertices.Add(top);
                Vertices.Add(top + b * capRadius);
                Vertices.Add(top + a * capRadius);
                Piers.Add(n);
                Piers.Add(n + 1);
                Piers.Add(n + 2);
                a = b;
            }
        }

        private void Beam(float3 start, float3 end, float width = RailWidth, List<int> target = null,
                          float depth = 0, float3 verticalSide = default)
        {
            var axis = end - start;
            if (math.lengthsq(axis) < 0.000001f) return;
            var direction = math.normalize(axis);
            var fallback = math.normalizesafe(verticalSide, new float3(1, 0, 0));
            var side = math.normalizesafe(math.cross(direction, new float3(0, 1, 0)), fallback) * (width * 0.5f);
            var other = math.normalize(math.cross(direction, side)) * ((depth > 0 ? depth : width) * 0.5f);
            var indices = target ?? Metal;
            Quad(indices, start - side - other, end - side - other, end + side - other, start + side - other, -other);
            Quad(indices, start + side + other, end + side + other, end - side + other, start - side + other, other);
            Quad(indices, start - side + other, end - side + other, end - side - other, start - side - other, -side);
            Quad(indices, start + side - other, end + side - other, end + side + other, start + side + other, side);
            Quad(indices, start - side - other, start + side - other, start + side + other, start - side + other, -direction);
            Quad(indices, end - side + other, end + side + other, end + side - other, end - side - other, direction);
        }

        private void Quad(List<int> indices, float3 a, float3 b, float3 c, float3 d, float3 outward)
        {
            int i = Vertices.Count;
            if (math.dot(math.cross(b - a, c - a), outward) < 0) (b, d) = (d, b);
            Vertices.Add(a);
            Vertices.Add(b);
            Vertices.Add(c);
            Vertices.Add(d);
            indices.Add(i);
            indices.Add(i + 1);
            indices.Add(i + 2);
            indices.Add(i);
            indices.Add(i + 2);
            indices.Add(i + 3);
        }
    }
}




