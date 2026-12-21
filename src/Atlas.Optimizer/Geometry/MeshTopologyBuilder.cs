using System.Numerics;
using static Atlas.Optimizer.Geometry.MeshLimits;
using static Atlas.Optimizer.Geometry.VertexMark;

namespace Atlas.Optimizer.Geometry;

internal static class MeshTopologyBuilder
{
    readonly struct Edge(int a, int b, int face) : IComparable<Edge>
    {
        internal readonly int A = Math.Min(a, b), B = Math.Max(a, b);
        internal readonly int Signed = a <= b ? face : ~face;
        internal int Face => Signed >= 0 ? Signed : ~Signed;
        public int CompareTo(Edge other) => A == other.A ? B - other.B : A - other.A;
    }

    sealed class Cases(int part, List<MeshFinding> findings)
    {
        readonly Dictionary<GeometryIssue, (int Count, List<int> Vertices)> samples = [];
        internal void Add(GeometryIssue kind, int a, int b = -1, int c = -1)
        {
            if (!samples.TryGetValue(kind, out var sample)) sample = (0, []);
            if (sample.Vertices.Count < 96)
            {
                sample.Vertices.Add(a);
                if (b >= 0) sample.Vertices.Add(b);
                if (c >= 0) sample.Vertices.Add(c);
            }
            samples[kind] = (sample.Count + 1, sample.Vertices);
        }
        internal void Flush()
        {
            foreach (var (issue, sample) in samples)
                findings.Add(new(issue, sample.Count, part, sample.Vertices.Distinct().ToArray()));
        }
    }

    internal static MeshTopology Build(MeshPart part, int slot, List<MeshFinding> findings,
        CancellationToken ct, out ulong signature)
    {
        var samples = new Cases(slot, findings);
        if (!part.Has(MeshChannels.Normal)) findings.Add(new(GeometryIssue.MissingNormals, 1, slot));
        if (!part.Has(MeshChannels.Uv0)) findings.Add(new(GeometryIssue.MissingUv, 1, slot));
        var points = part.Vertices;
        var box = MeshBounds.From(points);
        var weld = new int[points.Length];
        var marks = new VertexMark[points.Length];
        var (positions, unique) = Vertices(part, samples, weld, marks, ct);
        var edges = new Edge[part.Indices.Length];
        var directions = new Vector3[part.Triangles];
        var scale = box.Extent > 1e-18f ? 1 / box.Extent : 1;
        var area = Faces(part, weld, edges, directions, samples, scale, ct, out int n, out signature);
        var open = Classify(edges, n, directions, samples, marks, ct);
        Supports(points, marks, ct);
        for (int i = 0; i < points.Length; i++)
        {
            marks[i] |= marks[weld[i]];
            if (weld[i] == i && (marks[i] & UvSeam) != 0) samples.Add(GeometryIssue.UvSeams, i);
        }
        samples.Flush();
        return new(box, area, marks, open, positions, unique);
    }

    static (int, int) Vertices(MeshPart part, Cases samples, int[] weld, VertexMark[] marks, CancellationToken ct)
    {
        var points = part.Vertices;
        var canonical = new Dictionary<Vector3, int>(points.Length);
        HashSet<MeshVertex> split = [];
        bool hasNormals = part.Has(MeshChannels.Normal);
        bool hasTangents = part.Has(MeshChannels.Tangent);
        bool hasColors = part.Has(MeshChannels.Color);
        int unique = 0;
        for (int i = 0; i < points.Length; i++)
        {
            if ((i & 8191) == 0) ct.ThrowIfCancellationRequested();
            ref readonly var v = ref points[i];
            if (hasNormals && v.Normal.LengthSquared() is < .98f or > 1.02f)
                samples.Add(GeometryIssue.InvalidNormals, i);
            if (hasTangents && (MathF.Abs(v.Tangent.W) != 1 || v.Tangent.LengthSquared() is < 1.98f or > 2.02f))
                samples.Add(GeometryIssue.InvalidTangents, i);
            if (hasColors && Vector4.Clamp(v.Color, Vector4.Zero, Vector4.One) != v.Color)
                samples.Add(GeometryIssue.InvalidColors, i);
            if (canonical.TryAdd(v.Position, i))
            {
                weld[i] = i;
                unique++;
                continue;
            }
            int other = weld[i] = canonical[v.Position];
            ref readonly var first = ref points[other];
            if (v.Equals(first) || !split.Add(v)) samples.Add(GeometryIssue.RepeatedVertices, i);
            else unique++;
            if (v.Normal != first.Normal) marks[other] |= NormalSeam;
            if (v.Uv0 != first.Uv0 || v.Uv1 != first.Uv1 || v.Uv2 != first.Uv2 || v.Uv3 != first.Uv3)
                marks[other] |= UvSeam;
            if (v.Tangent != first.Tangent || v.Color != first.Color) marks[other] |= AttributeSeam;
        }
        return (canonical.Count, unique);
    }

