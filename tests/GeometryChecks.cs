using System;
using System.Linq;
using Automatic_Stairs;
using Colossal.Mathematics;
using Unity.Mathematics;
using Game.Tools;

static class GeometryChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void Near(float value, float expected, string message, float tolerance = 0.0001f)
    {
        Check(math.abs(value - expected) < tolerance, $"{message}: {value} vs {expected}");
    }

    private static Bezier4x3 Line(float run, float rise)
    {
        var a = new float3(7120, 125, -6700);
        return new Bezier4x3(a, a + new float3(0, 1, run * 0.1f),
                             a + new float3(0, rise - 2, run * 0.8f), a + new float3(0, rise, run));
    }

    private static void CheckMesh(StairGeometry mesh)
    {
        Check(mesh != null && mesh.Vertices.Count > 0, "Missing mesh");
        Check(mesh.Vertices.All(v => math.all(math.isfinite(v))), "Bad position");
        foreach (var indices in new[] { mesh.Concrete, mesh.Metal, mesh.Trim, mesh.Piers, mesh.Wood }
            .Concat(mesh.Decor ?? Array.Empty<System.Collections.Generic.List<int>>())
            .Append(mesh.LandingTop ?? new System.Collections.Generic.List<int>()))
        {
            Check(indices.Count % 3 == 0 && indices.All(i => i >= 0 && i < mesh.Vertices.Count), "Invalid indices");
            for (int i = 0; i < indices.Count; i += 3)
            {
                var a = mesh.Vertices[indices[i]];
                var b = mesh.Vertices[indices[i+1]];
                var c = mesh.Vertices[indices[i+2]];
                Check(math.lengthsq(math.cross(b-a, c-a)) > 1e-14f, "Collapsed triangle");
            }
        }
    }

    private static void Flight(float run, float rise)
    {
        var line = Line(run, rise);
        var mesh = StairGeometry.Build(line, 4, 0.1f);
        var outline = StairGeometry.Build(line, 8, 0.1f).ClipOutline;
        int mid = outline.Length/4;
        Check(math.abs(math.distance(outline[mid],outline[outline.Length-1-mid])-7.95f)<0.002f, "Clip footprint width");
        CheckMesh(mesh);
        int n = mesh.Steps;
        Check(n > 0 && mesh.Trim.Count == n * 6, "One nosing per step");
        float pad = math.min(math.min(1.65f, run * 0.125f), 2 * StairGeometry.Riser * run / math.abs(rise));
        float depth = (run - 2 * pad) / n;
        float height = rise / n;
        Check(depth <= StairGeometry.Tread + 0.0001f && math.abs(height) <= StairGeometry.Riser + 0.0001f, "Step limits");
        for (int i = 0; i < n; i++)
        {
            // Combine the two top faces, one concrete and one trim.
            int top = mesh.Trim[i * 6] - (rise < 0 ? 4 : 0);
            var vertices = mesh.Vertices.GetRange(top, 8);
            Near(vertices.Max(p => p.z) - vertices.Min(p => p.z), depth, "Tread depth");
            Near(vertices.Min(p => p.z), pad + i * depth, "Tread station");
            Near(vertices.Max(p => p.x) - vertices.Min(p => p.x), 4, "Tread width");
            foreach (var v in vertices) Near(v.y, (rise > 0 ? i + 1 : i) * height, "Tread height");
            int face = rise > 0 ? top - 4 : top + 20;
            var riser = mesh.Vertices.GetRange(face, 4);
            Near(riser.Max(p => p.y) - riser.Min(p => p.y), math.abs(height), "Riser");
        }

        // Simulate a path changing both the vertical control handles and the junction cuts.
        line.b.y -= 9;
        line.c.y += 6;
        var start = new StairGeometry.Join(line.a.xz + new float2(-2, -1), line.a.xz + new float2(2, 1));
        var end = new StairGeometry.Join(line.d.xz + new float2(2, 2), line.d.xz + new float2(-2, -1));
        var connected = StairGeometry.Build(line, 4, 0.1f, start, end);
        CheckMesh(connected);
        Check(connected.Steps == n, "Junction changed step count");
        var joints = Enumerable.Range(0, mesh.Metal.Count / 6).Where(i =>
        {
            var strip = new[] { mesh.Vertices[mesh.Metal[i*6]], mesh.Vertices[mesh.Metal[i*6+1]],
                mesh.Vertices[mesh.Metal[i*6+2]], mesh.Vertices[mesh.Metal[i*6+5]] };
            return math.abs(strip.Max(p => p.z)-strip.Min(p => p.z)-0.018f) < 0.0001f &&
                   math.abs(strip.Max(p => p.y)-strip.Min(p => p.y)) < 0.0001f;
        }).ToArray();
        Check(joints.Length >= 2, "Missing landing joints");
        int firstJoint = joints[0] * 6;
        int flightVertices = mesh.Metal.Take(firstJoint).Max() + 1;
        foreach (int offset in joints.Take(2).Select(i => i * 6))
        {
            var strip = new[] { mesh.Vertices[mesh.Metal[offset]], mesh.Vertices[mesh.Metal[offset+1]],
                mesh.Vertices[mesh.Metal[offset+2]], mesh.Vertices[mesh.Metal[offset+5]] };
            Near(strip.Max(p => p.z) - strip.Min(p => p.z), 0.018f, "Landing joint");
            Near(strip.Max(p => p.y) - strip.Min(p => p.y), 0, "Landing slope");
        }
        Check(mesh.Vertices.Take(flightVertices).SequenceEqual(connected.Vertices.Take(flightVertices)),
              "Junction distorted flight or rails");
        Check(!mesh.Vertices.SequenceEqual(connected.Vertices), "Seams did not adapt");
        Console.WriteLine($"Pass: {run} m run, {rise} m rise, {n} identical steps, unchanged after joining");
    }

    private static void Corner(float degrees, bool atStart, bool reverse, bool branching)
    {
        var line = Line(24, atStart ? -6 : 6);
        var plain = StairGeometry.Build(line, 3, 0);
        var vertex = atStart ? line.a : line.d;
        float angle = math.radians(degrees);
        float2 side = new float2(math.cos(angle), math.sin(angle)) * 1.5f;
        var center = vertex.xz + new float2(0.76f, atStart ? -0.65f : 0.65f);
        var left = center - side;
        var right = center + side;
        var join = new StairGeometry.Join(reverse ? right : left, reverse ? left : right, !branching);
        var mesh = StairGeometry.Build(line, 3, 0, atStart ? join : default, atStart ? default : join);
        CheckMesh(mesh);
        foreach (var point in new[] { left, right })
        {
            var target = new float3(point.x - line.a.x, vertex.y - line.a.y, point.y - line.a.z);
            Check(mesh.Concrete.Any(i => math.distance(mesh.Vertices[i], target) < 0.001f), "Missing oblique corner");
            bool reached = mesh.Metal.Any(i => math.distance(mesh.Vertices[i], target + new float3(0, 1, 0)) < 0.05f);
            Check(reached != branching, "Rail missing at a continuation or blocking a branch");
        }
        Check(mesh.Steps == plain.Steps, "Landing modified the flight");
    }

    private static void LandingChecks()
    {
        foreach (float angle in new[] { -60f, -45f, -12f, 0f, 27f, 45f, 60f })
            foreach (bool start in new[] { true, false })
                foreach (bool reverse in new[] { true, false })
                    foreach (bool branch in new[] { true, false })
                        Corner(angle, start, reverse, branch);

        var line = Line(24, 7);
        // The inside corner of a steep turn lies behind the flight boundary.
        // Only the overlapping concrete is cut away. Both rails must still meet.
        var steep = Line(12, 10);
        var hook = new StairGeometry.Join(steep.d.xz + new float2(-0.6f, 1.8f),
                                         steep.d.xz + new float2(1.52f, -0.9f));
        var turn = StairGeometry.Build(steep, 3, 0, default, hook);
        CheckMesh(turn);
        foreach (var tip in new[] { hook.A, hook.B })
        {
            var target = new float3(tip.x - steep.a.x, 11, tip.y - steep.a.z);
            Check(turn.Metal.Any(i => math.distance(turn.Vertices[i], target) < 0.05f), "Clipped railing");
        }
        var shared = new StairGeometry.Join(line.d.xz + new float2(-1.5f, 0), line.d.xz + new float2(1.5f, 0));
        var lower = StairGeometry.Build(line, 3, 0, default, shared);
        var next = Line(24, 7);
        var delta = line.d - next.a;
        next.a += delta;
        next.b += delta;
        next.c += delta;
        next.d += delta;
        var upper = StairGeometry.Build(next, 3, 0, shared);
        foreach (var tip in new[] { shared.A, shared.B })
        {
            var target = new float3(tip.x, line.d.y + 1.028f, tip.y);
            foreach (var flight in new[] { lower, upper })
                Check(flight.Metal.Any(i => math.distance(flight.Origin + flight.Vertices[i], target) < 0.05f),
                      "Shared landing rail gap");
        }
        var overlap = new StairGeometry.Join(line.a.xz + new float2(-1.5f, 1.5f),
                                              line.a.xz + new float2(1.5f, 1.5f), false);
        var cross = StairGeometry.Build(line, 3, 0, overlap);
        CheckMesh(cross);
        Check(cross.Vertices.Min(v => v.z) > 1, "Slab extends onto through path");
        var invalid = new StairGeometry.Join(new float2(float.NaN), new float2(float.PositiveInfinity));
        CheckMesh(StairGeometry.Build(line, 3, 0, invalid, invalid));

        foreach (float start in new[] { 9.6f, 10f, 10.6f })
        {
            var profile = new Bezier4x3(new float3(0, start, 0), new float3(1, 11, 1),
                                        new float3(2, 10.5f, 2), new float3(3, 10.2f, 3));
            var original = profile;
            JunctionProfile.MeetLanding(ref profile, 10);
            Check(original.xz.Equals(profile.xz) && original.a.Equals(profile.a), "Shifted path");
            Near(profile.d.y, 10, "Seam height");
            Near(profile.c.y, 10, "Seam slope");
            for (int i = 0; i <= 100; i++)
            {
                float y = MathUtils.Position(profile, i / 100f).y;
                Check(y <= math.max(start,10) + 0.0001f && y >= math.min(start,10) - 0.0001f, "Junction overshoot");
            }
        }
        Console.WriteLine("Pass: 56 corner and rail configurations, steep turn, split stair, overlapping path, bad seam, junction heights");
    }

    private static void PlacementChecks()
    {
        Check(JunctionProfile.IncludeNeighbor(false, false, true, false), "Hidden permanent path was lost");
        Check(!JunctionProfile.IncludeNeighbor(false, true, false, false), "Preview counted twice");
        Check(!JunctionProfile.IncludeNeighbor(true, false, true, false), "Preview counted original");
        Check(JunctionProfile.IncludeNeighbor(true, true, false, false), "Missing preview");
        Check(!JunctionProfile.IncludeNeighbor(true, true, false, true), "Deleted preview");

        foreach (bool end in new[] { false, true })
        {
            var route = Line(15.2f, end ? 12.3f : -12.3f);
            float3 crest = end ? route.d : route.a;
            float3 foot = end ? route.a : route.d;
            float sign = end ? 1 : -1;
            var top = new StairGeometry.Join(crest.xz + new float2(-1.5f, sign * 2.7f),
                                             crest.xz + new float2(1.5f, sign * 2.7f));
            var bottom = new StairGeometry.Join(foot.xz - new float2(-1.5f, sign * 0.25f),
                                                foot.xz - new float2(1.5f, sign * 0.25f));
            var withBase = StairGeometry.Build(route, 3, 0, end ? bottom : top, end ? top : bottom);
            var withoutBase = StairGeometry.Build(route, 3, 0, end ? default : top, end ? top : default);
            CheckMesh(withBase);
            CheckMesh(withoutBase);
            var upper = withBase.Vertices.Where(v => v.y + route.a.y > crest.y - 1);
            Check(upper.SequenceEqual(withoutBase.Vertices.Where(v => v.y + route.a.y > crest.y - 1)),
                  "Base changed the upper landing");
            foreach (var tip in new[] { top.A, top.B })
                Check(withBase.Concrete.Any(i => math.distance(tip, (withBase.Vertices[i] + withBase.Origin).xz) < 0.001f),
                      "Upper landing did not reach bridge");

            var approach = new Bezier4x3(new float3(0, 3, 0), new float3(1, 3, 1),
                                         new float3(2, 3, 2), new float3(3, 3, 3));
            if (end) { approach.c.y = 3.35f; approach.d.y = 3.5f; }
            else { approach.a.y = 3.5f; approach.b.y = 3.35f; }
            var horizontal = approach.xz;
            JunctionProfile.LevelApproach(ref approach, end, 3);
            Check(approach.xz.Equals(horizontal) && math.all(approach.y.abcd == 3), "Path kicked up");
            var lip = new Bezier4x3(new float3(0,3,4), new float3(1,3,2),
                                    new float3(2,3.2f,-0.2f), new float3(3,3.4f,-0.8f));
            JunctionProfile.MeetLanding(ref lip, 3, true);
            JunctionProfile.KeepClear(ref lip, float2.zero, new float2(0,1));
            Near(lip.d.z, -0.05f, "Path overlaps last step");
            Check(math.all(lip.y.abcd == 3), "Raised node");
            var fitted = lip;
            JunctionProfile.KeepClear(ref lip, float2.zero, new float2(0,1));
            Near(math.distance(lip.d, fitted.d), 0, "Repeated placement drift");
        }
        Console.WriteLine("Pass: hidden, preview and permanent connections, base removal, 81% grade both ways, approach and overlap");
    }

    private static void DesignChecks()
    {
        int Triangles(StairGeometry g) => (g.Concrete.Count+g.Trim.Count+g.Metal.Count+g.Piers.Count+g.Wood.Count+
            (g.Decor?.Sum(f=>f.Count) ?? 0))/3;
        foreach (float slope in new[]{0f,10f,-10f})
        foreach (float width in new[]{2f,3.5f,4f,8f})
        for (int f=0; f<=3; f++)
        for (int l=0; l<=3; l++)
        {
            var mesh=StairGeometry.Build(Line(40,slope),width,0,shift:0.25f,furniture:f,lighting:l);
            CheckMesh(mesh);
            bool ok=slope==0 && width>=4;
            Check((mesh.Benches>0)==(ok && (f==1||f==3)), "Bench eligibility");
            Check((mesh.Planters>0)==(ok && f>=2), "Planter eligibility");
            Check((mesh.Lamps!=null)==(l!=0) && width-2*mesh.Reserve>=1.6f,"Light or walkway clearance");
            var deck = new StairStyle();
            deck.Resize((int)((width-2)*2),0);
            float lane = deck.FurnishedWidth(3,mesh.Reserve);
            Check(lane >= 1.6f && lane <= width-2*mesh.Reserve,"Pedestrian lane outside clear deck");
        }
        foreach (float height in new[]{0f,10f})
        {
            var near = StairGeometry.Build(Line(40,height),6,0,rail:RailType.Picket,furniture:3,lighting:2);
            var far = StairGeometry.Build(Line(40,height),6,0,rail:RailType.Picket,furniture:3,lighting:2,distant:true);
            CheckMesh(far);
            Check(near.Planters==far.Planters && near.Benches==far.Benches &&
                near.Lamps.Count==far.Lamps.Count && far.Decor[4].Count>0,"Distant decorations missing");
            if (height==0) Check(far.Planters>0 && far.Benches>0 && far.Decor[1].Count>0 &&
                far.Decor[2].Count>0,"Distant furniture geometry missing");
            Check(far.ClipOutline[0].Equals(near.ClipOutline[0]) && far.Seats.Length==near.Seats.Length,"LOD landing or supports");
            Check(Triangles(far)*3 < Triangles(near),"LOD budget");
            Console.WriteLine($"40 m run / {height} m rise, picket rail and lanterns: {Triangles(near)} near, {Triangles(far)} distant triangles");
        }
        Check(StairGeometry.Build(Line(5,0),6,0,furniture:3).Benches==0,"Short deck furniture");
        Near(JunctionProfile.RailRun(12), 4.5f, "Room for path rail posts");
        Near(JunctionProfile.RailSetback(8,12),0.656f,"Wide end panel");
        Near(JunctionProfile.RailSetback(8,0.9f),0,"Short arm");
        var run = Line(32,10);
        var corner = run.d.xz - new float2(0,2);
        var cut = new float2(4.746f,0);
        var post = new float2(4.09f,0);
        var opening = new StairGeometry.Join(corner-cut,corner+cut,true,run.d.xz,repair:true,
            posts:new float4(corner-post,corner+post));
        foreach (var flight in new[]{StairGeometry.Build(run,8,0,default,opening),
            StairGeometry.Build(new Bezier4x3(run.d,run.c,run.b,run.a),8,0,opening)})
        {
            CheckMesh(flight);
            Check(flight.Metal.All(i=>math.abs((flight.Vertices[i]+flight.Origin).x-run.d.x)<4.2f),
                "Stair rails followed the path cut");
        }
        Check(JunctionProfile.RailRun(2) < 1.7f, "Short path clearance");
        Check(JunctionProfile.ClipHeight(-5) < 0, "Elevated span should have no terrain mask");
        Near(JunctionProfile.ClipHeight(-0.02f), 0, "Ground contact uses native margin");
        Near(JunctionProfile.ClipHeight(1.7f), 1.7f, "Hillside mask height");
        var random = new System.Random(671);
        var destination = new StairStyle();
        destination.Resize(12,1);
        destination.Select(8,0);
        var legacy = new StairStyle();
        legacy.Select(1,7);
        Check(destination.PasteDesign(legacy.CopyDesign()) && destination.DeckMap == 7 &&
            destination.RailMap == -1 && destination.SupportMap == -1,"Legacy clipboard");
        foreach (var bad in new[]{ null,"", "hello", "AdvancedStairways-v1-000000FFFFFF",
            "AdvancedStairways-v1-000200000000", "AdvancedStairways-v1-000130000000" })
        {
            var key = destination.Key;
            Check(!destination.PasteDesign(bad) && destination.Key == key,"Invalid design changed staircase");
        }
        var randomized = new StairStyle();
        randomized.Select(8,0);
        for (int i=0;i<1000;i++)
        {
            randomized.Resize(2, 0);
            Check(randomized.Resize(i % 13, i % 3), "Set test dimensions");
            var before = randomized;
            randomized.Randomize(random);
            var direct = destination.WithDesignFrom(randomized);
            var original = destination;
            Check(destination.PasteDesign(randomized.CopyDesign()) && destination.Rail == randomized.Rail &&
                destination.Support == randomized.Support && destination.SupportSpacing == randomized.SupportSpacing &&
                destination.Finishes == randomized.Finishes && destination.Repair && destination.Width == 8 &&
                destination.Shift == -2.5f && destination.Side == 1,"Clipboard transfer");
            Check(direct.Key == destination.Key, "Connected design differs from clipboard");
            Check(direct.WithDesignFrom(randomized).Key == direct.Key, "Repeated apply changed a matching design");
            Check(direct.WithDesignFrom(original).Key == original.Key, "Connected revert lost original design");
            Check(randomized.Width == before.Width && randomized.Side == before.Side &&
                randomized.Shift == before.Shift, "Randomize changed stair footprint");
            Check(randomized.Repair && randomized.Width >= 2 && randomized.Width <= 8 &&
                randomized.SupportMap >= 0 && randomized.RailMap >= 0 && randomized.DeckMap < 160 &&
                (int)randomized.Rail < 8 && (int)randomized.Support < 6 &&
                randomized.SupportSpacing <= 40 && randomized.Side <= 2, "Randomized settings");
        }
        var path = Line(30,0); path.b.y = path.c.y = path.a.y;
        foreach (bool end in new[] { false, true })
        {
            var body = new Game.Net.Segment { m_Left = path, m_Right = path };
            var node = new Game.Net.EdgeNodeGeometry { m_Left = body, m_Right = body, m_Middle = path };
            var delta = new float2(2.5f, -1);
            JunctionProfile.MovePathSection(ref body, end, ref node, delta);
            foreach (var c in new[] {node.m_Left.m_Left,node.m_Left.m_Right,node.m_Right.m_Left,node.m_Right.m_Right,node.m_Middle})
                Check(c.a.xz.Equals(path.a.xz + delta) && c.d.Equals(path.d), "Split junction cut");
            foreach (var c in new[] {body.m_Left,body.m_Right})
                Check(end ? c.d.xz.Equals(path.d.xz + delta) && c.a.Equals(path.a)
                          : c.a.xz.Equals(path.a.xz + delta) && c.d.Equals(path.d), "Split path cut");
            JunctionProfile.MovePathSection(ref body, end, ref node, -delta);
            Check(node.m_Right.m_Right.a.Equals(path.a) && body.m_Left.d.Equals(path.d), "Shrink drift");
        }
        var point = path.a + new float3(2.5f,0,15);
        Check(JunctionProfile.NearLanding(path,point,new float2(1,0),3.4f,out var t) &&
              math.abs(t-0.5f)<0.1f,"Missed offset stair node");
        Check(!JunctionProfile.NearLanding(path,point+new float3(0,2,0),new float2(1,0),3.4f,out _),"Wrong level");
        Check(!JunctionProfile.NearLanding(path,point,new float2(0,1),3.4f,out _),"Parallel path");
        foreach(float shift in new[]{-2.5f,0f,2.5f})
        {
            float2 axis = new float2(0,1);
            var a = JunctionProfile.Opening(0,axis,new float2(-2,1.5f),new float2(-1,0),-1,shift,8);
            var b = JunctionProfile.Opening(0,axis,new float2(2,1.5f),new float2(1,0),1,shift,8);
            Near(b.x-a.x,8.18f,"Widened rail gap");
            Near((b.x+a.x)/2,shift,"Asymmetric rail gap");
        }
        var maps = new StairStyle();
        maps.Resize(12,1);
        for (int i=1; i<=160; i++) {
            maps.Select(9,i);
            maps.Select(10,161-i);
            maps.Select(11,i%160+1);
            Check(maps.DeckMap==i-1 && maps.RailMap==160-i && maps.SupportMap==i%160 && maps.Width==8, "Finish packing");
        }
        var selection = new StairStyle();
        var codes = new System.Collections.Generic.HashSet<int>();
        foreach (var rail in Enum.GetValues<RailType>())
        foreach (var finish in Enum.GetValues<FinishType>())
        foreach (var support in Enum.GetValues<SupportType>())
        {
            selection.Select(0, (int)rail);
            selection.Select(1, (int)finish);
            selection.Select(2, (int)support);
            Check(codes.Add(selection.Value), "Style code collision");
            var saved = selection;
            selection.Select(0, 0);
            selection.Select(1, 0);
            selection.Select(2, 0);
            Check(saved.Rail == rail && saved.Support == support && saved.Finish == finish, "Style changed after placement");
            foreach (float rise in new[] { -10f, 20f })
            {
                int top = rise > 0 ? 1 : 0;
                var mesh = StairGeometry.Build(Line(40, rise), 3, 0, rail: rail);
                var seat = mesh.Seats[top] - mesh.Origin;
                Near(seat.y, math.max(0, rise) - 0.25f, "Wrong soffit", 0.0002f);
                Check((mesh.Metal.Count + mesh.Wood.Count == 12) == (rail == RailType.None), "Rail choice ignored");
                int n = mesh.Vertices.Count;
                mesh.AddSupport(1 - top, mesh.Seats[1 - top].y + 0.2f, support);
                Check(mesh.Vertices.Count == n, "Buried support");
                float ground = mesh.Seats[top].y - math.abs(rise);
                mesh.AddSupport(top, ground, support);
                CheckMesh(mesh);
                if (support == SupportType.None) Check(n == mesh.Vertices.Count, "Support not disabled");
                else
                {
                    var added = mesh.Vertices.Skip(n);
                    Check(added.Max(p => p.y) > seat.y && added.Max(p => p.y) < seat.y + 0.25f, "Cap misses deck");
                    Check(added.Min(p => p.y) + mesh.Origin.y < ground, "Floating base");
                }
            }
        }
        Check(codes.Count == 384, "Missing styles");
        foreach (int code in codes)
        {
            var style = new StairStyle { Value = code };
            if ((int)style.Rail < 4 && (int)style.Finish < 3 && (int)style.Support < 3)
                Check(code == ((int)style.Rail | (int)style.Finish << 2 | (int)style.Support << 4), "Legacy code changed");
            Near(style.Width, 3, "Original width");
            for (int width = 0; width <= 12; width++)
            {
                style.Select(4, width);
                Check((style.Value & 511) == code && style.WidthIndex == width, "Width corrupted style");
            }
        }
        Console.WriteLine("Pass: 384 styles in both directions, support contact, 13 widths, original codes");
    }

    private static void LaneHeightChecks()
    {
        var route = Line(24, 6);
        var edgeDelta = new float2(0, 0.5f);
        var target = StairLaneHeight.BuildTarget(route, edgeDelta, 0.3f, new float2(0.1f, 0));
        Near(target.x, route.a.y + 0.428f, "Rendered stair start surface");
        Near(target.w, route.a.y + 3.378f, "Rendered stair end surface");

        var native = route;
        native.a.y -= 1;
        native.b.y -= 1;
        native.c.y -= 1;
        native.d.y -= 1;
        var height = new StairLaneHeight();
        Check(height.Fit(ref native, target, false), "Lane below the rendered stair surface was not raised");
        float4 applied = height.AppliedY;
        Check(!height.Fit(ref native, target, true), "Repeated lane update drifted");
        Near(native.a.y, applied.x, "Stable start lane height");
        Near(native.d.y, applied.w, "Stable end lane height");

        var regenerated = route;
        regenerated.a.y += 1;
        regenerated.d.y += 1;
        var newTarget = StairLaneHeight.BuildTarget(regenerated, edgeDelta, 0.3f, new float2(0.1f, 0));
        native = regenerated;
        native.a.y -= 2;
        native.b.y -= 2;
        native.c.y -= 2;
        native.d.y -= 2;
        Check(height.Fit(ref native, newTarget, true), "Regenerated lane curve was not raised to the new route");
        Near(native.a.y, newTarget.x, "Regenerated lane start target");
        height.Restore(ref native);
        Near(native.a.y, regenerated.a.y - 2, "Restored lane start");
        Near(native.d.y, regenerated.d.y - 2, "Restored lane end");

        var reversed = StairLaneHeight.BuildTarget(route, new float2(1, 0.5f), 0.3f, new float2(0.1f, 0));
        Near(reversed.x, route.d.y + 0.328f, "Reversed lane start target");
        Near(reversed.w, route.a.y + 3.378f, "Reversed lane end target");

        var approach = Line(4, 0);
        var approachHeight = new StairLaneHeight();
        float desired = approach.a.y + 0.45f;
        Check(approachHeight.FitEndpoints(ref approach, true, false, desired, 0, false), "Junction stair endpoint not raised");
        Near(approach.a.y, desired, "Junction start height");
        Near(approach.b.y, desired + (Line(4, 0).b.y - Line(4, 0).a.y), "Junction tangent preserved");
        Check(!approachHeight.FitEndpoints(ref approach, true, false, desired, 0, true), "Repeated junction fit drifted");
        approachHeight.FitEndpoints(ref approach, false, true, 0, desired + 0.2f, true);
        Near(approach.d.y, desired + 0.2f, "Junction end height");
        Check(approachHeight.RestoreEndpoints(ref approach, true, false), "First junction end did not reset");
        Near(approach.a.y, Line(4, 0).a.y, "Junction start restored");
        Near(approach.d.y, desired + 0.2f, "Restoring one end changed its neighbour");
        Check(!approachHeight.RestoreEndpoints(ref approach, true, false), "Repeated junction cleanup drifted");
        approachHeight.RestoreEndpoints(ref approach, false, true);
        Near(approach.d.y, Line(4, 0).d.y, "Junction end restored");
        Near(approach.c.y, Line(4, 0).c.y, "Junction end tangent restored");
        Console.WriteLine("Pass: rendered pedestrian height profile, regenerated lanes, junction seams, reversal and restoration");
    }

    private static void EditChecks()
    {
        var line = Line(40, 10);
        foreach (int side in new[] { 1, 2 })
        {
            var design = new StairStyle();
            design.Select(6,side);
            design.Select(4,12);
            design.Select(5,4);
            design.Select(8,0);
            Check(design.Repair && design.Width == 8 && design.SupportSpacing == 10 && design.Side == side, "Packed edit");
            var deck = StairGeometry.Build(line, 8, 0, shift: design.Shift);
            Near(deck.LeftGrip.x-line.a.x, side == 1 ? -6.5f : -1.5f, "Left edge");
            Near(deck.RightGrip.x-line.a.x, side == 2 ? 6.5f : 1.5f, "Right edge");
            var lane = new StairLaneShift();
            var path = line;
            var offset = new float2(design.Shift,0);
            Check(lane.Fit(ref path, true, false, offset, default), "Approach stayed put");
            Check(!lane.Fit(ref path, true, false, offset, default), "Cumulative drift");
            Check(path.d.Equals(line.d), "Moved far end");
            lane.Fit(ref path,true,false,default,default);
            Check(path.Equals(line), "Lane restore");
            design.Select(6,0);
            Check(design.Shift == 0 && design.Repair && design.Width == 8, "Recenter failed");
            var seam = new StairGeometry.Join(line.d.xz + new float2(-1.5f,-2), line.d.xz + new float2(1.5f,0), repair:true);
            var fixedDeck = StairGeometry.Build(line,8,0,endJoin:seam,shift:offset.x);
            CheckMesh(fixedDeck);
            Check(fixedDeck.Concrete.Any(i => fixedDeck.Vertices[i].z > 40.05f), "Missing seam overlap");
        }
        Console.WriteLine("Pass: pinned edge resize, independent lane endpoints, repair and restore");
    }

    private static void TurnChecks()
    {
        var bridgeCurve = Line(24,0);
        var finish = new StairGeometry.DeckFinish(83,bridgeCurve);
        foreach (bool reversed in new[]{false,true})
        foreach (bool distant in new[]{false,true})
        {
            var p = bridgeCurve.d;
            var q = p + new float3(20,-5,0);
            var join = StairGeometry.FittedTurn(p.xz,new float2(1,0),new float2(0,-1),3,0,7.5f,2.25f);
            var painted = new StairGeometry.Join(join.A,join.B,cornerPad:join.CornerPad,bridge:finish);
            var flight = reversed ? new Bezier4x3(q,math.lerp(q,p,0.33f),math.lerp(q,p,0.67f),p) :
                new Bezier4x3(p,math.lerp(p,q,0.33f),math.lerp(p,q,0.67f),q);
            var g = StairGeometry.Build(flight,3,0,reversed?default:painted,reversed?painted:default,distant:distant);
            CheckMesh(g);
            Check(g.LandingTop?.Count==6 && g.LandingFinish.Map==83,"Missing deck texture");
            foreach (var i in g.LandingTop)
            {
                var v = g.Vertices[i];
                float2 uv = g.LandingFinish.UV(g.Origin.xz,v.xz);
                Check(math.distance(uv,((g.Origin.xz-bridgeCurve.a.xz)+v.xz)*0.5f)<0.0001f,"Deck UV mismatch");
                Check(!g.Concrete.Contains(i),"Duplicate landing");
            }
        }
        foreach (float width in new[]{3f, 5f, 7.5f, 8f})
        foreach (int side in new[]{-1, 1})
        foreach (int turn in new[]{-1, 1})
        {
            float shift = side * (width-3)*0.5f;
            float2 axis = new float2(0,1), stairs = new float2(turn,0), end = axis*24;
            var startJoin = StairGeometry.FittedTurn(0,axis,stairs,width,shift,3,0);
            var endJoin = StairGeometry.FittedTurn(end,-axis,stairs,width,-shift,3,0);
            var adjacent = StairGeometry.FittedTurn(0,stairs,axis,3,0,width,shift);
            Check(startJoin.A.Equals(adjacent.B) && startJoin.B.Equals(adjacent.A),"Different shared corners");
            var deck = StairGeometry.Build(new Bezier4x3(0,new float3(0,0,8),new float3(0,0,16),new float3(0,0,24)),
                width,0,startJoin,endJoin,shift:shift);
            CheckMesh(deck);
            foreach (var i in deck.Concrete)
                Near(math.abs(deck.Vertices[i].x-shift),width*0.5f,"Bridge end tapered");
            var step = new float3(turn*10,-5,0);
            var flight = StairGeometry.Build(new Bezier4x3(0,step/3,step*2/3,step),3,0,adjacent);
            CheckMesh(flight);
            foreach (var i in flight.Concrete) Near(math.abs(flight.Vertices[i].z),1.5f,"Stair width changed");
            foreach (var corner in new[]{startJoin.A,startJoin.B})
                Check(flight.Concrete.Any(i=>math.distance(flight.Vertices[i].xz,corner)<0.001f),"Detached corner");
        }
        foreach (float width in new[] {3f, 5f, 8f})
        foreach (float angle in new[] {-120f, -90f, -60f, 60f, 90f, 120f})
        {
            var a = new float2(0, 1);
            var b = new float2(math.sin(math.radians(angle)), math.cos(math.radians(angle)));
            var first = StairGeometry.SharedJoin(0, a, b, width);
            var second = StairGeometry.SharedJoin(0, b, a, width);
            Check(first.A.Equals(second.B) && first.B.Equals(second.A), "Mismatched turn corners");
            Near(math.abs(first.A.x), width / 2, "Rail moved sideways");
            foreach (bool bridge in new[] {false, true})
            {
                var axis = bridge ? b : a;
                var d = new float3(axis.x * 24, bridge ? 0 : -6, axis.y * 24);
                var curve = new Bezier4x3(0, d / 3, d * (2f / 3), d);
                var mesh = StairGeometry.Build(curve, width, 0, bridge ? second : first,
                    rail: RailType.Picket, supportSpacing: 4);
                CheckMesh(mesh);
                var normal = math.normalize(bridge ? b - a : a - b);
                foreach (var i in mesh.Concrete)
                    Check(math.dot(mesh.Vertices[i].xz, normal) >= -0.002f, "Deck crossed seam");
                foreach (var i in mesh.Metal)
                    Check(math.dot(mesh.Vertices[i].xz, normal) >= -0.05f, "Rail crossed seam");
            }
        }
        Console.WriteLine("Pass: two-sided stair to bridge turns, 3-8 m, deck and rail overlap");
    }

    private static void PerimeterChecks()
    {
        var node = new float2(-1621.138f,356.4924f);
        var axis = math.normalize(new float2(41.997f,-0.526f));
        // Existing 8 m path ended 1.95 m behind the node in the reported turn.
        var offset = new float2(-1623.088f,356.5168f)-node;
        foreach (var degrees in new[]{-145,-120,-90,-65,-45,-30,30,45,65,90,120,145,0})
        foreach (bool reverse in new[]{false,true})
        foreach (bool distant in new[]{false,true})
        {
            int count = degrees == 0 ? 6 : 2;
            var arms = Enumerable.Range(0,count).Select(i=>{
                float angle = math.radians(count==2 ? degrees*i : i*60);
                var dir = math.cos(angle)*axis + math.sin(angle)*new float2(axis.y,-axis.x);
                return new StairGeometry.JunctionArm(dir,8,0,i==0 ? offset : default);
            }).ToArray();
            var meshes = new StairGeometry[count];
            var corners = new System.Collections.Generic.List<float2>();
            for (int i=0;i<count;i++)
            {
                var arm=arms[i];
                StairGeometry.Join join;
                if (count==2) join=StairGeometry.TurnLanding(node,arm,arms[1-i],null);
                else Check(StairGeometry.TryFan(node,arms.Skip(i).Concat(arms.Take(i)).ToList(),out join),"Fan failed");
                var start=node+(i==0 ? offset : default);
                var end=node+arm.Axis*(degrees==-90 ? 6 : 32);
                float Depth(float2 p)=>math.dot(p-start,arm.Axis);
                Check(join.CornerPad>math.max(Depth(join.A),Depth(join.B))+0.6f,"Not enough room for rounded corner");
                bool backwards=reverse^(i==0);
                float3 a=new float3(start.x,0,start.y), b=new float3(end.x,0,end.y);
                if(backwards) (a,b)=(b,a);
                var route=new Bezier4x3(a,math.lerp(a,b,1f/3),math.lerp(a,b,2f/3),b);
                var mesh=meshes[i]=StairGeometry.Build(route,8,0,backwards?default:join,backwards?join:default,distant:distant);
                CheckMesh(mesh);
                foreach (int k in mesh.Metal)
                {
                    var v=(mesh.Origin+mesh.Vertices[k]).xz;
                    float2 corner=math.dot(v-node,arm.Right)>0 ?
                        (count==2 ? join.A : join.B) : (count==2 ? join.B : join.A);
                    Check(Depth(v)>=Depth(corner)-0.07f,"Rail doubles back across the walkway");
                }
                var bends=join.Bends.Value;
                foreach (var corner in new[]{join.A+(arm.Axis+bends.xy)*0.15f, join.B+(arm.Axis+bends.zw)*0.15f})
                {
                    corners.Add(corner);
                    Check(mesh.Concrete.Any(k=>math.distance((mesh.Origin+mesh.Vertices[k]).xz,corner)<0.002f),"Deck misses bend");
                }
            }
            foreach (var c in corners)
            {
                Check(corners.Count(p=>math.distance(p,c)<0.002f)==2,"Unmatched fence end");
                int caps=meshes.Sum(m=>m.Metal.Count(k=>math.distance((m.Origin+m.Vertices[k]).xz,c)<0.045f &&
                    math.abs(m.Vertices[k].y)<0.001f));
                Check(caps==18,"Duplicate or missing corner post");
            }
        }
        Console.WriteLine("Pass: offset turns from 30 to 145 degrees, short links and six-way junctions in both directions and LODs");
    }

    private static void TeeChecks()
    {
        var node = new float2(-879.7427f, 271.4031f);
        // The oblique, 8 m wide three-way junction in the placement log.
        var a = new StairGeometry.JunctionArm(new float2(-913.1208f,242.6576f)-node,8,0);
        var b = new StairGeometry.JunctionArm(new float2(-840.3785f,305.3039f)-node,8,0);
        var c = new StairGeometry.JunctionArm(new float2(-922.705f,310.0088f)-node,8,0);
        Check(StairGeometry.TryTee(node,a,c,b,out var first),"Logged west arm");
        Check(StairGeometry.TryTee(node,b,a,c,out var second),"Logged east arm");
        Check(StairGeometry.TryTee(node,c,a,b,out var mouth),"Logged branch");
        Check(first.A.Equals(mouth.A) && second.A.Equals(mouth.B) && first.B.Equals(second.B),
            "Logged 8 m deck does not share posts");
        Near(math.abs(math.dot(c.Right,mouth.A-mouth.B)),8,"Logged opening width",0.0002f);
        Near(math.abs(math.dot(a.Right,mouth.A-node)),4,"Logged lip",0.0002f);
        foreach (float width in new[]{2f, 3f, 8f})
        foreach (float deck in new[]{3f, 8f})
        foreach (int sign in new[]{-1,1})
        foreach (float angle in new[]{0f, 0.14f, -0.42f})
        {
            float mainShift = (deck - 3f) * 0.5f;
            float offset = sign * (width - 2) * 0.4f;
            var left = new StairGeometry.JunctionArm(new float2(-1,0), deck, mainShift);
            var right = new StairGeometry.JunctionArm(new float2(1,0), deck, -mainShift);
            var branch = new StairGeometry.JunctionArm(new float2(math.sin(angle), sign*math.cos(angle)), width, offset);
            Check(StairGeometry.TryTee(node,left,right,branch,out var l),"Left tee");
            Check(StairGeometry.TryTee(node,right,branch,left,out var r),"Right tee");
            Check(StairGeometry.TryTee(node,branch,left,right,out var s),"Branch tee");
            Check(l.B.Equals(r.B) && l.Center.Value.Equals(r.Center.Value),"Disconnected rear rail or fill");
            Check(l.A.Equals(s.A) && r.A.Equals(s.B),"Detached mouth");
            float lip = mainShift + sign * deck/2;
            Near(l.A.y - node.y,lip,"Left branch enters middle");
            Near(r.A.y - node.y,lip,"Right branch enters middle");
            Near(l.B.y - node.y,mainShift - sign*deck/2,"Rear notch");
            Near(math.abs(math.dot(s.A - s.B,branch.Right)),width,"Lost opening width");
            foreach (bool distant in new[]{false,true})
            foreach (bool reverse in new[]{false,true})
            {
                StairGeometry Build(StairGeometry.JunctionArm arm, StairGeometry.Join join, float rise)
                {
                    var p = new float3(node.x,522,node.y);
                    var q = p + new float3(32*arm.Axis.x,rise,32*arm.Axis.y);
                    if(reverse) (p,q)=(q,p);
                    var curve = new Bezier4x3(p, math.lerp(p,q,1f/3), math.lerp(p,q,2f/3), q);
                    var mesh = StairGeometry.Build(curve,arm.Width,0,reverse?default:join,reverse?join:default,
                        shift:reverse?-arm.Shift:arm.Shift,distant:distant);
                    CheckMesh(mesh);
                    return mesh;
                }
                var west=Build(left,l,0);
                var east=Build(right,r,0);
                foreach (var main in new[]{west,east})
                foreach (int i in main.Metal) {
                    var v = (main.Origin + main.Vertices[i]).xz - node;
                    if (math.abs(v.y-lip)<0.1f)
                        Check(math.abs(math.dot(v,branch.Right)-offset)>width/2-0.06f,"Rail across mouth");
                }
                if (angle==0)
                {
                    // Every vertical ray through the old V-notch must hit deck.
                    for (float x=-4.75f;x<5;x+=0.5f)
                    for (float z=-deck/2+0.11f;z<deck/2;z+=0.48f)
                    {
                        var eye=new float3(node.x+x,524,node.y+mainShift+z);
                        float distance=5;
                        Check(west.Pick(eye,new float3(0,-1,0),ref distance) ||
                              east.Pick(eye,new float3(0,-1,0),ref distance),"Gap across deck");
                    }
                }
                foreach (float rise in new[]{0f,-24f})
                {
                    var mesh = Build(branch,s,rise);
                    if(rise!=0) Check(mesh.Steps>=141,"Missing steep steps");
                    foreach(int i in mesh.Metal)
                        Check(sign*((mesh.Origin+mesh.Vertices[i]).z-node.y-lip)>-0.06f,"Rail overshoots deck edge");
                }
            }
        }
        var road = new Bezier4x3(new float3(-30,0,0),new float3(-10,0,0),new float3(10,0,0),new float3(30,0,0));
        Check(JunctionProfile.BlocksFooting(road,16,new float3(0,9,0),0),"Road centre column");
        Check(JunctionProfile.BlocksFooting(road,16,new float3(3,9,9),0),"Footing clips road");
        Check(!JunctionProfile.BlocksFooting(road,16,new float3(3,9,10),0),"Roadside pier removed");
        Check(!JunctionProfile.BlocksFooting(road,16,new float3(3,9,0),6),"Tunnel affected pier");
        Check(!JunctionProfile.BlocksFooting(road,16,new float3(3,-6,0),-12),"Overpass affected pier");
        Console.WriteLine("Pass: bridge tees, rear coverage, rail openings, 2–8 m offsets, steep flights, both LODs, road footings");
    }

    private static void OffsetJunctionChecks()
    {
        // The two through curves ended 0.848 m away from the game's node.
        // The south-west branch was added first, then the opposite branch.
        var p = new float3(-1167.392f,522.6016f,51.73897f);
        var old = new float3(-1167.818f,522.6016f,52.47228f);
        var starts = new[]{old,old,p,new float3(p.x,p.y,51.73902f)};
        var ends = new[]{
            new float3(-1187.924f,522.5703f,87.05198f),
            new float3(-1147.713f,522.6328f,17.89261f),
            new float3(-1208.888f,522.6953f,27.61203f),
            new float3(-1150.742f,522.6328f,61.4197f)
        };
        foreach(int count in new[]{3,4})
        foreach(float branchWidth in new[]{3f,8f})
        foreach(bool reversed in new[]{false,true})
        foreach(bool distant in new[]{false,true})
        {
            var arms=Enumerable.Range(0,count).Select(i=>new StairGeometry.JunctionArm(
                (ends[i]-starts[i]).xz,i<2?8:branchWidth,0,(starts[i]-p).xz)).ToArray();
            var joins=new StairGeometry.Join[count];
            var meshes=new StairGeometry[count];
            double topArea=0, expected=0;
            for(int i=0;i<count;i++)
            {
                var arm=arms[i];
                var other=arms.Skip(i+1).Concat(arms.Take(i)).ToArray();
                if(reversed) Array.Reverse(other);
                Check(count==3 ? StairGeometry.TryTee(p.xz,arm,other[0],other[1],out joins[i])
                    : StairGeometry.TryCross(p.xz,arm,other[0],other[1],other[2],out joins[i]),"Junction rejected");
                var join=joins[i];
                float Depth(float2 corner) => math.dot(corner-starts[i].xz,arm.Axis);
                Check(join.CornerPad>math.max(Depth(join.A),Depth(join.B)),"Folded landing");
                var a=starts[i]; var b=ends[i];
                bool end=reversed^(i==0);
                if(end) (a,b)=(b,a);
                var route=new Bezier4x3(a,math.lerp(a,b,1f/3),math.lerp(a,b,2f/3),b);
                var mesh=meshes[i]=StairGeometry.Build(route,arm.Width,0,end?default:join,end?join:default,distant:distant);
                CheckMesh(mesh);
                foreach(int j in mesh.Metal)
                {
                    var v=(mesh.Origin+mesh.Vertices[j]).xz;
                    var corner=math.abs(math.dot(v-join.A,arm.Right))<math.abs(math.dot(v-join.B,arm.Right))?join.A:join.B;
                    Check(Depth(v)>Depth(corner)-0.06f,"Railing extends into junction");
                }
                // Count top faces, including folded triangles which would be
                // hidden by a simple raycast through a neighbouring deck.
                for(int j=0;j<mesh.Concrete.Count;j+=3)
                {
                    float3 V(int k)=>mesh.Vertices[mesh.Concrete[j+k]];
                    topArea+=math.max(0,math.cross(V(1)-V(0),V(2)-V(0)).y)*0.5;
                }
                expected+=arm.Width*(math.dot((ends[i]-p).xz,arm.Axis)-(i<2?0:4));
            }
            Near((float)topArea,(float)expected,"Overlapping or missing deck",0.05f);
            foreach(var join in joins)
            foreach(var corner in new[]{join.A,join.B})
            {
                Check(joins.Count(q=>q.A.Equals(corner)||q.B.Equals(corner))==2,"Unshared corner");
                int caps=meshes.Sum(g=>g.Metal.Count(k=>math.distance((g.Origin+g.Vertices[k]).xz,corner)<0.045f &&
                    math.abs((g.Origin+g.Vertices[k]).y-p.y-0.028f)<0.001f));
                Check(caps==18,"Expected exactly one upright per shared corner, got "+caps+" base indices");
            }
            for(float x=-3.95f;x<4;x+=0.29f)
            for(float z=-4.99f;z<5;z+=0.31f)
            {
                var pos=p.xz+arms[0].Axis*z+arms[0].Right*x;
                float distance=6;
                Check(meshes.Any(g=>g.Pick(new float3(pos.x,p.y+2,pos.y),new float3(0,-1,0),ref distance)),
                    "Hole at offset junction");
            }
        }
        Console.WriteLine("Pass: logged offset T and four-way crossings, full deck coverage, one corner post and clear rail ends");
    }

    private static void SupportSpacingChecks()
    {
        var style = new StairStyle();
        style.Select(0, 5);
        style.Select(1, 7);
        style.Select(2, 5);
        style.Select(4, 12);
        int original = style.Value;
        for (int index = 0; index <= 19; index++)
        {
            style.Select(5, index);
            int spacing = index == 0 ? 0 : 2 + index * 2;
            Check(style.SupportSpacing == spacing && style.Width == 8, "Spacing/width collision");
            style.Select(4, 1);
            style.Select(4, 12);
            Check(style.SupportSpacing == spacing && (style.Value & 8191) == original, "Lost settings");
            var flight = StairGeometry.Build(Line(40, 0), 8, 0, rail: style.Rail, supportSpacing: spacing);
            int bays = spacing == 0 ? 1 : (int)math.ceil(40f / spacing);
            Check(flight.Seats.Length == bays + 1, "Wrong number of seats");
            for (int i = 2; i < flight.Seats.Length; i++)
                Near(flight.Seats[i].z - flight.Origin.z, 40f * (i - 1) / bays, "Uneven spacing", 0.001f);
        }
        style.Select(5, 0);
        Check(style.Value == original, "Ends only changed old style");
        foreach (var type in Enum.GetValues<SupportType>())
        foreach (float rise in new[] { -14f, 0f, 14f })
        {
            var shape = StairGeometry.Build(Line(40, rise), 8, 0, rail: RailType.Slats, supportSpacing: 10);
            Check(shape.Seats.Length == 5, "Expected three intermediate seats");
            for (int i = 2; i < shape.Seats.Length; i++)
            {
                var seat = shape.Seats[i];
                int n = shape.Vertices.Count;
                float ground = seat.y - (i == 2 ? 0.1f : 2 * i);
                shape.AddSupport(i, ground, type);
                if (i == 2 || type == SupportType.None)
                    Check(shape.Vertices.Count == n, "Unwanted support");
                else
                {
                    var inserted = shape.Vertices.Skip(n);
                    Near(inserted.Max(p => p.y) + shape.Origin.y, seat.y + 0.05f, "Cap gap", 0.001f);
                    Check(inserted.Min(p => p.y) + shape.Origin.y < ground, "Floating interior support");
                }
            }
            CheckMesh(shape);
        }
        var bend = new Bezier4x3(new float3(0,0,0), new float3(0,0,12), new float3(8,6,20), new float3(20,6,20));
        var up = StairGeometry.Build(bend, 3, 0, supportSpacing: 8);
        var down = StairGeometry.Build(new Bezier4x3(bend.d,bend.c,bend.b,bend.a), 3, 0, supportSpacing: 8);
        Check(up.Seats.Length == down.Seats.Length && up.Seats.Length > 3, "Curved seats missing");
        for (int i = 2; i < up.Seats.Length; i++)
            Check(math.distance(up.Seats[i], down.Seats[up.Seats.Length + 1 - i]) < 0.002f, "Drawing direction changed spacing");
        Console.WriteLine("Pass: 20 spacing settings, all support types, individual footings, both grades and bends");
    }

    private static void PickingAndWidth()
    {
        var style = new StairStyle();
        var route = Line(40, 10);
        float prev = 0;
        var pedestrian = new Game.Prefabs.ObjectGeometryData();
        pedestrian.m_Bounds.max.x = 0.25f;
        pedestrian.m_Bounds.min.x = -0.25f;
        var lane = new Game.Prefabs.NetLaneData { m_Width = 2.5f };
        var reference = StairGeometry.Build(Line(24, 3), 3, 0);
        for (int i = 0; i <= 12; i++)
        {
            style.Select(4, i);
            Near(style.Width, 2 + i * 0.5f, "Width step");
            var node = new Game.Net.NodeLane { m_WidthOffset = new float2(style.WalkWidth(lane.m_Width) - lane.m_Width) };
            float offset = Game.Creatures.CreatureUtils.GetLaneOffset(pedestrian, lane, node, 0.5f, 0.5f);
            Check(offset > prev && offset + 0.25f <= style.Width / 2, "Pedestrian offset outside deck");
            prev = offset;
            var mesh = StairGeometry.Build(route, style.Width, 0, rail: RailType.Cross);
            var gentle = StairGeometry.Build(Line(24, 3), style.Width, 0);
            Check(gentle.Steps == reference.Steps, "Resizing changed step count");
            for (int j = 0; j < gentle.Trim.Count; j++)
                Near(gentle.Vertices[gentle.Trim[j]].z, reference.Vertices[reference.Trim[j]].z, "Resizing moved treads");
            float distance = 100f;
            var eye = mesh.Origin + new float3(style.Width * 0.49f, 20, 18.5f);
            var down = new float3(0, -1, 0);
            Check(mesh.Pick(eye, down, ref distance), "Missed widened deck");
            Check(!mesh.Pick(eye, down, ref distance), "Picked occluded steps");
            distance = 100;
            Check(!mesh.Pick(mesh.Origin + new float3(-10, 1, 20), new float3(1, 0, 0), ref distance), "Picked air below stairs");
            mesh.AddSupport(1, route.a.y, SupportType.Round);
            var seat = mesh.Seats[1];
            Check(mesh.Pick(seat + new float3(-8, -3, 0), new float3(1, 0, 0), ref distance), "Missed pillar");
            CheckMesh(mesh);
        }
        Console.WriteLine("Pass: native pedestrian offsets at 2-8 m, clicked deck and support, occlusion and empty space");
    }

    private static void ConnectedEditChecks()
    {
        var random = new System.Random(503);
        var first = new StairStyle();
        first.Randomize(random);
        first.Resize(12,1);
        first.Select(17,2);
        var second = new StairStyle();
        second.Randomize(random);
        second.Resize(6,2);
        second.Select(17,1);
        object[] Parts(StairStyle s) => new object[] {
            s.DeckMap, (s.Rail,s.RailMap), (s.Support,s.SupportMap,s.SupportSpacing),
            (s.Furniture,s.FurnitureMap,s.Layout,s.FurnitureDensity,s.Pattern.Furniture,s.Pattern.Middle,
                s.Pattern.BackToBack,s.Pattern.FurnitureSeed),
            (s.Lighting,s.LightTone,s.PairedLights,s.LightDensity,s.Pattern.Lights,s.Pattern.LightSeed)
        };
        var left = Parts(first);
        var right = Parts(second);
        for (int mask=0;mask<32;mask++)
        {
            var a=first;
            var b=second;
            int seed=random.Next();
            a.ApplyEdit(12,mask,seed,false);
            b.ApplyEdit(12,mask,seed,false);
            Check(a.Width==first.Width && a.Shift==first.Shift && a.Mode==first.Mode &&
                b.Width==second.Width && b.Shift==second.Shift && b.Mode==second.Mode,"Randomize changed geometry");
            var afterA=Parts(a);
            var afterB=Parts(b);
            for(int i=0;i<5;i++)
            {
                if ((mask & (1<<i))==0)
                    Check(afterA[i].Equals(left[i]) && afterB[i].Equals(right[i]),"Changed an unchecked category");
                else Check(afterA[i].Equals(afterB[i]),"Connected sections rolled different designs");
            }
        }
        var next=second;
        next.ApplyEdit(0,(int)first.Rail,0,false);
        Check(next.Rail==first.Rail && next.RailMap==second.RailMap && next.Finishes==second.Finishes &&
            next.Decorations==second.Decorations && next.Width==second.Width,"Editing a rail copied the entire design");
        next.ApplyEdit(17,0,0,true);
        next.ApplyEdit(17,1,0,true);
        Check(next.Mode==StairMode.Auto,"Forced stairs onto a flat section");
        Console.WriteLine("Pass: connected edits preserve mixed designs, all 32 randomize masks and flat path guard");
    }

    private static void CliffPicking()
    {
        foreach (float rise in new[]{-10f,10f})
        foreach (float shift in new[]{-1.5f,0f,1.5f})
        {
            var mesh=StairGeometry.Build(Line(24,rise),6,0,shift:shift);
            var heights=Enumerable.Repeat(1f,mesh.ClipOutline.Length/2-1).ToArray();
            foreach (float z in new[]{0.8f,3.2f,12.5f,20.5f,23.3f})
            foreach (float side in new[]{-2.7f,0f,2.7f})
            {
                float3 eye=mesh.Origin+new float3(shift+side,30,z);
                var down=new float3(0,-1,0);
                float distance=100f;
                Check(mesh.Pick(eye,down,ref distance),"Missed tread or landing");
                var bank=eye+down*(distance-0.2f);
                mesh.ClipHeights=null;
                Check(mesh.TerrainBlocksPick(eye,bank,distance),"Picked through intact terrain");
                mesh.ClipHeights=heights;
                Check(!mesh.TerrainBlocksPick(eye,bank,distance),"Clipped cliff blocked visible tread");
                Check(mesh.TerrainBlocksPick(eye,bank-down*2,distance),"Picked above clipping volume");
                Check(!mesh.TerrainBlocksPick(eye,bank+down*2,distance),"Terrain behind step blocked click");
                var offset=new float3(7,0,0);
                Check(mesh.TerrainBlocksPick(eye+offset,bank+offset,distance),"Picked through adjoining bank");
                Array.Fill(heights,-1f);
                Check(mesh.TerrainBlocksPick(eye,bank,distance),"Inactive cut admitted a click");
                Array.Fill(heights,1f);
            }
        }
        Console.WriteLine("Pass: 90 visible cliff treads and landings, uncut banks, height limits and shifted widths");
    }

    private static void TerrainSpanChecks()
    {
        var points = new[] {
            new float3(-1308.42f, 527.1933f, 47.32479f),
            new float3(-1308.218f, 523.7901f, 55.28098f),
            new float3(-1307.915f, 513.3158f, 67.1766f),
            new float3(-1307.372f, 512.7578f, 88.54633f)
        };
        for (int pass = 0; pass < 2; pass++, Array.Reverse(points))
        {
            var parts = new NetCourse[3];
            float2 dir = math.normalize(points[3].xz - points[0].xz);
            for (int i = 0; i < 3; i++)
            {
                var a = points[i];
                var d = points[i+1];
                parts[i] = new NetCourse {
                    m_FixedIndex = -1,
                    m_StartPosition = new CoursePos { m_Position = a, m_Flags = i == 0 ? CoursePosFlags.IsFirst : CoursePosFlags.FreeHeight },
                    m_EndPosition = new CoursePos { m_Position = d, m_CourseDelta = 1, m_Flags = i == 2 ? CoursePosFlags.IsLast : CoursePosFlags.FreeHeight },
                    m_Curve = new Bezier4x3(a, math.lerp(a, d, 0.33f), math.lerp(a, d, 0.67f), d)
                };
                Check(StairCourse.Eligible(parts[i]) && StairCourse.OnLine(parts[i].m_Curve, points[0].xz, dir), "Rejected straight split");
                if (i == 0) continue;
                var end = parts[i-1].m_EndPosition;
                var start = parts[i].m_StartPosition;
                Check(StairCourse.Follows(i, end, i+1, start), "Split did not match");
                Check(!StairCourse.Follows(i, end, i+2, start), "Joined unrelated draws");
                end.m_Entity = new Unity.Entities.Entity { Index = 32 };
                Check(!StairCourse.Follows(i, end, i+1, start), "Lost path junction");
            }
            var span = StairCourse.Span(parts[0], parts[2]);
            var curve = span.m_Curve;
            Check(curve.a.Equals(points[0]) && curve.d.Equals(points[3]), "Endpoint moved");
            Near(math.distance(curve.a.xz, curve.d.xz), 41.23f, "Wrong run", 0.01f);
            for (int j = 1; j < 40; j++)
                Near(MathUtils.Position(curve, j/40f).y, math.lerp(points[0].y, points[3].y, j/40f), "Terrain changed grade", 0.0003f);
            var mesh = StairGeometry.Build(curve, 3, 0);
            CheckMesh(mesh);
            Check(mesh.Steps > 85, "Missing treads on 41 m span");
            curve.b.x += 3;
            Check(!StairCourse.OnLine(curve, curve.a.xz, dir), "Straightened bend");
            span.m_Curve = curve;
            StairCourse.SetGrade(ref span, 1, 10);
            Near(span.m_Curve.b.y, 4, "Bend grade");
            Near(span.m_Curve.b.x, curve.b.x, "Moved horizontal control");
        }
        Console.WriteLine("Pass: logged 41.2 m cliff, both ways, fixed snaps, separate strokes and curved grade");
    }

    private static void GroundAndBranchChecks()
    {
        // The course tool samples the midpoint of each roughly four metre
        // interval. Check the first station for the two 40 m test climbs.
        foreach (float rise in new[] { 10f, 20f })
        {
            float station = rise * 2f / 40f;
            Check(station > StairGeometry.ElevationLimit, "Extra ground section at " + rise);
            Flight(40, rise);
            Flight(40, -rise);
        }
        var center = new float2(20, 40);
        var axis = new float2(0, 1);
        var one = StairGeometry.SharedJoin(center, axis, -axis, 3);
        var two = StairGeometry.SharedJoin(center, -axis, axis, 3);
        Check(one.A.Equals(two.B) && one.B.Equals(two.A), "Mismatched stair split");
        Near(math.distance(one.A, one.B), 3, "Split width");
        var stub = StairGeometry.Build(Line(3.864f, 0.083f), 3, 0);
        CheckMesh(stub);
        Check(stub.Steps == 0, "Terrain ripple produced micro-steps");

        var line = Line(28, 10.112f);
        // Captured T junction. Both side corners fall behind the bottom riser.
        var lower = new StairGeometry.Join(line.a.xz + new float2(-2.34f, 1.81f),
            line.a.xz + new float2(2.34f, 1.81f), false, line.a.xz);
        var upper = new StairGeometry.Join(line.d.xz + new float2(-2.16f, -0.14f),
            line.d.xz + new float2(2.16f, -0.14f), false, line.d.xz + new float2(0.1f, 1.44f));
        float lift = StairGeometry.GroundLift(line.a.y, line.a.y + 0.058f);
        var mesh = StairGeometry.Build(line, 3, 0, lower, upper, new float2(lift, 0));
        CheckMesh(mesh);
        Near(math.distance(mesh.ClipOutline[0], mesh.ClipOutline[mesh.ClipOutline.Length-1]), 2.95f, "Full lower pad",0.001f);
        Near(mesh.ClipOutline[0].z, line.a.z, "Squared junction",0.001f);
        var hump = Line(12, 0.3f);
        hump.b.y += 2;
        hump.c.y -= 3;
        JunctionProfile.Grade(ref hump, hump.a, hump.d);
        Near(hump.b.y, hump.a.y+0.03f, "First stair approach");
        Near(hump.c.y, hump.a.y+0.24f, "Second stair approach");
        foreach (var flight in new[] { mesh, StairGeometry.Build(new Bezier4x3(line.d,line.c,line.b,line.a),3,0,upper,lower) })
        {
            CheckMesh(flight);
            var lip = flight.Concrete.Select(i => flight.Vertices[i] + flight.Origin)
                .Where(p => math.abs(p.z - upper.Center.Value.y) < 0.001f).ToArray();
            Check(lip.Length > 0, "Upper junction uncovered");
            Near(lip.Max(p => p.x) - lip.Min(p => p.x), 3, "Square upper landing", 0.001f);
            Check(flight.Metal.All(i => (flight.Vertices[i] + flight.Origin).z <= line.d.z + 0.05f), "Rails extend into path");
        }
        Check(mesh.Origin.y + lift > line.a.y + 0.058f, "Grass above landing");
        Near(StairGeometry.GroundLift(line.d.y, line.a.y), 0, "Lifted elevated landing");
        Near(StairGeometry.GroundLift(line.a.y, line.a.y + 10), 0.14f, "Excessive terrain lift");
        var regular = StairGeometry.Build(line, 3, 0, default, upper);
        Check(mesh.Steps == regular.Steps, "Adjusted step count");
        float step = (line.d.y - line.a.y - lift) / mesh.Steps;
        for (int i = 0; i < mesh.Steps; i++)
            Near(mesh.Vertices[mesh.Trim[i * 6]].y, lift + (i + 1) * step, "Unequal corrected riser");
        Near(mesh.Vertices[mesh.Trim[mesh.Trim.Count - 6]].y, line.d.y - line.a.y, "Moved top");
        Console.WriteLine("Pass: 40 m elevation sampling, shared width, terrain lift and both junction centers");
    }

    private static void GentleDeckChecks()
    {
        // Two adjacent parts of the same overpass formerly produced 91 and
        // 100 treads. Exercise both drawing directions and the unsplit span.
        var a = new float3(-1151.785f, 523.7578f, -462.5372f);
        var b = new float3(-1122.57f, 523.5388f, -429.6362f);
        var c = new float3(-1090.699f, 523.3203f, -393.7442f);
        foreach (var (start, end) in new[] { (a,b), (b,c), (a,c), (b,a), (c,b), (c,a) })
        foreach (bool distant in new[] { false, true })
        {
            var route = new Bezier4x3(start, math.lerp(start,end,1f/3), math.lerp(start,end,2f/3), end);
            var deck = StairGeometry.Build(route, 8, 0, furniture:1, distant:distant);
            CheckMesh(deck);
            Check(deck.Steps == 0 && deck.Trim.Count == 0, "Gentle overpass became stairs");
            Check(deck.Benches > 0, "Gentle overpass lost deck furniture");
            int last = deck.ClipOutline.Length / 2 - 1;
            Near(deck.ClipOutline[last].y - deck.ClipOutline[0].y, end.y-start.y, "Deck lost its grade");
            for (int i = 2; i < last; i++)
                Check((deck.ClipOutline[i].y-deck.ClipOutline[i-1].y)*(end.y-start.y)>0, "Deck grade interrupted");
        }
        foreach (float direction in new[] { -1f, 1f })
        {
            Check(StairGeometry.Build(Line(24,direction*0.25f),4,0).Steps == 0, "Shallow run became steps");
            Check(StairGeometry.Build(Line(40,direction*1.19f),4,0).Steps == 0, "Below 3% became steps");
            Check(StairGeometry.Build(Line(40,direction*1.21f),4,0).Steps > 0, "Above 3% lost steps");
            Check(StairGeometry.Build(Line(4,direction*0.25f),4,0).Steps > 0, "Short stair became a deck");
        }
        Console.WriteLine("Pass: gentle overpass, split and unsplit, original grade, both directions and LODs, 3% cutoff");
    }

    private static void ModeChecks()
    {
        var style = new StairStyle();
        Check(style.Mode == StairMode.Auto, "Legacy edge did not default to Auto");
        style.Select(8,0);
        style.Select(9,160);
        style.Select(16,3);
        var design = style.CopyDesign();
        var initial = style.Key;
        style.Select(17,1);
        Check(style.Key != initial && style.Mode == StairMode.Stairs, "Missing mode change");
        style.Select(17,3);
        Check(style.Mode == StairMode.Stairs && style.CopyDesign()==design, "Mode leaked into design");
        style.Select(17,0);
        Check(style.Key == initial, "Auto did not restore original fields");
        style.Select(17,2);
        Check(style.Resize(12,1) && style.Mode==StairMode.Overpass && style.Shift == -2.5f, "Lost mode during resize");
        style.Randomize(new System.Random(42));
        Check(style.PasteDesign(design) && style.Mode==StairMode.Overpass && style.Repair &&
              style.Lighting==3 && style.DeckMap==159, "Paste changed mode or lost finishes");
        foreach (bool distant in new[]{false,true})
        foreach (float rise in new[]{-12f,-0.2185f,0.2185f,12f})
        {
            var line = Line(48,rise);
            var stairs = StairGeometry.Build(line,8,0,furniture:1,distant:distant,mode:StairMode.Stairs);
            var deck = StairGeometry.Build(line,8,0,furniture:1,distant:distant,mode:StairMode.Overpass);
            CheckMesh(stairs);
            CheckMesh(deck);
            Check(stairs.Steps>0 && (distant || stairs.Trim.Count>0) && stairs.Benches==0,"Stairs override failed");
            Check(deck.Steps==0 && deck.Trim.Count==0 && (deck.Benches>0)==(math.abs(rise)<1),"Overpass override failed");
            Check(stairs.ClipOutline[0].Equals(deck.ClipOutline[0]) &&
                stairs.ClipOutline[stairs.ClipOutline.Length/2-1].Equals(deck.ClipOutline[deck.ClipOutline.Length/2-1]),
                "Mode moved the landing");
        }
        Check(StairGeometry.Build(Line(20,0),4,0,mode:StairMode.Stairs).Steps==0, "Invented rise on a flat path");
        Console.WriteLine("Pass: mode overrides, original anchors, resize, legacy defaults, local design settings and LODs");
    }

    private static void OpenEndRailChecks()
    {
        var route = Line(24,0);
        foreach (var rail in new[] { RailType.Twin, RailType.Parapet })
        {
            var deck = StairGeometry.Build(route,6,0,rail:rail,mode:StairMode.Overpass);
            CheckMesh(deck);
            foreach (float end in new[] { 0f, 24f })
            {
                bool crossRail = false;
                for (int i = 0; i < deck.Metal.Count; i += 3)
                {
                    var a = deck.Vertices[deck.Metal[i]];
                    var b = deck.Vertices[deck.Metal[i+1]];
                    var c = deck.Vertices[deck.Metal[i+2]];
                    if (math.abs(a.z-end) < 0.13f && math.abs(b.z-end) < 0.13f && math.abs(c.z-end) < 0.13f &&
                        a.y > 0.9f && b.y > 0.9f && c.y > 0.9f &&
                        math.max(a.x,math.max(b.x,c.x))-math.min(a.x,math.min(b.x,c.x)) > 5.5f)
                    {
                        crossRail = true;
                        break;
                    }
                }
                Check(crossRail, $"Missing {rail} guardrail across open overpass end {end}");
            }
        }
        var unrailed = StairGeometry.Build(route,6,0,rail:RailType.None,mode:StairMode.Overpass);
        Check(unrailed.Metal.Count == 0 && unrailed.Piers.Count == 0, "None rail option added an end barrier");
        foreach (bool start in new[] { true, false })
        foreach (float shift in new[] { -1f, 0f, 1f })
        foreach (var rail in new[] { RailType.Twin, RailType.Parapet })
        {
            float2 point = start ? route.a.xz : route.d.xz;
            float2 inward = start ? new float2(0, 1) : new float2(0, -1);
            var join = StairGeometry.UnresolvedJoin(point, inward, 6, start ? shift : -shift);
            var deck = StairGeometry.Build(route, 6, 0, start ? join : default, start ? default : join,
                rail: rail, shift: shift, mode: StairMode.Overpass);
            CheckMesh(deck);
            float end = start ? 0 : 24;
            foreach (var indices in new[] { deck.Metal, deck.Piers, deck.Wood })
            for (int i = 0; i < indices.Count; i += 3)
            {
                var a = deck.Vertices[indices[i]];
                var b = deck.Vertices[indices[i + 1]];
                var c = deck.Vertices[indices[i + 2]];
                bool acrossEnd = math.abs(a.z - end) < 0.13f && math.abs(b.z - end) < 0.13f &&
                    math.abs(c.z - end) < 0.13f && math.max(a.y, math.max(b.y, c.y)) > 0.9f &&
                    math.max(a.x, math.max(b.x, c.x)) - math.min(a.x, math.min(b.x, c.x)) > 5.5f;
                Check(!acrossEnd, "Unresolved connected end acquired an open-end barrier");
            }
        }
        Console.WriteLine("Pass: open ends retain guardrails; unresolved connected ends remain open");
    }

    private static void DecorationChecks()
    {
        StairGeometry Build(float width, FurnitureLayout layout, DecorDensity density, bool far = false,
            bool paired = false, int furniture = 1) =>
            StairGeometry.Build(Line(40,0), width, 0, shift:0.5f, furniture:furniture, lighting:2,
                distant:far, layout:layout, furnitureDensity:density, lightDensity:density, pairedLights:paired);
        int seats = 0, lights = 0;
        foreach (var density in new[]{DecorDensity.Sparse,DecorDensity.Standard,DecorDensity.Busy,DecorDensity.Packed})
        {
            var sides = Build(6.5f, FurnitureLayout.Sides, density);
            var middle = Build(6.5f, FurnitureLayout.Middle, density);
            var all = Build(6.5f, FurnitureLayout.All, density, paired:true);
            var far = Build(6.5f, FurnitureLayout.All, density, true, true);
            CheckMesh(all);
            CheckMesh(far);
            Check(all.Benches > seats && all.Lamps.Count > lights,"Density did not increase");
            seats = all.Benches;
            lights = all.Lamps.Count;
            Check(all.HasMiddleRow && sides.Benches == middle.Benches * 2 && all.Benches == middle.Benches * 3 &&
                all.Lamps.Count == sides.Lamps.Count * 2, "Layout counts");
            Check(far.BenchSpots == null && all.BenchSpots.Count == seats && far.Benches == seats &&
                far.Lamps.Count == lights, "LOD duplicated or dropped benches");
            Check(middle.BenchSpots.All(s => math.abs(s.Position.x - middle.Origin.x - 0.5f) < 0.001f),
                "Shifted centre seats misaligned");
            Check(sides.BenchSpots.All(s => s.Facing.x * (s.Position.x - sides.Origin.x - 0.5f) < 0),
                "Seats face away from walkway");
            var narrow = Build(6, FurnitureLayout.All, density);
            Check(!narrow.HasMiddleRow && narrow.Benches == sides.Benches, "Unsafe centre row on narrow deck");
            var alternate = Build(8, FurnitureLayout.Alternating, density, furniture:3);
            Check(alternate.Benches + alternate.Planters == middle.Benches && alternate.Planters > 0,
                "Alternating promenade lost its mix");
        }
        var style = new StairStyle();
        style.Select(15,3);
        style.Select(16,2);
        for (int i = 19; i <= 21; i++) style.Select(i,3);
        style.Select(22,1);
        style.Select(23,1);
        style.Select(24,160);
        var copy = new StairStyle();
        Check(copy.PasteDesign(style.CopyDesign()) && copy.Key == style.Key &&
            copy.Resize(12,1) && copy.Layout == FurnitureLayout.All && copy.PairedLights &&
            copy.LightDensity == DecorDensity.Packed && copy.FurnitureDensity == DecorDensity.Packed &&
            copy.FurnitureMap == 159 && copy.LampColorIndex == 1, "Decor transfer/resize");
        Check(!copy.PasteDesign("AdvancedStairways-v1-000000000000-FFFFF"),"Accepted corrupt decoration code");
        Check(copy.PasteDesign("AdvancedStairways-v1-1C0000FB000000") && copy.PairedLights &&
            copy.Layout == FurnitureLayout.All && copy.FurnitureDensity == DecorDensity.Packed &&
            copy.LightDensity == DecorDensity.Packed && copy.Lighting == 2,"Initial decor code migration");
        var bench = Build(8,FurnitureLayout.All,DecorDensity.Standard).BenchSpots[0];
        var walker = new Unity.Entities.Entity { Index = 12, Version = 1 };
        var approach = new Game.Objects.Transform { m_Position = bench.Position + bench.Facing * 0.35f,
            m_Rotation = quaternion.LookRotation(bench.Facing, math.up()) };
        bench.Claim(walker,0,approach);
        var nav = new Game.Creatures.HumanNavigation();
        Check(bench.InUse(1) && bench.Visit(16,bench.Position + bench.Facing * 2,ref nav) &&
            nav.m_MaxSpeed > 0 && nav.m_TargetPosition.Equals(approach.m_Position),"Walk to bench");
        for (uint f = 32; f < 512; f += 16)
        {
            nav = default;
            Check(bench.Visit(f,approach.m_Position,ref nav) && nav.m_MaxSpeed == 0 &&
                nav.m_TargetActivity == (byte)Game.Prefabs.ActivityType.BenchSitting &&
                math.dot(nav.m_TargetDirection,bench.Facing.xz) > 0.99f, "Missing seated activity");
        }
        nav = new Game.Creatures.HumanNavigation { m_MaxSpeed = 1.5f };
        Check(!bench.Visit(512,bench.Position,ref nav) && nav.m_MaxSpeed == 1.5f &&
            !bench.InUse(640) && bench.RecentlyUsedBy(walker,640),"Seat did not release or journey was overwritten");
        Console.WriteLine("Pass: layouts, furniture density, lamp pairs, finish, seat approach, native sitting and release");
    }

    private static void PatternChecks()
    {
        var style = new StairStyle();
        style.Select(15,1);
        style.Select(19,3);
        style.Select(24,95);
        style.Select(25,2);
        style.Select(26,1);
        style.Select(27,2);
        style.Select(29,5);
        style.Select(30,7);
        StairGeometry Deck(bool far = false) => StairGeometry.Build(Line(64,0), 8, 0, furniture:1,
            lighting:2, distant:far, layout:style.Layout, furnitureDensity:DecorDensity.Packed,
            lightDensity:DecorDensity.Busy, pattern:style.Pattern);
        var deck = Deck();
        int n = deck.Planters;
        Check(n > 1 && deck.Benches == n * 2 && deck.BenchSpots.All(s =>
            math.abs(s.Position.x - deck.Origin.x) > 3), "Middle planters with outside seats");
        var left = deck.BenchSpots.Take(n).Select(s => s.Position.z).ToArray();
        var right = deck.BenchSpots.Skip(n).Select(s => s.Position.z).ToArray();
        var gaps = left.Skip(1).Zip(left,(b,a) => b-a).ToArray();
        Check(gaps.Min() >= 2.299f && gaps.Max() - gaps.Min() > 0.2f && !left.SequenceEqual(right),
            "Loose rows too regular or crowded");
        Check(deck.Vertices.SequenceEqual(Deck().Vertices) && deck.Lamps.SequenceEqual(Deck(true).Lamps),
            "Unstable placement between rebuilds or LODs");
        style.Select(29,6);
        var shuffled = Deck();
        Check(!shuffled.BenchSpots.Select(s => s.Position.z).Take(n).SequenceEqual(left) &&
            shuffled.Lamps.SequenceEqual(deck.Lamps), "Furniture shuffle affected lighting");
        style.Select(27,1);
        style.Select(28,1);
        style.Select(24,160);
        var copy = new StairStyle();
        Check(copy.PasteDesign(style.CopyDesign()) && copy.Key == style.Key && copy.FurnitureMap == 159 &&
            copy.Pattern.LightSeed == 7 && copy.Pattern.BackToBack, "Finish or clipboard lost pattern");
        var pairs = Deck();
        Check(pairs.Benches == n * 4 && Deck(true).Benches == pairs.Benches, "Missing centre pairs");
        for (int i = 2*n; i < pairs.Benches; i += 2)
        {
            var a = pairs.BenchSpots[i];
            var b = pairs.BenchSpots[i+1];
            Near(math.distance(a.Position,b.Position),0.74f,"Overlapping backs",0.001f);
            Check(math.dot(a.Facing,b.Facing) < -0.99f && math.dot(a.Facing,a.Position-b.Position) > 0,
                "Back to back seats face inward");
        }
        style.Select(27,3);
        var mix = Deck();
        Check(mix.Planters == n/2 && mix.Benches == 2*n + 2*((n+1)/2), "Middle sequence");
        style.Select(19,2);
        Check(Deck().Benches == n*2 && Deck().Planters == 0, "Stale override on middle-only path");
        Console.WriteLine("Pass: varied safe gaps, stable shuffles, separate centre, paired seats and alternate mix");
    }

    private static void GroundAndTransitionChecks()
    {
        foreach (float sign in new[] {-1f,1f})
        {
            var path = Line(24,sign*1.1f);
            var deck = StairGeometry.Build(path,8,0,grounded:true,furniture:1);
            Check(deck.Steps == 0 && deck.Benches > 0,"Uneven ground generated stairs");
            Check(StairGeometry.Build(path,8,0,grounded:true,mode:StairMode.Stairs).Steps > 0,
                "Ground erased manual stairs");
            var flight = StairGeometry.Build(Line(24,sign*24*0.163f),8,0);
            CheckMesh(flight);
            Check(flight.Steps > 0,"Elevated shoreline approach lost its steps");
        }
        Check(StairGeometry.NearGround(0.24f,true) && !StairGeometry.NearGround(3.9f,true) &&
            !StairGeometry.NearGround(4,false), "Ground clearance test");
        var left = new Bezier4x3(new float3(-1,4,0),new float3(-1,4,-2),
            new float3(-1,3.95f,1),new float3(-1,3.9f,2));
        var right = left;
        right.a.x = right.b.x = right.c.x = right.d.x = 1;
        var segment = new Game.Net.Segment { m_Left = left, m_Right = right };
        Check(JunctionProfile.Folded(segment) && JunctionProfile.StraightenFold(ref segment) &&
            !JunctionProfile.Folded(segment) && segment.m_Left.a.Equals(left.a) && segment.m_Left.d.Equals(left.d) &&
            segment.m_Left.b.y == left.b.y && !JunctionProfile.StraightenFold(ref segment),
            "Approach fold correction failed or moved endpoints");
        segment.m_Left.d.z = segment.m_Right.d.z = -0.04f;
        Check(JunctionProfile.StraightenFold(ref segment, new float2(0,0.1f), new float2(0,1)) &&
            !JunctionProfile.Folded(segment), "Shallow reversed node lip");
        segment.m_Left.d.z = -2;
        Check(!JunctionProfile.StraightenFold(ref segment, new float2(0,0.1f), new float2(0,1)),
            "Large invalid overlap should remain rejected");
        Console.WriteLine("Pass: Auto on terrain, forced steps, 24 m at 16.3%, and folded approach repairs");
    }

    private static void StraightContinuationChecks()
    {
        // Endpoints from a rejected 32 m stair and its level continuation.
        var low = new float3(-1717.576f, 513.3109f, 242.0761f);
        var joint = new float3(-1718.775f, 523.6328f, 210.0986f);
        var high = new float3(-1719.823f, 523.6953f, 182.1182f);
        Bezier4x3 Straight(float3 a, float3 b) =>
            new Bezier4x3(a, math.lerp(a,b,1f/3), math.lerp(a,b,2f/3), b);
        JunctionProfile.Approach MakeArm(float3 far, bool end, float depth)
        {
            var toward = math.normalize(joint.xz - far.xz);
            var side = new float3(toward.y,0,-toward.x) * 1.5f;
            var cut = joint - new float3(toward.x,0,toward.y) * depth;
            var mid = math.lerp(far,joint,0.5f);
            var l = Straight(cut-side,joint-side);
            var r = Straight(cut+side,joint+side);
            var m = Straight(cut,joint);
            return new JunctionProfile.Approach {
                End = end, Toward = toward,
                Body = new Game.Net.Segment {
                    m_Left = end ? Straight(mid-side,cut-side) : Straight(cut+side,mid+side),
                    m_Right = end ? Straight(mid+side,cut+side) : Straight(cut-side,mid-side)
                },
                Node = new Game.Net.EdgeNodeGeometry {
                    m_Left = new Game.Net.Segment { m_Left = l, m_Right = m },
                    m_Right = new Game.Net.Segment { m_Left = m, m_Right = r },
                    m_Middle = m
                }
            };
        }
        void CheckArm(JunctionProfile.Approach arm)
        {
            Check(!arm.IsFolded && !JunctionProfile.Folded(arm.Body), "Straight join still inverted");
            Check(arm.Node.m_Middle.d.Equals(joint), "Landing moved");
            Check(arm.Node.m_Left.m_Left.a.Equals(arm.End ? arm.Body.m_Left.d : arm.Body.m_Right.a) &&
                  arm.Node.m_Right.m_Right.a.Equals(arm.End ? arm.Body.m_Right.d : arm.Body.m_Left.a),
                  "Node disconnected from body");
            Check(math.cmin(arm.Node.m_Left.m_Length) > 0.35f &&
                  math.cmin(arm.Node.m_Right.m_Length) > 0.35f, "Collapsed straight landing");
        }
        foreach (bool endA in new[] { false,true })
        foreach (bool endB in new[] { false,true })
        foreach (float depth in new[] {-0.6f,0f,0.05f,1.5f})
        foreach (float run in new[] { 24f,28f,44f,60f })
        {
            var a = MakeArm(low,endA,-0.4f);
            var b = MakeArm(joint + (high - joint) * (run / 28),endB,depth);
            Check(a.IsFolded && JunctionProfile.FitStraightJoin(ref a,ref b,joint,3),
                "Failed to rebuild overshooting stair landing");
            CheckArm(a);
            CheckArm(b);
            Check(a.Node.m_Left.m_Left.d.Equals(b.Node.m_Right.m_Right.d) &&
                  a.Node.m_Right.m_Right.d.Equals(b.Node.m_Left.m_Left.d), "Mismatched landing widths");
            Check(!JunctionProfile.FitStraightJoin(ref a,ref b,joint,3), "Refit repeated on clean join");
        }
        var stairs = MakeArm(low,true,-0.4f);
        var angle = MakeArm(high,false,1f);
        angle.Toward = math.mul(float2x2.Rotate(math.radians(20f)),angle.Toward);
        Check(!JunctionProfile.FitStraightJoin(ref stairs,ref angle,joint,3) && stairs.IsFolded,
            "Straight join handling changed a 160 degree turn");
        var shortArm = MakeArm(joint + (high-joint)*0.01f,false,0f);
        var original = stairs;
        Check(!JunctionProfile.FitStraightJoin(ref stairs,ref shortArm,joint,3) && stairs.Equals(original),
            "Failed repair changed the other edge");
        Console.WriteLine("Pass: 64 straight stair continuations, shared seam, 160 degree turn and short edge rejection");
    }

    public static void Main()
    {
        StraightContinuationChecks();
        PatternChecks();
        GroundAndTransitionChecks();
        DecorationChecks();
        ModeChecks();
        OpenEndRailChecks();
        LaneHeightChecks();
        GentleDeckChecks();
        DesignChecks();
        TurnChecks();
        PerimeterChecks();
        TeeChecks();
        OffsetJunctionChecks();
        EditChecks();
        SupportSpacingChecks();
        PickingAndWidth();
        ConnectedEditChecks();
        CliffPicking();
        TerrainSpanChecks();
        GroundAndBranchChecks();
        PlacementChecks();
        foreach (float rise in new[] { 0.75f, 3f, 7.5f, 15f, 24f })
        {
            Flight(24, rise);
            Flight(24, -rise);
        }
        LandingChecks();
        Flight(3, 2.5f);
        Flight(200, 50);
        var flat = StairGeometry.Build(Line(16, 0), 4, 0);
        CheckMesh(flat);
        Check(flat.Steps == 0 && flat.Trim.Count == 0, "Flat landing");
        var bend = new Bezier4x3(new float3(0, 0, 0), new float3(0, 0, 11.0457f),
                                 new float3(8.9543f, 6, 20), new float3(20, 6, 20));
        var curved = StairGeometry.Build(bend, 4, 0);
        CheckMesh(curved);
        float3 previous = default;
        float spacing = 0;
        for (int i = 0; i < curved.Steps; i++)
        {
            int top = curved.Trim[i * 6];
            var a = curved.Vertices[top];
            var b = curved.Vertices[top + 1];
            if (math.distance(a,b) < 1) b = curved.Vertices[top + 3];
            Near(math.distance(a,b), 4, "Bend width");
            var center = (a+b)*0.5f;
            if (i == 1) spacing = math.distance(center.xz, previous.xz);
            if (i > 1) Near(math.distance(center.xz, previous.xz), spacing, "Bend centerline spacing");
            Near(a.y, 6f * (i+1) / curved.Steps, "Bend height");
            previous = center;
        }
        Check(StairGeometry.Build(Line(0, 1), 4, 0) == null, "Vertical edge");
        Check(StairGeometry.Build(Line(1000, 1), 4, 0) == null, "Step cap");
        Check(StairGeometry.Build(Line(20, 1), float.NaN, 0) == null, "Invalid width");
        Console.WriteLine("Pass: level deck, curved flight, invalid input and size limits");
    }
}
