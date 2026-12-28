using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl.mineImator;

namespace MineImatorSimplyRemade.core.mdl.meshes;

internal static class GreedyExtrusion
{
    internal static bool TryAppend(List<vec3> vertices, List<vec3> normals, List<vec2> uvs,
        List<uint> indices, byte[] pixels, int imageWidth, int imageHeight,
        int startX, int startY, int width, int height, byte threshold,
        vec3 from, vec3 to, float back, float front, bool mirror, bool invert,
        mat4 transform)
    {
        var occupied = new bool[checked(width * height)];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                byte alpha = pixels[((startY + y) * imageWidth + startX + x) * 4 + 3];
                // Reordering partially transparent faces changes their depth-writing blend.
                if (alpha >= threshold && alpha < 255) return false;
                occupied[y * width + x] = alpha >= threshold;
            }

        bool Solid(int x, int y) => x >= 0 && y >= 0 && x < width && y < height && occupied[y * width + x];
        float X(int x) => mirror
            ? to.x - x * (to.x - from.x) / width
            : from.x + x * (to.x - from.x) / width;
        float Y(int y) => to.y - y * (to.y - from.y) / height;
        float U(float x) => (startX + x) / imageWidth;
        float V(float y) => (startY + y) / imageHeight;

        void Quad(vec3 a, vec3 b, vec3 c, vec3 d, vec2 ua, vec2 ub, vec2 uc, vec2 ud)
        {
            a = BendHelper.TransformPoint(transform, a);
            b = BendHelper.TransformPoint(transform, b);
            c = BendHelper.TransformPoint(transform, c);
            d = BendHelper.TransformPoint(transform, d);
            uint first = (uint)vertices.Count;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            vec3 cross = vec3.Cross(b - a, c - a);
            vec3 normal = cross.LengthSqr < 1e-10f ? vec3.UnitY : cross.Normalized;
            if (invert) normal = -normal;
            normals.Add(normal); normals.Add(normal); normals.Add(normal); normals.Add(normal);
            uvs.Add(ua); uvs.Add(ub); uvs.Add(uc); uvs.Add(ud);
            if (invert)
                indices.AddRange([first, first + 2, first + 1, first, first + 3, first + 2]);
            else
                indices.AddRange([first, first + 1, first + 2, first, first + 2, first + 3]);
        }

        void Faces(int x, int y, int w, int h)
        {
            float left = mirror ? X(x + w) : X(x);
            float right = mirror ? X(x) : X(x + w);
            float top = Y(y), bottom = Y(y + h);
            float ul = mirror ? U(x + w) : U(x), ur = mirror ? U(x) : U(x + w);
            float vt = V(y), vb = V(y + h);
            Quad(new(left, bottom, front), new(right, bottom, front), new(right, top, front), new(left, top, front),
                new(ul, vb), new(ur, vb), new(ur, vt), new(ul, vt));
            Quad(new(right, bottom, back), new(left, bottom, back), new(left, top, back), new(right, top, back),
                new(ur, vb), new(ul, vb), new(ul, vt), new(ur, vt));
        }

        var covered = new bool[occupied.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                if (!Solid(x, y) || covered[y * width + x]) continue;
                int w = 1;
                while (x + w < width && Solid(x + w, y) && !covered[y * width + x + w]) w++;
                int h = 1;
                while (y + h < height)
                {
                    int column = 0;
                    while (column < w && Solid(x + column, y + h) && !covered[(y + h) * width + x + column])
                        column++;
                    if (column != w) break;
                    h++;
                }
                for (int row = 0; row < h; row++)
                    Array.Fill(covered, true, (y + row) * width + x, w);
                Faces(x, y, w, h);
            }
        }

        // Silhouette strips keep the perpendicular UV at the source pixel's centre.
        for (int x = 0; x < width; x++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int y = 0;
                while (y < height)
                {
                    if (!Solid(x, y) || Solid(x + side, y)) { y++; continue; }
                    int first = y++;
                    while (y < height && Solid(x, y) && !Solid(x + side, y)) y++;
                    float edge = X(side < 0 ? x : x + 1);
                    float top = Y(first), bottom = Y(y), u = U(x + .5f);
                    bool left = mirror ? side > 0 : side < 0;
                    if (left)
                        Quad(new(edge, bottom, back), new(edge, bottom, front), new(edge, top, front), new(edge, top, back),
                            new(u, V(y)), new(u, V(y)), new(u, V(first)), new(u, V(first)));
                    else
                        Quad(new(edge, bottom, front), new(edge, bottom, back), new(edge, top, back), new(edge, top, front),
                            new(u, V(y)), new(u, V(y)), new(u, V(first)), new(u, V(first)));
                }
            }
        }
        for (int y = 0; y < height; y++)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                int x = 0;
                while (x < width)
                {
                    if (!Solid(x, y) || Solid(x, y + side)) { x++; continue; }
                    int first = x++;
                    while (x < width && Solid(x, y) && !Solid(x, y + side)) x++;
                    float left = mirror ? X(x) : X(first), right = mirror ? X(first) : X(x);
                    float ul = mirror ? U(x) : U(first), ur = mirror ? U(first) : U(x);
                    float edge = Y(side < 0 ? y : y + 1), v = V(y + .5f);
                    if (side < 0)
                        Quad(new(left, edge, front), new(right, edge, front), new(right, edge, back), new(left, edge, back),
                            new(ul, v), new(ur, v), new(ur, v), new(ul, v));
                    else
                        Quad(new(left, edge, back), new(right, edge, back), new(right, edge, front), new(left, edge, front),
                            new(ul, v), new(ur, v), new(ur, v), new(ul, v));
                }
            }
        }
        return true;
    }
}
