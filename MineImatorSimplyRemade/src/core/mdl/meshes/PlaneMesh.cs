using MineImatorSimplyRemade.core.math;
using Silk.NET.OpenGL;

namespace MineImatorSimplyRemade.core.mdl.meshes;

public enum PlaneOrientation
{
    XY,
    XZ
}

public class PlaneMesh : Mesh
{
    public float Width { get; set; }
    public float Height { get; set; }
    public PlaneOrientation Orientation { get; set; }
    public int Subdivisions { get; private set; } = 1;
    
    public PlaneMesh(GL gl, float width, float height, PlaneOrientation orientation) : base(gl)
    {
        Width = width;
        Height = height;
        Orientation = orientation;
        
        GenerateVertices();
        Upload();
    }

    public PlaneMesh(float width, float height, PlaneOrientation orientation, GL gl, IEnumerable<vec3> vertices, IEnumerable<vec3>? normals = null, uint[]? indices = null) : base(gl, vertices, normals, indices)
    {
        Width = width;
        Height = height;
        Orientation = orientation;
    }

    public void SetOrientation(PlaneOrientation orientation)
    {
        if (Orientation == orientation)
            return;

        Orientation = orientation;
        Vertices.Clear();
        Normals.Clear();
        TexCoords.Clear();
        Indices = null;

        GenerateVertices();
        Upload();
    }

    public void SetSubdivisions(int subdivisions)
    {
        subdivisions = Math.Clamp(subdivisions, 1, 256);
        if (Subdivisions == subdivisions)
            return;

        Subdivisions = subdivisions;
        Vertices.Clear();
        Normals.Clear();
        TexCoords.Clear();
        Indices = null;
        GenerateVertices();
        Upload();
    }

    private PlaneMesh(GL gl, PlaneMesh source) : base(gl)
    {
        Width = source.Width;
        Height = source.Height;
        Orientation = source.Orientation;
        Subdivisions = source.Subdivisions;
    }

    protected override Mesh CreateCloneGeometry(GL gl) => new PlaneMesh(gl, this);
    
    protected sealed override void GenerateVertices()
    {
        var grid = CreateGeometry(Width, Height, Orientation, Subdivisions);
        Vertices.AddRange(grid.Vertices);
        Normals.AddRange(grid.Normals);
        TexCoords.AddRange(grid.TexCoords);
        Indices = grid.Indices;
    }

    internal static (vec3[] Vertices, vec3[] Normals, vec2[] TexCoords, uint[] Indices) CreateGeometry(
        float width, float height, PlaneOrientation orientation, int subdivisions)
    {
        subdivisions = Math.Clamp(subdivisions, 1, 256);
        float halfWidth = width / 2f;
        float halfHeight = height / 2f;
        vec3 frontNormal = orientation == PlaneOrientation.XY ? new vec3(0, 0, 1) : new vec3(0, 1, 0);
        int side = subdivisions + 1;
        var vertices = new vec3[checked(side * side)];
        var normals = new vec3[vertices.Length];
        var texCoords = new vec2[vertices.Length];
        var indices = new uint[checked(subdivisions * subdivisions * 6)];
        int vertex = 0;
        for (int row = 0; row <= subdivisions; row++)
        for (int column = 0; column <= subdivisions; column++)
        {
            float x = halfWidth * (1f - 2f * column / subdivisions);
            float vertical = halfHeight * (1f - 2f * row / subdivisions);
            vertices[vertex] = orientation == PlaneOrientation.XY
                ? new vec3(x, vertical, 0f)
                : new vec3(x, 0f, vertical);
            texCoords[vertex] = new vec2(1f - (float)column / subdivisions, 1f - (float)row / subdivisions);
            normals[vertex++] = frontNormal;
        }

        int write = 0;
        for (int row = 0; row < subdivisions; row++)
        for (int column = 0; column < subdivisions; column++)
        {
            uint topRight = (uint)(row * side + column);
            uint topLeft = topRight + 1;
            uint bottomRight = topRight + (uint)side;
            uint bottomLeft = bottomRight + 1;
            if (orientation == PlaneOrientation.XY)
            {
                indices[write++] = topRight; indices[write++] = topLeft; indices[write++] = bottomLeft;
                indices[write++] = topRight; indices[write++] = bottomLeft; indices[write++] = bottomRight;
            }
            else
            {
                indices[write++] = topRight; indices[write++] = bottomRight; indices[write++] = bottomLeft;
                indices[write++] = topRight; indices[write++] = bottomLeft; indices[write++] = topLeft;
            }
        }
        return (vertices, normals, texCoords, indices);
    }
}