    static double Faces(MeshPart part, int[] weld, Edge[] edges, Vector3[] directions, Cases cases,
        float scale, CancellationToken ct, out int n, out ulong signature)
    {
        var seen = new HashSet<(int,int,int)>(part.Triangles);
        var used = new bool[part.Vertices.Length];
        var points = part.Vertices;
        bool normals = part.Has(MeshChannels.Normal);
        double area = 0;
        n = 0;
        signature = 0;
        var ix = part.Indices;
        for (int j = 0; j < part.Triangles; j++)
        {
            if ((j & 8191) == 0) ct.ThrowIfCancellationRequested();
            int i = j*3;
            int x = ix[i], y = ix[i+1], z = ix[i+2];
            used[x] = used[y] = used[z] = true;
            int a = weld[x], b = weld[y], c = weld[z];
            var p = points[x].Position;
            var q = points[y].Position;
            var r = points[z].Position;
            var normal = Vector3.Cross((q - p)*scale, (r - p)*scale);
            float length = normal.Length();
            if (a == b || b == c || c == a || length <= 1e-16f)
            {
                cases.Add(GeometryIssue.DegenerateFaces, x, y, z);
                continue;
            }
            area += length / (2.0 * scale * scale);
            directions[j] = normal /= length;
            if (normals && Vector3.Dot(normal, points[x].Normal + points[y].Normal + points[z].Normal) < -.01f)
                cases.Add(GeometryIssue.OpposedNormals, x,y,z);
            edges[n++] = new(a, b, j);
            edges[n++] = new(b, c, j);
            edges[n++] = new(c, a, j);
            Order(ref a, ref b, ref c);
            if (!seen.Add((a,b,c))) cases.Add(GeometryIssue.RepeatedFaces, x,y,z);
            // Order-independent in this run, for advisory overlapping-part diagnostics only.
            int h0 = p.GetHashCode(), h1 = q.GetHashCode(), h2 = r.GetHashCode();
            Order(ref h0, ref h1, ref h2);
            signature += ((ulong)(uint)HashCode.Combine(h0,h1,h2) << 32) | (uint)HashCode.Combine(h2,h0,h1);
        }
        for (int i = 0; i < used.Length; i++) if (!used[i]) cases.Add(GeometryIssue.UnusedVertices, i);
        return area;
    }

    static void Order(ref int a, ref int b, ref int c)
    {
        if (a > b) (a,b) = (b,a);
        if (b > c) (b,c) = (c,b);
        if (a > b) (a,b) = (b,a);
    }

    static int Classify(Edge[] edges, int n, Vector3[] directions, Cases cases, VertexMark[] marks, CancellationToken ct)
    {
        // Sort each block separately so cancellation can stop multi-million-edge scans.
        const int block = 512 * 1024;
        for (int i = 0; i < n; i += block)
        {
            ct.ThrowIfCancellationRequested();
            Array.Sort(edges, i, Math.Min(n - i, block));
        }
        if (n > block)
        {
            var aux = new Edge[n];
            for (int width = block; width < n; width *= 2)
            {
                for (int start = 0; start < n; start += 2 * width)
                {
                    int mid = Math.Min(start + width, n), end = Math.Min(start + 2*width, n);
                    int left = start, right = mid;
                    for (int i = start; i < end; i++)
                    {
                        if ((i & 65535) == 0) ct.ThrowIfCancellationRequested();
                        aux[i] = left < mid && (right == end || edges[left].CompareTo(edges[right]) <= 0)
                            ? edges[left++] : edges[right++];
                    }
                }
                (edges,aux) = (aux,edges);
            }
        }
        int open = 0;
        for (int i = 0; i < n;)
        {
            if ((i & 8191) <= 1) ct.ThrowIfCancellationRequested();
            var edge = edges[i];
            int j = i + 1;
            while (j < n && edges[j].CompareTo(edge) == 0) j++;
            VertexMark flag = None;
            if (j - i == 1) { flag = Boundary; open++; }
            else if (j - i > 2)
            {
                cases.Add(GeometryIssue.NonManifold, edge.A, edge.B);
                flag = NonManifold;
            }
            else
            {
                var second = edges[i+1];
                if ((edge.Signed >= 0) == (second.Signed >= 0))
                    cases.Add(GeometryIssue.InconsistentWinding, edge.A, edge.B);
                if (Vector3.Dot(directions[edge.Face], directions[second.Face]) < .7660444f)
                    flag = Crease;
            }
            marks[edge.A] |= flag;
            marks[edge.B] |= flag;
            i = j;
        }
        return open;
    }

    static void Supports(MeshVertex[] points, VertexMark[] marks, CancellationToken ct)
    {
        // Keep extrema in 26 directions for the optional silhouette constraint.
        for (int x = -1; x <= 1; x++)
        for (int y = -1; y <= 1; y++)
        for (int z = -1; z <= 1; z++)
        {
            if (x == 0 && y == 0 && z == 0) continue;
            var direction = new Vector3(x,y,z);
            float best = float.NegativeInfinity;
            int index = 0;
            for (int i = 0; i < points.Length; i++)
            {
                if ((i & 65535) == 0) ct.ThrowIfCancellationRequested();
                float dot = Vector3.Dot(direction, points[i].Position);
                if (dot > best) { best = dot; index = i; }
            }
            marks[index] |= Support;
        }
    }
}
