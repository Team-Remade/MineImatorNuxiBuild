using System.Numerics;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.ui.Panels;

internal static partial class Program
{
    private static unsafe void ContentDrawerDragDrop()
    {
        var previousContext = ImGui.GetCurrentContext();
        var context = ImGui.CreateContext();
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DisplaySize = new Vector2(800f, 500f);
            io.DeltaTime = 1f / 60f;
            io.BackendFlags |= ImGuiBackendFlags.RendererHasTextures;

            var model = new ProjectAssetEntry
            {
                AssetType = ProjectAssetType.Model,
                DisplayName = "Model",
                RelativePath = Path.Combine("models", "model.mid")
            };
            var sound = new ProjectAssetEntry
            {
                AssetType = ProjectAssetType.Sound,
                DisplayName = "Sound",
                RelativePath = Path.Combine("sounds", "sound.wav")
            };
            var sourceMin = new Vector2(30f, 70f);
            var targetMin = new Vector2(300f, 70f);
            var targetSize = new Vector2(180f, 140f);
            int delivered = 0;
            ProjectAssetEntry? deliveredAsset = null;

            void Frame(float x, float y, bool mouseDown, ProjectAssetEntry asset, bool canSpawn = true)
            {
                io.AddMousePosEvent(x, y);
                io.AddMouseButtonEvent(0, mouseDown);
                ImGui.NewFrame();
                ImGui.SetNextWindowPos(Vector2.Zero, ImGuiCond.Always);
                ImGui.SetNextWindowSize(io.DisplaySize, ImGuiCond.Always);
                ImGui.Begin("Content drawer drag test");
                ImGui.SetCursorScreenPos(sourceMin);
                ImGui.InvisibleButton("##assetSource", new Vector2(140f, 80f));
                ContentBrowser.RenderAssetDragSource(asset, canSpawn);
                ImGui.SetCursorScreenPos(targetMin);
                ImGui.InvisibleButton("##sceneTarget", targetSize);
                ContentBrowser.RenderAssetDropTarget(targetMin, targetSize,
                    candidate => candidate.AssetType == ProjectAssetType.Model,
                    (candidate, _) =>
                    {
                        delivered++;
                        deliveredAsset = candidate;
                    });
                ImGui.End();
                ImGui.Render();
            }

            void Drag(ProjectAssetEntry asset, bool canSpawn, bool releaseInside)
            {
                float sourceX = sourceMin.X + 50f;
                float sourceY = sourceMin.Y + 40f;
                float dropX = releaseInside ? targetMin.X + 60f : 600f;
                float dropY = releaseInside ? targetMin.Y + 60f : 400f;
                Frame(sourceX, sourceY, false, asset, canSpawn);
                Frame(sourceX, sourceY, true, asset, canSpawn);
                Frame(sourceX + 20f, sourceY, true, asset, canSpawn);
                Frame(dropX, dropY, true, asset, canSpawn);
                Frame(dropX, dropY, false, asset, canSpawn);
                Frame(dropX, dropY, false, asset, canSpawn);
            }

            Drag(model, canSpawn: true, releaseInside: true);
            Check(delivered == 1 && ReferenceEquals(deliveredAsset, model),
                "A supported asset drag delivered over the viewport reaches the drop handler");

            Drag(model, canSpawn: true, releaseInside: false);
            Check(delivered == 1, "Releasing a supported asset outside the viewport does not deliver it");

            Drag(sound, canSpawn: false, releaseInside: true);
            Check(delivered == 1, "An unsupported sound asset cannot start a scene drag");
        }
        finally
        {
            ImGui.DestroyContext(context);
            ImGui.SetCurrentContext(previousContext);
        }
    }
}