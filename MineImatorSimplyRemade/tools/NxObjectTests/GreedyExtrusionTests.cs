using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;
using Silk.NET.OpenGL;

internal static partial class Program
{
    private static unsafe void GreedyExtrusionGraphics()
    {
        var glContext = SdlGlContext.TryCreate("Greedy extrusion regression", 64, 64);
        Check(glContext != null, "OpenGL context");
        var previous = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        bool enabled = ExtrudedItemMesh.GreedyMeshingEnabled;
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1f / 60f;
            using var gl = glContext!.CreateGL();
            const int width = 12, height = 8;
            const uint renderSize = 192;
            var viewport = new Viewport { Gl = gl, OverlaysEnabled = false };
            viewport.InitFramebuffer(renderSize, renderSize);
            viewport.PropertiesPanel = new PropertiesPanel
            {
                TransparentBackground = true, ShadowsEnabled = false, FogEnabled = false,
                ColorManagementEnabled = false, AntiAliasingEnabled = false,
                AmbientOcclusionEnabled = false, IndirectLightingEnabled = false
            };
            var preview = new Viewport { Gl = gl, MainViewport = viewport,
                IsPreviewViewport = true, OverlaysEnabled = false };
            preview.InitPreviewViewport(renderSize, renderSize);
            var sceneCamera = new CameraSceneObject();
            int cases = 0;
            foreach (int pattern in Enumerable.Range(0, 5))
            {
                var loader = new MineImatorLoader();
                loader.Initialize(gl);
                byte[] pixels = new byte[width * height * 4];
                for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 4;
                    pixels[i] = (byte)(20 + x * 18);
                    pixels[i + 1] = (byte)(30 + y * 27);
                    pixels[i + 2] = (byte)(220 - x * 9);
                    pixels[i + 3] = pattern switch
                    {
                        0 => 255,
                        1 => (byte)(x is >= 4 and <= 6 && y is >= 2 and <= 4 ? 0 : 255),
                        2 => (byte)((x + y) % 2 == 0 ? 255 : 127),
                        3 => (byte)((x + y) % 2 == 0 ? 128 : 127),
                        _ => 0
                    };
                }
                uint texture = gl.GenTexture();
                try
                {
                    gl.BindTexture(GLEnum.Texture2D, texture);
                    fixed (byte* data = pixels)
                        gl.TexImage2D(GLEnum.Texture2D, 0, (int)GLEnum.Rgba,
                            width, height, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMinFilter, (int)GLEnum.Nearest);
                    gl.TexParameter(GLEnum.Texture2D, GLEnum.TextureMagFilter, (int)GLEnum.Nearest);
                    for (int type = 0; type < 5; type++)
                    {
                        bool item = type == 0;
                        var shape = new MiShape
                        {
                            Type = "plane", ThreeD = true, From = [0, 0, 0], To = [8, 5, 0],
                            Uv = [2, 1], TextureMirror = type is 2 or 4, Invert = type is 3 or 4,
                            Rotation = [12, 25, -8], Scale = [1.3f, .8f, 1.1f]
                        };
                        Mesh Create(bool greedy)
                        {
                            ExtrudedItemMesh.GreedyMeshingEnabled = greedy;
                            return item ? new ExtrudedItemMesh(gl, texture, pixels,
                                tileWidth: width, tileHeight: height)
                                : loader.CreateShapeMeshPublic("greedy plane", 0, shape, new MiModel(),
                                    texture, vec3.Ones, textureSize: [width, height]);
                        }
                        using var original = Create(false);
                        using var merged = Create(true);
                        if (pattern == 4)
                        {
                            Check(item ? merged.Vertices.Count == 0 : merged == null,
                                "Transparent images emit no hull");
                            continue;
                        }
                        Check(merged != null && original != null, "Nonempty hull");
                        if (pattern == 0)
                            Equal(24, merged!.Vertices.Count, "A solid rectangular extrusion is six quads");
                        Check(merged!.Vertices.Count <= original!.Vertices.Count, "Greedy meshing never adds faces");
                        if (pattern == 3)
                            Check(original.Vertices.SequenceEqual(merged.Vertices) &&
                                original.TexCoords.SequenceEqual(merged.TexCoords),
                                "Partially transparent pixels retain the original blend order");
                        CheckGreedyCoverage(original, merged, pixels, width, height);
                        original.Unlit = merged.Unlit = true;
                        original.TextureId = merged.TextureId = texture;
                        vec3 center = (original.Vertices.Aggregate(vec3.Zero, (a, b) => a + b)) / original.Vertices.Count;
                        viewport.Camera.Target = center;
                        viewport.Camera.Distance = 1.4f;
                        foreach (var view in new[] { (0f, 0f), (MathF.PI, 0f), (.9f, .55f), (-.9f, -.55f) })
                        {
                            viewport.Camera.Yaw = view.Item1;
                            viewport.Camera.Pitch = view.Item2;
                            byte[] Render(Mesh mesh)
                            {
                                viewport.SceneObjects.Clear();
                                var obj = new SceneObject();
                                obj.AddMesh(mesh);
                                viewport.SceneObjects.Add(obj);
                                preview.RenderScenePublic(viewport.Camera, sceneCamera, renderSize, renderSize);
                                byte[] result = new byte[renderSize * renderSize * 4];
                                gl.BindTexture(GLEnum.Texture2D, preview.ColorTexture);
                                fixed (byte* data = result)
                                    gl.GetTexImage(GLEnum.Texture2D, 0, GLEnum.Rgba, GLEnum.UnsignedByte, data);
                                return result;
                            }
                            byte[] reference = Render(original), actual = Render(merged);
                            Check(reference.Where((_, i) => i % 4 == 3).Count(a => a != 0) > 32,
                                "Hull is visible from both sides and oblique views");
                            CheckGreedyPixels(reference, actual, (int)renderSize);
                            cases++;
                        }
                        if (item && pattern == 0)
                        {
                            var obj = new SceneObject();
                            obj.AddMesh(merged);
                            var preserve = typeof(Viewport).GetMethod("PreserveClothPixelGeometry",
                                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
                            preserve.Invoke(null, [obj]);
                            Check(original.Vertices.SequenceEqual(merged.Vertices) &&
                                original.TexCoords.SequenceEqual(merged.TexCoords),
                                "Cloth restores the original per-pixel topology and UVs");
                            ((ExtrudedItemMesh)merged).Set3D(false);
                            ((ExtrudedItemMesh)merged).Set3D(true);
                            Equal(original.Vertices.Count, merged.Vertices.Count, "Cloth keeps dense topology after 3D toggles");
                        }
                        if (!item && pattern == 0)
                        {
                            if (type == 1)
                            {
                                MineImatorLoader.Instance.Initialize(gl);
                                var bone = new MiBoneSceneObject();
                                bone.RegisterShapeData(new()
                                {
                                    PartName = "cloth plane", Shape = shape, ShapeIndex = 0,
                                    Model = new() { TextureSize = [width, height] }, TextureId = texture,
                                    AccumulatedScale = vec3.Ones, TextureSize = [width, height]
                                });
                                bone.RegenerateMeshes(false);
                                Equal(24, bone.Visuals.Single().Vertices.Count, "Unbent model starts with merged geometry");
                                bone.Modifiers.Add(new SceneModifier { Type = SceneModifierType.Cloth });
                                typeof(Viewport).GetMethod("PreserveClothPixelGeometry",
                                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!
                                    .Invoke(null, [bone]);
                                using var dense = bone.Visuals.Single();
                                Check(original.Vertices.SequenceEqual(dense.Vertices) &&
                                    original.TexCoords.SequenceEqual(dense.TexCoords),
                                    "Model cloth restores original source vertex indices and UVs");
                            }
                            shape.Inflate = .2f;
                            using var inflatedOriginal = Create(false);
                            using var inflatedGreedy = Create(true);
                            Check(inflatedOriginal.Vertices.SequenceEqual(inflatedGreedy.Vertices),
                                "Inflated per-pixel geometry is unchanged");
                            shape.Inflate = 0;
                            shape.Bend = true;
                            var bend = new BendParams { Part = BendPart.Upper, AxisX = true,
                                Angle = new(30, 0, 0), BendSize = 4, ExplicitBendSize = true };
                            ExtrudedItemMesh.GreedyMeshingEnabled = false;
                            using var bentOriginal = loader.CreateShapeMeshPublic("bent", 0, shape, new MiModel(),
                                texture, vec3.Ones, bend, textureSize: [width, height]);
                            ExtrudedItemMesh.GreedyMeshingEnabled = true;
                            using var bentGreedy = loader.CreateShapeMeshPublic("bent", 0, shape, new MiModel(),
                                texture, vec3.Ones, bend, textureSize: [width, height]);
                            Check(bentOriginal.Vertices.SequenceEqual(bentGreedy.Vertices) &&
                                bentOriginal.TexCoords.SequenceEqual(bentGreedy.TexCoords),
                                "Bent extrusions retain their per-pixel topology and UVs");
                            shape.Vert1 = [1, -2, .5f];
                            using var editedOriginal = Create(false);
                            using var editedGreedy = Create(true);
                            Check(editedOriginal.Vertices.SequenceEqual(editedGreedy.Vertices) &&
                                editedOriginal.TexCoords.SequenceEqual(editedGreedy.TexCoords),
                                "Vertex-edited extrusions retain their exact topology and UVs");
                        }
                    }
                }
                finally { gl.DeleteTexture(texture); }
            }
            Equal(GLEnum.NoError, gl.GetError(), "Greedy extrusion OpenGL errors");
            Console.WriteLine($"PASS Greedy extrusion coverage, UVs, winding, alpha holes, mirrors, bends, cloth and {cases} rendered comparisons");
        }
        finally
        {
            ExtrudedItemMesh.GreedyMeshingEnabled = enabled;
            Mesh.SceneUBO = null;
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previous);
            glContext!.Dispose();
        }
    }

    private static void CheckGreedyCoverage(Mesh original, Mesh merged, byte[] pixels, int width, int height)
    {
        float Area(Mesh mesh) => Enumerable.Range(0, mesh.Vertices.Count / 4).Sum(q =>
            vec3.Cross(mesh.Vertices[q * 4 + 1] - mesh.Vertices[q * 4],
                mesh.Vertices[q * 4 + 3] - mesh.Vertices[q * 4]).Length);
        Check(MathF.Abs(Area(original) - Area(merged)) < .0001f, "Merged hull preserves total surface area");
        for (int face = 0; face < merged.Vertices.Count; face += 4)
        {
            uint index = (uint)(face / 4 * 6);
            var indices = merged.Indices!;
            vec3 normal = vec3.Cross(merged.Vertices[(int)indices[index + 1]] - merged.Vertices[(int)indices[index]],
                merged.Vertices[(int)indices[index + 2]] - merged.Vertices[(int)indices[index]]).Normalized;
            Check(vec3.Dot(normal, merged.Normals[face]) > .999f, "Face normals match actual triangle winding");
        }
        int Pixel(vec2 uv) => (Math.Clamp((int)(uv.y * height), 0, height - 1) * width +
            Math.Clamp((int)(uv.x * width), 0, width - 1)) * 4;
        for (int face = 0; face < original.Vertices.Count; face += 4)
        foreach (float a in new[] { .23f, .71f })
        foreach (float b in new[] { .23f, .71f })
        {
            vec3 point = original.Vertices[face] + (original.Vertices[face + 1] - original.Vertices[face]) * a +
                (original.Vertices[face + 3] - original.Vertices[face]) * b;
            bool found = false;
            for (int f = 0; f < merged.Vertices.Count; f += 4)
            {
                if (vec3.Dot(original.Normals[face], merged.Normals[f]) < .999f) continue;
                var offset = point - merged.Vertices[f];
                var horizontal = merged.Vertices[f + 1] - merged.Vertices[f];
                var vertical = merged.Vertices[f + 3] - merged.Vertices[f];
                float u = vec3.Dot(offset, horizontal) / horizontal.LengthSqr;
                float v = vec3.Dot(offset, vertical) / vertical.LengthSqr;
                if (u < 0 || u > 1 || v < 0 || v > 1 ||
                    (offset - horizontal * u - vertical * v).Length > .00001f) continue;
                var uv = merged.TexCoords[f] + (merged.TexCoords[f + 1] - merged.TexCoords[f]) * u +
                    (merged.TexCoords[f + 3] - merged.TexCoords[f]) * v;
                int expected = Pixel(original.TexCoords[face]), actual = Pixel(uv);
                Check(pixels.AsSpan(expected, 4).SequenceEqual(pixels.AsSpan(actual, 4)),
                    "Every source face samples the same nearest-filtered RGBA pixel");
                found = true;
                break;
            }
            Check(found, "Every source face sample remains covered with the same normal");
        }
    }

    private static void CheckGreedyPixels(byte[] expected, byte[] actual, int size)
    {
        int changed = 0;
        for (int i = 0; i < expected.Length; i += 4)
        {
            if (expected.AsSpan(i, 4).SequenceEqual(actual.AsSpan(i, 4))) continue;
            changed++;
            bool edge = false;
            int x = i / 4 % size, y = i / 4 / size;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = Math.Clamp(x + dx, 0, size - 1), ny = Math.Clamp(y + dy, 0, size - 1);
                if (!expected.AsSpan(i, 4).SequenceEqual(expected.AsSpan((ny * size + nx) * 4, 4))) edge = true;
            }
            int delta = Enumerable.Range(0, 4).Max(c => Math.Abs(expected[i + c] - actual[i + c]));
            Check(edge || delta <= 1, $"Raster differences are confined to one pixel around texture/silhouette edges: " +
                $"({x},{y}), expected {string.Join(',', expected.AsSpan(i, 4).ToArray())}, actual {string.Join(',', actual.AsSpan(i, 4).ToArray())}");
        }
        Check(changed <= size * size * .005f, $"At most 0.5% raster edge pixels differ (actual {changed})");
    }
}
