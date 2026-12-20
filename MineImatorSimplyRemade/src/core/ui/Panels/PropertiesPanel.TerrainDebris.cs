using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class PropertiesPanel
{
    internal sealed class DebrisBoundsEditor(SceneObject owner, SceneObject terrain, SchematicDebrisRegion region)
    {
        internal SceneObject Owner { get; } = owner;
        internal SceneObject Terrain { get; } = terrain;
        internal SchematicDebrisRegion Region { get; set; } = region;
        internal bool ShowHandles { get; set; }
    }

    internal DebrisBoundsEditor? TerrainDebrisEditor { get; private set; }
    private float _debrisLaunchSpeed = 5f;
    private string? _terrainDebrisError;

    private DebrisBoundsEditor GetDebrisEditor(SceneObject owner, SceneObject terrain)
    {
        if (TerrainDebrisEditor is not { } editor || editor.Owner != owner || editor.Terrain != terrain)
        {
            TerrainDebrisEditor = editor = new DebrisBoundsEditor(owner, terrain,
                terrain.SceneryCutout ?? new SchematicDebrisRegion(0, 0, 0, 0, 0, 0));
            _terrainDebrisError = null;
        }
        return editor;
    }

    private void RenderTerrainDebrisProperties(SceneObject source)
    {
        if (source.SchematicDimensions == null || source.SceneryCutout != null || source.BuildCells != null ||
            !ImGui.CollapsingHeader(Localization.Label("text.terrain_debris.title", "Terrain Debris")))
            return;

        var editor = GetDebrisEditor(source, source);
        bool show = editor.ShowHandles;
        if (ImGui.Checkbox(Localization.Label("text.terrain_debris.edit_bounds", "Edit Bounds in Viewport"), ref show))
            editor.ShowHandles = show;
        RenderDebrisRegionFields(editor);
        PropertyDragFloat(Localization.Label("text.terrain_debris.speed", "Launch speed (blocks/sec)"),
            ref _debrisLaunchSpeed, 0.1f, 0f, 100f, "%.1f", ImGuiSliderFlags.AlwaysClamp);
        if (SpawnMenu != null && Timeline is { } timeline)
        {
            ImGui.TextUnformatted(Localization.Format("text.terrain_debris.impact", timeline.CurrentFrame));
            ImGui.BeginDisabled(timeline.IsPlaying);
            bool create = ImGui.Button(Localization.Label("text.terrain_debris.create", "Create Debris Burst"));
            ImGui.EndDisabled();
            if (create)
            {
                try
                {
                    var spawner = SpawnMenu.CreateTerrainDebris(source, editor.Region, _debrisLaunchSpeed, timeline);
                    TerrainDebrisEditor = null;
                    _terrainDebrisError = null;
                    SelectionManager.Instance?.ClearSelection();
                    SelectionManager.Instance?.SelectObject(spawner);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException)
                {
                    _terrainDebrisError = ex.Message;
                    Console.Error.WriteLine($"Terrain debris creation failed: {ex.Message}");
                }
            }
        }
        if (_terrainDebrisError != null) UiText.Wrapped(_terrainDebrisError);
    }

    private void RenderTerrainDebrisSpawner(ParticleSpawnerSceneObject spawner, TerrainDebris debris)
    {
        if (spawner.TerrainDebrisImpact is { } frame)
            ImGui.TextUnformatted(Localization.Format("text.terrain_debris.impact", frame));
        float speed = debris.Speed;
        if (PropertyDragFloat(Localization.Label("text.terrain_debris.speed", "Launch speed (blocks/sec)"),
                ref speed, 0.1f, 0f, 100f, "%.1f", ImGuiSliderFlags.AlwaysClamp) && float.IsFinite(speed))
        {
            spawner.SetPreset((debris with { Speed = speed }).CreatePreset());
            ProjectManager.Instance.SetDirty(true);
        }
        UiText.Disabled(Localization.Format("text.panel.properties.active_particles", spawner.ActiveParticleCount));
        if (spawner.RuntimeError != null) UiText.Wrapped(spawner.RuntimeError);
        if (ImGui.Button(Localization.Label("text.panel.properties.restart_particles", "Restart Particles")))
            spawner.ResetRuntime();

        if (SpawnMenu?.FindTerrainDebrisCutout(spawner) is not { SchematicDimensions: not null } cut)
        {
            UiText.Wrapped(Localization.T("text.terrain_debris.cutout_missing"));
            return;
        }
        var editor = GetDebrisEditor(spawner, cut);
        if (!editor.ShowHandles)
        {
            if (ImGui.Button(Localization.Label("text.terrain_debris.edit_bounds", "Edit Bounds in Viewport")))
            {
                editor.Region = cut.SceneryCutout!;
                editor.ShowHandles = true;
                _terrainDebrisError = null;
            }
            return;
        }
        RenderDebrisRegionFields(editor);
        ImGui.BeginDisabled(Timeline?.IsPlaying == true || editor.Region == cut.SceneryCutout);
        bool apply = ImGui.Button(Localization.Label("text.terrain_debris.apply_bounds", "Apply Bounds"));
        ImGui.EndDisabled();
        if (apply)
        {
            try
            {
                SpawnMenu.UpdateTerrainDebris(spawner, cut, editor.Region);
                editor.ShowHandles = false;
                _terrainDebrisError = null;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException)
            {
                _terrainDebrisError = ex.Message;
                Console.Error.WriteLine($"Terrain debris bounds edit failed: {ex.Message}");
            }
        }
        ImGui.SameLine();
        if (ImGui.Button(Localization.Label("text.common.cancel", "Cancel")))
        {
            editor.ShowHandles = false;
            _terrainDebrisError = null;
        }
        if (_terrainDebrisError != null) UiText.Wrapped(_terrainDebrisError);
    }

    private void RenderDebrisRegionFields(DebrisBoundsEditor editor)
    {
        var size = editor.Terrain.SchematicDimensions!.Value;
        var shape = editor.Region.Shape;
        if (ImGui.BeginCombo(Localization.Label("text.terrain_debris.shape", "Shape"), ShapeName(shape)))
        {
            foreach (var choice in Enum.GetValues<SchematicDebrisShape>())
                if (ImGui.Selectable(ShapeName(choice), shape == choice)) shape = choice;
            ImGui.EndCombo();
        }
        if (editor.ShowHandles)
            UiText.Wrapped(Localization.T("text.terrain_debris.handles"));
        UiText.Wrapped(Localization.Format("text.terrain_debris.bounds", (int)size.x - 1, (int)size.y - 1, (int)size.z - 1));
        vec3 min = editor.Region.Min, max = editor.Region.Max;
        ImGui.TextUnformatted(Localization.T("text.terrain_debris.start"));
        EditCorner("debrisMin", ref min, vec3.Zero, max);
        ImGui.TextUnformatted(Localization.T("text.terrain_debris.end"));
        EditCorner("debrisMax", ref max, min, size - vec3.Ones);
        editor.Region = SchematicDebrisRegion.FromCorners(min, max, shape);

        void EditCorner(string id, ref vec3 corner, vec3 lo, vec3 hi)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                int value = (int)corner[axis];
                char label = "XYZ"[axis];
                if (InputIntEditor($"{label}##{id}", ref value, 1, 10, (int)lo[axis], (int)hi[axis]))
                    corner[axis] = Math.Clamp(value, (int)lo[axis], (int)hi[axis]);
            }
        }

        static string ShapeName(SchematicDebrisShape value) => Localization.T(value switch
        {
            SchematicDebrisShape.Ellipsoid => "text.terrain_debris.ellipsoid",
            SchematicDebrisShape.Cylinder => "text.terrain_debris.cylinder",
            _ => "text.terrain_debris.box"
        });
    }
}
