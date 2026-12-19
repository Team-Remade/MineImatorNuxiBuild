using MineImatorSimplyRemade.core.math;

namespace MineImatorSimplyRemade.core.mdl.meshes;

internal sealed record BevelGeometryData(vec3[] Vertices, vec3[] Normals, vec2[] TexCoords, float Width);

internal static class BevelGeometry
{
    private const int MaximumInputVertices = 2048;
    private const int MaximumInputTriangles = 4096;
    private const int MaximumOutputVertices = 600_000;

    private sealed class Face(vec3 normal, float plane)
    {
        public vec3 Normal { get; } = normal;
        public float Plane { get; } = plane;
        public List<int> Boundary { get; } = [];
        public Dictionary<int, vec2> Uvs { get; } = [];
        public Dictionary<int, vec3> Inset { get; } = [];
        public Dictionary<(int Low, int High), List<EdgeUse>> Edges { get; } = [];
    }

    private sealed record Triangle(int A, int B, int C, int Face);
    private readonly record struct EdgeUse(int Face, int From, int To);
    private readonly record struct CornerSample(vec3 Position, vec3 Normal);
    private readonly record struct Cell(long X, long Y, long Z);

    public static bool TryBuild(IReadOnlyList<vec3> vertices, IReadOnlyList<vec2> texCoords,
        uint[]? indices, float requestedWidth, int segments, out BevelGeometryData? geometry,
        out string reason)
    {
        geometry = null;
        if (!float.IsFinite(requestedWidth) || requestedWidth <= 0f)
        {
            reason = "Bevel width must be greater than zero.";
            return false;
        }
        if (segments is < 1 or > 12)
        {
            reason = "Bevel segments must be from 1 to 12.";
            return false;
        }

        int indexCount = indices is { Length: > 0 } ? indices.Length : vertices.Count;
        if (indexCount < 12 || indexCount % 3 != 0 || indexCount / 3 > MaximumInputTriangles)
        {
            reason = "Bevel needs a closed mesh with at most 4,096 triangles.";
            return false;
        }
        if (indices is { Length: > 0 } && indices.Any(index => index >= vertices.Count))
        {
            reason = "Bevel mesh index is outside the vertex list.";
            return false;
        }

        var boundsMin = new vec3(float.PositiveInfinity);
        var boundsMax = new vec3(float.NegativeInfinity);
        foreach (vec3 vertex in vertices)
        {
            if (!Finite(vertex))
            {
                reason = "Bevel requires finite vertex positions.";
                return false;
            }
            boundsMin = vec3.Min(boundsMin, vertex);
            boundsMax = vec3.Max(boundsMax, vertex);
        }
        float scale = (boundsMax - boundsMin).Length;
        if (!float.IsFinite(scale) || scale <= 1e-8f)
        {
            reason = "Bevel needs a three-dimensional mesh.";
            return false;
        }
        float tolerance = Math.Max(scale * 1e-6f, 1e-7f);
        float toleranceSquared = tolerance * tolerance;

        var welded = new List<vec3>();
        var sourceIndices = new int[vertices.Count];
        var cells = new Dictionary<Cell, List<int>>();
        for (int i = 0; i < vertices.Count; i++)
        {
            vec3 vertex = vertices[i];
            Cell cell = ToCell(vertex, tolerance);
            int match = -1;
            for (long x = -1; x <= 1 && match < 0; x++)
                for (long y = -1; y <= 1 && match < 0; y++)
                    for (long z = -1; z <= 1 && match < 0; z++)
                    {
                        if (!cells.TryGetValue(new Cell(cell.X + x, cell.Y + y, cell.Z + z), out var candidates)) continue;
                        foreach (int candidate in candidates)
                            if ((welded[candidate] - vertex).LengthSqr <= toleranceSquared)
                            {
                                match = candidate;
                                break;
                            }
                    }
            if (match < 0)
            {
                match = welded.Count;
                welded.Add(vertex);
                if (welded.Count > MaximumInputVertices)
                {
                    reason = "Bevel needs a mesh with at most 2,048 welded vertices.";
                    return false;
                }
                if (!cells.TryGetValue(cell, out var candidates)) cells.Add(cell, candidates = []);
                candidates.Add(match);
            }
            sourceIndices[i] = match;
        }

        if (welded.Count < 4)
        {
            reason = "Bevel needs a closed three-dimensional mesh.";
            return false;
        }

        vec3 centroid = vec3.Zero;
        foreach (vec3 vertex in welded) centroid += vertex;
        centroid /= welded.Count;

        var faces = new List<Face>();
        var triangles = new List<Triangle>(indexCount / 3);
        int SourceIndex(int index) => indices is { Length: > 0 } ? (int)indices[index] : index;
        vec2 Uv(int sourceIndex) => sourceIndex < texCoords.Count ? texCoords[sourceIndex] : vec2.Zero;
        for (int i = 0; i < indexCount; i += 3)
        {
            int sourceA = SourceIndex(i), sourceB = SourceIndex(i + 1), sourceC = SourceIndex(i + 2);
            int a = sourceIndices[sourceA], b = sourceIndices[sourceB], c = sourceIndices[sourceC];
            if (a == b || b == c || c == a)
            {
                reason = "Bevel cannot process degenerate triangles.";
                return false;
            }
            vec3 normal = vec3.Cross(welded[b] - welded[a], welded[c] - welded[a]).NormalizedSafe;
            if (normal.LengthSqr < 0.5f)
            {
                reason = "Bevel cannot process degenerate triangles.";
                return false;
            }
            if (vec3.Dot(normal, centroid - welded[a]) > 0f)
            {
                (b, c) = (c, b);
                (sourceB, sourceC) = (sourceC, sourceB);
                normal = -normal;
            }

            float plane = vec3.Dot(normal, welded[a]);
            int faceIndex = faces.FindIndex(face => vec3.Dot(face.Normal, normal) > 0.99999f &&
                MathF.Abs(face.Plane - plane) <= tolerance * 4f);
            if (faceIndex < 0)
            {
                faceIndex = faces.Count;
                faces.Add(new Face(normal, plane));
            }
            Face face = faces[faceIndex];
            face.Uvs.TryAdd(a, Uv(sourceA));
            face.Uvs.TryAdd(b, Uv(sourceB));
            face.Uvs.TryAdd(c, Uv(sourceC));
            triangles.Add(new Triangle(a, b, c, faceIndex));

        }

        if (faces.Count < 4)
        {
            reason = "Bevel needs a closed three-dimensional convex mesh.";
            return false;
        }

        var edgeUses = new Dictionary<(int Low, int High), List<EdgeUse>>();
        foreach (Triangle triangle in triangles)
        {
            AddFaceEdge(triangle.Face, triangle.A, triangle.B);
            AddFaceEdge(triangle.Face, triangle.B, triangle.C);
            AddFaceEdge(triangle.Face, triangle.C, triangle.A);
        }

        foreach (var uses in edgeUses.Values)
        {
            if (uses.Count != 2 || uses[0].From != uses[1].To || uses[0].To != uses[1].From)
            {
                reason = "Bevel only supports closed, consistently wound meshes.";
                return false;
            }
        }

        foreach (Face face in faces)
        {
            var next = new Dictionary<int, int>();
            foreach (var uses in face.Edges.Values)
            {
                if (uses.Count != 1) continue;
                EdgeUse boundaryEdge = uses[0];
                if (!next.TryAdd(boundaryEdge.From, boundaryEdge.To))
                {
                    reason = "Bevel could not reconstruct a planar face boundary.";
                    return false;
                }
            }
            if (next.Count < 3)
            {
                reason = "Bevel could not reconstruct a planar face boundary.";
                return false;
            }
            int start = next.Keys.First(), current = start;
            do
            {
                face.Boundary.Add(current);
                if (!next.TryGetValue(current, out current) || face.Boundary.Count > next.Count)
                {
                    reason = "Bevel could not reconstruct a planar face boundary.";
                    return false;
                }
            } while (current != start);
            if (face.Boundary.Count != next.Count)
            {
                reason = "Bevel only supports convex faces without holes.";
                return false;
            }
        }

        foreach (Face face in faces)
            foreach (vec3 vertex in welded)
                if (vec3.Dot(face.Normal, vertex) - face.Plane > tolerance * 8f)
                {
                    reason = "Bevel only supports convex meshes.";
                    return false;
                }

        float minimumEdge = float.PositiveInfinity;
        foreach (var key in edgeUses.Keys)
        {
            float length = (welded[key.High] - welded[key.Low]).Length;
            if (length > tolerance) minimumEdge = Math.Min(minimumEdge, length);
        }
        if (!float.IsFinite(minimumEdge))
        {
            reason = "Bevel needs non-zero mesh edges.";
            return false;
        }

        var bevelEdges = new List<(int A, int B, int FaceA, int FaceB)>();
        foreach (var uses in edgeUses.Values)
            if (uses[0].Face != uses[1].Face)
                bevelEdges.Add((uses[0].From, uses[0].To, uses[0].Face, uses[1].Face));

        float width = Math.Min(requestedWidth, minimumEdge * 0.45f);
        if (!BuildAtWidth(width, out geometry, out reason))
        {
            float low = 0f, high = width;
            BevelGeometryData? best = null;
            for (int iteration = 0; iteration < 16; iteration++)
            {
                float candidate = (low + high) * 0.5f;
                if (candidate <= tolerance * 2f) break;
                if (BuildAtWidth(candidate, out var built, out _))
                {
                    low = candidate;
                    best = built;
                }
                else high = candidate;
            }
            if (best == null)
            {
                geometry = null;
                return false;
            }
            geometry = best;
        }
        reason = "";
        return true;

        void AddFaceEdge(int faceIndex, int from, int to)
        {
            var key = from < to ? (from, to) : (to, from);
            Face face = faces[faceIndex];
            if (!face.Edges.TryGetValue(key, out var faceUses)) face.Edges.Add(key, faceUses = []);
            faceUses.Add(new EdgeUse(faceIndex, from, to));
            if (!edgeUses.TryGetValue(key, out var uses)) edgeUses.Add(key, uses = []);
            uses.Add(new EdgeUse(faceIndex, from, to));
        }

        bool BuildAtWidth(float bevelWidth, out BevelGeometryData? result, out string buildReason)
        {
            result = null;
            buildReason = "Bevel width collapses one or more faces.";
            foreach (Face face in faces)
            {
                for (int i = 0; i < face.Boundary.Count; i++)
                {
                    int previous = face.Boundary[(i + face.Boundary.Count - 1) % face.Boundary.Count];
                    int vertex = face.Boundary[i];
                    int next = face.Boundary[(i + 1) % face.Boundary.Count];
                    vec3 incoming = (welded[vertex] - welded[previous]).NormalizedSafe;
                    vec3 outgoing = (welded[next] - welded[vertex]).NormalizedSafe;
                    vec3 inwardA = vec3.Cross(face.Normal, incoming).NormalizedSafe;
                    vec3 inwardB = vec3.Cross(face.Normal, outgoing).NormalizedSafe;
                    vec3 bisector = (inwardA + inwardB).NormalizedSafe;
                    float cosine = vec3.Dot(bisector, inwardA);
                    if (cosine <= 1e-4f) return false;
                    face.Inset[vertex] = welded[vertex] + bisector * (bevelWidth / cosine);
                }
                for (int i = 0; i < face.Boundary.Count; i++)
                {
                    vec3 a = face.Inset[face.Boundary[i]];
                    vec3 b = face.Inset[face.Boundary[(i + 1) % face.Boundary.Count]];
                    if ((b - a).Length <= tolerance) return false;
                }
            }

            var outputVertices = new List<vec3>();
            var outputNormals = new List<vec3>();
            var outputUvs = new List<vec2>();
            var cornerSamples = new Dictionary<int, List<CornerSample>>();
            bool outputOverflow = false;

            foreach (Face face in faces)
            {
                var boundary = face.Boundary;
                for (int i = 1; i + 1 < boundary.Count; i++)
                    AddTriangle(face.Inset[boundary[0]], face.Inset[boundary[i]], face.Inset[boundary[i + 1]],
                        face.Normal, face.Normal, face.Normal, face.Uvs[boundary[0]], face.Uvs[boundary[i]],
                        face.Uvs[boundary[i + 1]], face.Normal);
            }

            foreach (var edge in bevelEdges)
            {
                Face faceA = faces[edge.FaceA], faceB = faces[edge.FaceB];
                vec3 normalA = faceA.Normal, normalB = faceB.Normal;
                float[] profile = Enumerable.Range(0, segments + 1).Select(step => step / (float)segments).ToArray();
                if (segments > 1 && segments % 2 != 0)
                    profile = profile.Append(0.5f).Order().ToArray();
                vec3[] arcAtA = EdgeArc(edge.A, edge.FaceA, edge.FaceB, profile);
                vec3[] arcAtB = EdgeArc(edge.B, edge.FaceA, edge.FaceB, profile);
                for (int sample = 0; sample < profile.Length; sample++)
                {
                    float t = profile[sample];
                    vec3 normal = Slerp(normalA, normalB, t);
                    AddCornerSample(edge.A, new CornerSample(arcAtA[sample], normal));
                    AddCornerSample(edge.B, new CornerSample(arcAtB[sample], normal));
                }
                for (int segment = 0; segment + 1 < profile.Length; segment++)
                {
                    float t0 = profile[segment], t1 = profile[segment + 1];
                    vec3 n0 = Slerp(normalA, normalB, t0), n1 = Slerp(normalA, normalB, t1);
                    int uvFace = t0 >= 0.5f && segments > 1 ? edge.FaceB : edge.FaceA;
                    vec2 ua = faces[uvFace].Uvs[edge.A], ub = faces[uvFace].Uvs[edge.B];
                    AddQuad(arcAtA[segment], arcAtA[segment + 1], arcAtB[segment + 1], arcAtB[segment],
                        n0, n1, n1, n0, ua, ua, ub, ub,
                        (n0 + n1).NormalizedSafe);
                }

                vec3[] EdgeArc(int vertex, int firstFace, int secondFace, float[] profile)
                {
                    Face first = faces[firstFace], second = faces[secondFace];
                    vec3 a = first.Inset[vertex], b = second.Inset[vertex];
                    vec3 edgeDirection = (welded[edge.B] - welded[edge.A]).NormalizedSafe;
                    float parameter = (vec3.Dot((a + b) * 0.5f - welded[edge.A], edgeDirection) /
                                       (welded[edge.B] - welded[edge.A]).Length);
                    vec3 edgePoint = welded[edge.A] + edgeDirection * (Math.Clamp(parameter, 0f, 1f) *
                        (welded[edge.B] - welded[edge.A]).Length);
                    float normalDot = Math.Clamp(vec3.Dot(first.Normal, second.Normal), -0.999f, 0.9999f);
                    vec3 center = edgePoint - (first.Normal + second.Normal) * (bevelWidth / (1f + normalDot));
                    vec3 radialA = a - center, radialB = b - center;
                    float radius = (radialA.Length + radialB.Length) * 0.5f;
                    if (!float.IsFinite(radius) || radius <= tolerance)
                        return profile.Select(t => vec3.Lerp(a, b, t)).ToArray();
                    var arc = new vec3[profile.Length];
                    for (int step = 0; step < profile.Length; step++)
                    {
                        float t = profile[step];
                        vec3 direction = Slerp(radialA.NormalizedSafe, radialB.NormalizedSafe, t);
                        arc[step] = center + direction * radius;
                    }
                    arc[0] = a;
                    arc[^1] = b;
                    return arc;
                }

            }

            foreach (var (vertex, samples) in cornerSamples)
            {
                var adjacentFaces = new HashSet<int>();
                foreach (var uses in edgeUses.Values)
                    if (uses[0].From == vertex || uses[0].To == vertex)
                    {
                        adjacentFaces.Add(uses[0].Face);
                        adjacentFaces.Add(uses[1].Face);
                    }
                vec3 averageNormal = vec3.Zero;
                foreach (int faceIndex in adjacentFaces) averageNormal += faces[faceIndex].Normal;
                averageNormal = averageNormal.NormalizedSafe;
                if (averageNormal.LengthSqr < 0.5f) continue;
                List<CornerSample> ring = SortAndDeduplicate(samples, averageNormal, bevelWidth);
                if (ring.Count < 3) continue;
                vec3 center = segments == 1
                    ? ring.Aggregate(vec3.Zero, (sum, point) => sum + point.Position) / ring.Count
                    : FindCornerCenter(vertex, adjacentFaces, averageNormal, bevelWidth) + averageNormal * bevelWidth;
                vec2 centerUv = faces[adjacentFaces.First()].Uvs[vertex];
                vec3 centerNormal = averageNormal;
                for (int i = 0; i < ring.Count; i++)
                {
                    CornerSample a = ring[i], b = ring[(i + 1) % ring.Count];
                    AddTriangle(center, a.Position, b.Position, centerNormal, a.Normal, b.Normal,
                        centerUv, centerUv, centerUv, averageNormal);
                }
            }

            if (outputOverflow)
            {
                buildReason = "Bevel output exceeds the supported geometry limit.";
                return false;
            }
            if (outputVertices.Count == 0)
            {
                buildReason = "Bevel could not create valid surface geometry.";
                return false;
            }
            result = new BevelGeometryData(outputVertices.ToArray(), outputNormals.ToArray(), outputUvs.ToArray(), bevelWidth);
            buildReason = "";
            return true;

            vec3 FindCornerCenter(int vertex, HashSet<int> adjacentFaces, vec3 averageNormal, float amount)
            {
                var normals = adjacentFaces.Select(index => faces[index].Normal).ToArray();
                for (int i = 0; i < normals.Length; i++)
                    for (int j = i + 1; j < normals.Length; j++)
                        for (int k = j + 1; k < normals.Length; k++)
                        {
                            vec3 a = normals[i], b = normals[j], c = normals[k];
                            float determinant = vec3.Dot(a, vec3.Cross(b, c));
                            if (MathF.Abs(determinant) < 1e-4f) continue;
                            vec3 point = welded[vertex];
                            float ra = vec3.Dot(a, point) - amount;
                            float rb = vec3.Dot(b, point) - amount;
                            float rc = vec3.Dot(c, point) - amount;
                            return (vec3.Cross(b, c) * ra + vec3.Cross(c, a) * rb + vec3.Cross(a, b) * rc) / determinant;
                        }
                return welded[vertex] - averageNormal * amount;
            }

            List<CornerSample> SortAndDeduplicate(List<CornerSample> samples, vec3 averageNormal, float amount)
            {
                float mergeDistance = Math.Max(tolerance * 4f, amount * 1e-5f);
                var unique = new List<CornerSample>();
                foreach (CornerSample sample in samples)
                    if (unique.All(existing => (existing.Position - sample.Position).LengthSqr > mergeDistance * mergeDistance))
                        unique.Add(sample);
                vec3 center = unique.Aggregate(vec3.Zero, (sum, point) => sum + point.Position) / unique.Count;
                vec3 axis = averageNormal;
                vec3 reference = MathF.Abs(axis.y) < 0.9f ? vec3.UnitY : vec3.UnitX;
                vec3 u = vec3.Cross(axis, reference).NormalizedSafe;
                vec3 v = vec3.Cross(axis, u).NormalizedSafe;
                return unique.OrderBy(point => MathF.Atan2(vec3.Dot(point.Position - center, v),
                    vec3.Dot(point.Position - center, u))).ToList();
            }

            void AddCornerSample(int vertex, CornerSample sample)
            {
                if (!cornerSamples.TryGetValue(vertex, out var samples)) cornerSamples.Add(vertex, samples = []);
                samples.Add(sample);
            }

            void AddQuad(vec3 a, vec3 b, vec3 c, vec3 d, vec3 na, vec3 nb, vec3 nc, vec3 nd,
                vec2 ua, vec2 ub, vec2 uc, vec2 ud, vec3 expected)
            {
                AddTriangle(a, b, c, na, nb, nc, ua, ub, uc, expected);
                AddTriangle(a, c, d, na, nc, nd, ua, uc, ud, expected);
            }

            void AddTriangle(vec3 a, vec3 b, vec3 c, vec3 na, vec3 nb, vec3 nc,
                vec2 ua, vec2 ub, vec2 uc, vec3 expected)
            {
                if (outputVertices.Count + 3 > MaximumOutputVertices)
                {
                    outputOverflow = true;
                    return;
                }
                if (vec3.Dot(vec3.Cross(b - a, c - a), expected) < 0f)
                    (b, c, nb, nc, ub, uc) = (c, b, nc, nb, uc, ub);
                outputVertices.Add(a); outputVertices.Add(b); outputVertices.Add(c);
                outputNormals.Add(na.NormalizedSafe); outputNormals.Add(nb.NormalizedSafe); outputNormals.Add(nc.NormalizedSafe);
                outputUvs.Add(ua); outputUvs.Add(ub); outputUvs.Add(uc);
            }
        }
    }

    private static Cell ToCell(vec3 point, float size) => new(
        checked((long)Math.Floor(point.x / size)),
        checked((long)Math.Floor(point.y / size)),
        checked((long)Math.Floor(point.z / size)));

    private static vec3 Slerp(vec3 a, vec3 b, float t)
    {
        a = a.NormalizedSafe;
        b = b.NormalizedSafe;
        float dot = Math.Clamp(vec3.Dot(a, b), -1f, 1f);
        if (dot > 0.9995f) return vec3.Lerp(a, b, t).NormalizedSafe;
        float angle = MathF.Acos(dot);
        float sine = MathF.Sin(angle);
        if (MathF.Abs(sine) < 1e-6f) return a;
        return (a * (MathF.Sin((1f - t) * angle) / sine) + b * (MathF.Sin(t * angle) / sine)).NormalizedSafe;
    }

    private static bool Finite(vec3 value) =>
        float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z);
}