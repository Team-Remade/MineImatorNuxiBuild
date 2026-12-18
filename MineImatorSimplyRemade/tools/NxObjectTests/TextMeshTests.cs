using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private sealed record TextMeshSample(float MinX, float Width, float Height, float Depth,
        float GlyphScaleX, float GlyphScaleY,
        int TextureWidth, int TextureHeight, byte[] Pixels, (int MinX, int MaxX, int Top, int Bottom)[] Lines);

    private static unsafe void TextMeshGraphics(Fixture fixture)
    {
        using var glContext = SdlGlContext.TryCreate("Text Mesh regression", 64, 64);
        Check(glContext != null, "Hidden OpenGL context");
        using var gl = glContext!.CreateGL();
        var obj = new SceneObject
        {
            ObjectType = "Text Mesh",
            SpawnCategory = "Primitives",
            TextMeshBaseString = "",
            TextMeshFontPath = "minecraftia",
            TextMeshFontSize = 64f,
            TextMeshExtrusionDepth = 0.2f,
            TextMeshAntialiasing = true
        };

        TextMeshSample Capture(string text, bool extruded, int alignment = 1)
        {
            obj.TextMeshStringOverride = text;
            obj.TextMeshExtruded = extruded;
            obj.TextMeshHorizontalAlignment = alignment;
            TextMeshFactory.Rebuild(obj, gl);
            var mesh = (ExtrudedItemMesh)obj.Visuals.Single();
            float minX = mesh.Vertices.Min(vertex => vertex.x);
            float maxX = mesh.Vertices.Max(vertex => vertex.x);
            float minY = mesh.Vertices.Min(vertex => vertex.y);
            float maxY = mesh.Vertices.Max(vertex => vertex.y);
            float minZ = mesh.Vertices.Min(vertex => vertex.z);
            float maxZ = mesh.Vertices.Max(vertex => vertex.z);
            byte[] pixels = new byte[mesh.TileWidth * mesh.TileHeight * 4];
            gl.BindTexture(GLEnum.Texture2D, mesh.AlphaMaskTextureId);
            fixed (byte* data = pixels)
                gl.GetTexImage(GLEnum.Texture2D, 0, PixelFormat.Rgba, PixelType.UnsignedByte, data);
            gl.BindTexture(GLEnum.Texture2D, 0);

            int minAlphaX = mesh.TileWidth, maxAlphaX = -1, minAlphaY = mesh.TileHeight, maxAlphaY = -1;
            var lines = new List<(int MinX, int MaxX, int Top, int Bottom)>();
            int lineTop = -1, lineBottom = -1, lineMinX = mesh.TileWidth, lineMaxX = -1;
            void FinishLine()
            {
                if (lineTop < 0) return;
                lines.Add((lineMinX, lineMaxX, lineTop, lineBottom));
                lineTop = -1;
                lineBottom = -1;
                lineMinX = mesh.TileWidth;
                lineMaxX = -1;
            }

            for (int y = 0; y < mesh.TileHeight; y++)
            {
                int rowMin = mesh.TileWidth, rowMax = -1;
                for (int x = 0; x < mesh.TileWidth; x++)
                {
                    if (pixels[(y * mesh.TileWidth + x) * 4 + 3] == 0) continue;
                    rowMin = Math.Min(rowMin, x);
                    rowMax = x;
                    minAlphaX = Math.Min(minAlphaX, x);
                    maxAlphaX = Math.Max(maxAlphaX, x);
                    minAlphaY = Math.Min(minAlphaY, y);
                    maxAlphaY = Math.Max(maxAlphaY, y);
                }

                if (rowMax < 0)
                {
                    FinishLine();
                    continue;
                }
                if (lineTop < 0) lineTop = y;
                lineBottom = y;
                lineMinX = Math.Min(lineMinX, rowMin);
                lineMaxX = Math.Max(lineMaxX, rowMax);
            }
            FinishLine();
            Check(maxAlphaX >= minAlphaX && maxAlphaY >= minAlphaY, "Text mask contains glyph coverage");

            float width = maxX - minX, height = maxY - minY;
            float maskWidth = maxAlphaX - minAlphaX + 1f, maskHeight = maxAlphaY - minAlphaY + 1f;
            return new TextMeshSample(minX, width, height, maxZ - minZ,
                width / (extruded ? maskWidth : mesh.TileWidth),
                height / (extruded ? maskHeight : mesh.TileHeight),
                mesh.TileWidth, mesh.TileHeight, pixels, lines.ToArray());
        }

        void ClearMeshes()
        {
            foreach (Mesh mesh in obj.Visuals.ToArray())
            {
                uint mask = mesh.AlphaMaskTextureId;
                obj.RemoveMesh(mesh);
                mesh.Dispose();
                if (mask != 0) MineImatorSimplyRemade.core.graphics.VeldridTextureAssets.Delete(gl, mask);
            }
        }

        try
        {
            foreach (bool extruded in new[] { false, true })
            {
                TextMeshSample shortText = Capture("A", extruded);
                TextMeshSample longText = Capture("AAAAAAAA", extruded);
                Check(MathF.Abs(shortText.GlyphScaleY - longText.GlyphScaleY) < 0.0001f,
                    $"{(extruded ? "Extruded" : "Flat")} glyph height stays fixed as a line grows");
                Check(MathF.Abs(shortText.GlyphScaleX - longText.GlyphScaleX) < 0.0001f,
                    $"{(extruded ? "Extruded" : "Flat")} glyph width stays fixed as a line grows");
                Check(longText.Width > shortText.Width * 3f,
                    $"{(extruded ? "Extruded" : "Flat")} mesh width grows with additional characters");
                Near(extruded ? 0.2f : 0f, shortText.Depth,
                    $"{(extruded ? "Extruded" : "Flat")} geometry preserves its authored Z depth");

                obj.TextMeshFontSize = 128f;
                TextMeshSample largerFont = Capture("A", extruded);
                Check(MathF.Abs(largerFont.GlyphScaleY / shortText.GlyphScaleY - 2f) < 0.01f,
                    $"{(extruded ? "Extruded" : "Flat")} font-size scaling remains effective");
                obj.TextMeshFontSize = 64f;

                TextMeshSample anchorLeft = Capture("AA", extruded, alignment: 0);
                TextMeshSample anchorCenter = Capture("AA", extruded, alignment: 1);
                TextMeshSample anchorRight = Capture("AA", extruded, alignment: 2);
                float anchorShift = anchorLeft.TextureWidth / 512f;
                Check(MathF.Abs(anchorLeft.MinX - anchorCenter.MinX - anchorShift) < 0.002f &&
                      MathF.Abs(anchorCenter.MinX - anchorRight.MinX - anchorShift) < 0.002f,
                    $"{(extruded ? "Extruded" : "Flat")} alignment preserves its object anchor");

                TextMeshSample threeLines = Capture("A\nA\nA", extruded);
                Equal(3, threeLines.Lines.Length, $"{(extruded ? "Extruded" : "Flat")} text creates three glyph rows");
                Check(threeLines.Height > shortText.Height * 2f,
                    $"{(extruded ? "Extruded" : "Flat")} mesh height grows for additional lines");
                Check(MathF.Abs(shortText.GlyphScaleY - threeLines.GlyphScaleY) < 0.0001f,
                    $"{(extruded ? "Extruded" : "Flat")} glyph height remains fixed across lines");

                TextMeshSample normalizedNewlines = Capture("A\r\nA\rA", extruded);
                Check(threeLines.Pixels.SequenceEqual(normalizedNewlines.Pixels),
                    $"{(extruded ? "Extruded" : "Flat")} CRLF and lone CR normalize to line breaks");
                TextMeshSample blankLine = Capture("A\n\nA", extruded);
                Equal(2, blankLine.Lines.Length, $"{(extruded ? "Extruded" : "Flat")} blank line retains vertical spacing");
                int normalGap = Math.Abs(threeLines.Lines[1].Top - threeLines.Lines[0].Top);
                int blankGap = Math.Abs(blankLine.Lines[1].Top - blankLine.Lines[0].Top);
                Check(blankGap > normalGap * 1.6f,
                    $"{(extruded ? "Extruded" : "Flat")} blank line preserves its line-height gap");

                TextMeshSample left = Capture("A\nAA", extruded, alignment: 0);
                TextMeshSample center = Capture("A\nAA", extruded, alignment: 1);
                TextMeshSample right = Capture("A\nAA", extruded, alignment: 2);
                static int ShortLineOffset(TextMeshSample sample)
                {
                    var shortLine = sample.Lines.MinBy(line => line.MaxX - line.MinX);
                    var longLine = sample.Lines.MaxBy(line => line.MaxX - line.MinX);
                    return shortLine.MinX - longLine.MinX;
                }

                Equal(0, ShortLineOffset(left), $"{(extruded ? "Extruded" : "Flat")} left alignment aligns shorter lines");
                Check(ShortLineOffset(center) > ShortLineOffset(left),
                    $"{(extruded ? "Extruded" : "Flat")} center alignment centers shorter lines");
                Check(ShortLineOffset(right) > ShortLineOffset(center),
                    $"{(extruded ? "Extruded" : "Flat")} right alignment aligns shorter lines to the right");
            }
            Equal(GLEnum.NoError, gl.GetError(), "Text Mesh generation has no OpenGL errors");
        }
        finally
        {
            ClearMeshes();
        }
    }
}