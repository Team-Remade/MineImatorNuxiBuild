using System.Numerics;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.project;
using MineImatorSimplyRemade.core.window;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private const int BuildSlots = 9;
    private const int BuildHotbarCount = 9;
    private static readonly (string Facing, ivec3 Offset)[] BedDirections =
    [
        ("north", new(0, 0, -1)), ("east", new(1, 0, 0)),
        ("south", new(0, 0, 1)), ("west", new(-1, 0, 0))
    ];
    private bool _buildMode;
    private bool _buildFirstPerson;
    private int _buildHotbar;
    private int _buildSlot;
    private string _buildSearch = "";
    private SceneObject? _buildTarget;
    private string[][]? _defaultBuildHotbars;
    internal Action<SceneObject>? BuildStructureEditing { get; set; }
    internal Action<string>? BuildModeError { get; set; }

    private string[][] BuildHotbars =>
        PreferencesPanel?.BuildHotbars is { Length: BuildHotbarCount } saved ? saved :
        _defaultBuildHotbars ??= Enumerable.Range(0, BuildHotbarCount)
            .Select(i => i == 0
                ? new[] { "stone", "grass_block", "oak_planks", "glass", "bricks", "oak_slab", "oak_stairs", "torch", "oak_fence" }
                : new string[BuildSlots]).ToArray();

    private string BuildBrush => GetBuildSlot(_buildSlot);

    internal bool BuildModeEnabled => _buildMode;

    internal bool CanToggleBuildMode => ProjectManager.Instance.HasProject &&
        !_input.HasLeftPressCapture && !_input.IsDragging && !_input.IsGizmoDragging &&
        (!_input.IsFreeFlyActive || _buildFirstPerson);

    internal void ToggleBuildMode() => SetBuildMode(!_buildMode);

    private string GetBuildSlot(int slot)
    {
        var row = BuildHotbars[_buildHotbar];
        return row != null && slot < row.Length ? row[slot] ?? "" : "";
    }

    private void SetBuildBrush(string state)
    {
        if (state == BuildBrush) return;
        var bars = BuildHotbars.ToArray();
        var slots = new string[BuildSlots];
        for (int i = 0; i < slots.Length; i++) slots[i] = GetBuildSlot(i);
        slots[_buildSlot] = state;
        bars[_buildHotbar] = slots;
        if (PreferencesPanel is { } preferences)
        {
            preferences.BuildHotbars = bars;
            preferences.SavePreferences();
        }
        else _defaultBuildHotbars = bars;
    }

    private void RenderBuildModeToolbar()
    {
        if (!ProjectManager.Instance.HasProject)
        {
            if (_buildMode) StopBuildMode();
            return;
        }
        var io = ImGui.GetIO();
        bool canUseShortcut = !io.WantTextInput && !io.AppFocusLost && !Keybinds.IsCapturing &&
                              (ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows) || _buildFirstPerson);
        if (CanToggleBuildMode && canUseShortcut && Keybinds.Pressed("toggleBuildMode"))
            ToggleBuildMode();
        if (!_buildMode) return;

        var cursorStart = ImGui.GetCursorStartPos();
        ImGui.SetCursorPos(new Vector2(cursorStart.X, ImGui.GetCursorPosY() + ImGui.GetStyle().ItemSpacing.Y));
        bool wasFirstPerson = _buildFirstPerson;
        ImGui.Checkbox(Localization.T("text.build.first_person"), ref _buildFirstPerson);
        if (canUseShortcut && Keybinds.Pressed("toggleBuildFirstPerson"))
            _buildFirstPerson = !_buildFirstPerson;
        if (wasFirstPerson && !_buildFirstPerson) _input.StopFreeFly();
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip(Localization.T("text.build.first_person_help"));
        ImGui.SameLine();
        if (ImGui.Button(Localization.T("text.build.new_structure")))
            _buildTarget = null;

        ImGui.SetNextItemWidth(105 * UiTheme.Scale);
        if (ImGui.BeginCombo("##buildHotbar", Localization.Format("text.build.hotbar_x", _buildHotbar + 1)))
        {
            for (int i = 0; i < BuildHotbarCount; i++)
                if (ImGui.Selectable(Localization.Format("text.build.hotbar_x", i + 1), i == _buildHotbar))
                    _buildHotbar = i;
            ImGui.EndCombo();
        }
        for (int i = 0; i < BuildSlots; i++)
        {
            ImGui.SameLine();
            ImGui.PushID(i);
            if (ImGui.Selectable((i + 1).ToString(), i == _buildSlot, ImGuiSelectableFlags.None, new Vector2(18 * UiTheme.Scale, 0)))
                _buildSlot = i;
            if (ImGui.IsItemHovered())
            {
                string state = GetBuildSlot(i);
                ImGui.SetTooltip(state.Length != 0 ? state : Localization.T("text.build.empty_slot"));
                if (ImGui.IsMouseClicked(ImGuiMouseButton.Right))
                {
                    _buildSlot = i;
                    SetBuildBrush("");
                }
            }
            ImGui.PopID();
        }
        ImGui.SameLine();
        UiText.Disabled(BuildBrush.Length != 0 ? BuildBrush : Localization.T("text.build.empty_slot"));
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(Localization.T("text.build.controls"));
    }

    private void SetBuildMode(bool enabled)
    {
        if (!ProjectManager.Instance.HasProject)
        {
            if (_buildMode) StopBuildMode();
            return;
        }
        if (!CanToggleBuildMode || enabled == _buildMode) return;

        if (!enabled)
        {
            StopBuildMode();
            return;
        }

        _input.ClearPendingPick();
        _pendingPickX = _pendingPickY = float.NaN;
        CancelObjectPlacement();
        _buildMode = true;
    }

    private void RenderBuildInventory(Vector2 size)
    {
        if (ImGui.BeginChild("##buildInventory", size, ImGuiChildFlags.Borders,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse))
        {
            ImGui.TextUnformatted(Localization.T("text.build.inventory"));
            UiText.Disabled(Localization.Format("text.build.active_slot_x", _buildSlot + 1));
            ImGui.SetNextItemWidth(-1);
            bool searchChanged = ImGui.InputTextWithHint("##buildSearch", Localization.T("text.build.search"),
                ref _buildSearch, 128);

            string brush = BuildBrush;
            SpawnMenu.TryParsePaletteState(brush, out string activeBlock, out _);
            string filter = _buildSearch.Trim().Replace(' ', '_');
            RenderBuildVariants(activeBlock, brush);

            if (searchChanged) ImGui.SetNextWindowScroll(new Vector2(0, 0));
            if (ImGui.BeginChild("##buildBlocks", Vector2.Zero))
            {
                bool any = false;
                foreach (string block in BlockRegistry.Blocks)
                {
                    if (BuildGrid.IsAir(block) || !block.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
                    any = true;
                    bool selected = block == activeBlock;
                    if (ImGui.Selectable(block.Replace('_', ' '), selected) && !selected)
                        SetBuildBrush(block);
                }
                if (!any) UiText.Disabled(Localization.T("text.build.no_matching_blocks"));
            }
            ImGui.EndChild();
        }
        ImGui.EndChild();
    }

    private void RenderBuildVariants(string block, string brush)
    {
        if (block.EndsWith("_bed", StringComparison.Ordinal))
        {
            SpawnMenu.TryParsePaletteState(brush, out _, out var properties);
            var (facing, _) = GetBedDirection(properties);
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##buildVariant", BuildBedFacingLabel(facing)))
            {
                foreach (var direction in BedDirections)
                    if (ImGui.Selectable(BuildBedFacingLabel(direction.Facing), direction.Facing == facing))
                        SetBuildBrush($"{block}[facing={direction.Facing}]");
                ImGui.EndCombo();
            }
            return;
        }

        var variants = block.Length == 0 ? [] : BlockRegistry.GetVariants(block, _buildTarget?.ResourcePackId ?? "");
        int bracket = brush.IndexOf('[');
        string state = bracket >= 0 ? brush[(bracket + 1)..].TrimEnd(']') : "";
        string defaultLabel = Localization.T("text.build.default_state");
        ImGui.BeginDisabled(!variants.Any(v => (v.StateKey ?? v.VariantKey).Contains('=')));
        ImGui.SetNextItemWidth(-1);
        if (ImGui.BeginCombo("##buildVariant", state.Length != 0 ? state : defaultLabel))
        {
            if (ImGui.Selectable(defaultLabel, state.Length == 0))
                SetBuildBrush(block);
            foreach (string key in variants.Select(v => v.StateKey ?? v.VariantKey).Where(k => k.Contains('=')).Distinct())
                if (ImGui.Selectable(key, state == key))
                    SetBuildBrush($"{block}[{key}]");
            ImGui.EndCombo();
        }
        ImGui.EndDisabled();
    }

    private static string BuildBedFacingLabel(string facing) =>
        Localization.Format("text.build.bed_facing_x", Localization.T($"text.build.facing_{facing}"));

    private void StopBuildMode()
    {
        _buildMode = _buildFirstPerson = false;
        _buildTarget = null;
        _input.StopFreeFly();
    }

    private unsafe bool HandleBuildModeInput(Camera camera, CameraSceneObject? sceneObj,
        Vector2 min, Vector2 size, bool keyboardBlocked)
    {
        if (!_buildMode || IsPreviewViewport) return false;
        var io = ImGui.GetIO();
        bool hovered = ImGui.IsWindowHovered();
        if (keyboardBlocked)
        {
            if (io.AppFocusLost) _buildFirstPerson = false;
            _input.StopFreeFly();
            return true;
        }
        if ((hovered || _input.IsFreeFlyActive) && ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            if (_buildFirstPerson)
            {
                _buildFirstPerson = false;
                _input.StopFreeFly();
            }
            else StopBuildMode();
            return true;
        }
        if (!_buildFirstPerson && (io.KeyAlt || _input.HasLeftPressCapture || _input.IsDragging ||
            _input.IsPanning || (_input.IsFreeFlyActive && ImGui.IsMouseDown(ImGuiMouseButton.Right))))
            return false;
        if (_input.IsFreeFlyActive && !_buildFirstPerson) _input.StopFreeFly();
        if (!hovered && !_input.IsFreeFlyActive) return true;

        Vector2 mouse = io.MousePos;
        bool inside = mouse.X >= min.X && mouse.Y >= min.Y && mouse.X < min.X + size.X && mouse.Y < min.Y + size.Y;
        if (!_input.IsFreeFlyActive && !inside) return true;
        if (!io.KeyCtrl && !io.KeyShift && !io.KeyAlt && !io.KeySuper)
            for (int i = 0; i < BuildSlots; i++)
                if (ImGui.IsKeyPressed(ImGuiKey.Key1 + i)) _buildSlot = i;
        if (io.MouseWheel != 0) _buildSlot = (_buildSlot + BuildSlots - Math.Sign(io.MouseWheel)) % BuildSlots;

        bool captureStarted = false;
        if (_buildFirstPerson)
        {
            var pose = (camera.Target, camera.Yaw, camera.Pitch, camera.Roll, camera.Distance);
            captureStarted = !_input.IsFreeFlyActive;
            _input.ProcessFreeFlyInput(camera, SdlPlatform.GetWindowFromPlatformHandle((IntPtr)ImGui.GetWindowViewport().PlatformHandle),
                min, size, mouse, captureStarted, false,
                Keybinds.Down("flyForward"), Keybinds.Down("flyBackward"), Keybinds.Down("flyLeft"),
                Keybinds.Down("flyRight"), Keybinds.Down("flyUp"), Keybinds.Down("flyDown"),
                Keybinds.Down("flyFaster"), Keybinds.Down("flySlower"), false, 0, io.DeltaTime, hovered);
            if (pose != (camera.Target, camera.Yaw, camera.Pitch, camera.Roll, camera.Distance))
                sceneObj?.SyncTransformFromCamera();
            if (_input.IsFreeFlyActive) ImGui.SetNextFrameWantCaptureMouse(true);
            mouse = min + size * 0.5f;
        }

        if (captureStarted || Timeline.Instance?.IsPlaying == true || size.X < 1 || size.Y < 1 ||
            SpawnMenu is not { Gl: not null } spawn) return true;
        bool place = ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        bool remove = ImGui.IsMouseClicked(ImGuiMouseButton.Left);
        bool pick = ImGui.IsMouseClicked(ImGuiMouseButton.Middle);
        if (!place && !remove && !pick) return true;

        camera = BuildPreparedCamera(camera, sceneObj);
        var origin = camera.ProjectRayOrigin(mouse, min, size);
        var ray = camera.ProjectRayNormal(mouse, min, size);
        try
        {
            EditBuildScene(spawn, origin, ray, place, remove, pick, io.KeyShift);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Console.Error.WriteLine($"Build Mode: {ex.Message}");
            BuildModeError?.Invoke(Localization.Format("text.build.error_x", ex.Message));
        }
        return true;
    }

    private void EditBuildScene(SpawnMenu spawn, vec3 origin, vec3 ray, bool place, bool remove, bool pick, bool shift)
    {
        SceneObject? target = null;
        BuildGrid? grid = null;
        var cell = new ivec3(0);
        var face = new ivec3(0);
        const float reach = 256;
        float distance = reach;
        bool activeInScene = false;
        foreach (var obj in SceneObjects.SelectMany(root => root.GetAllDescendants().Prepend(root)))
        {
            activeInScene |= obj == _buildTarget;
            if (obj.IsRuntimeTransient || !obj.GetEffectiveVisibility() || !SpawnMenu.IsBuildTarget(obj)) continue;
            var inverse = obj.GetWorldMatrix().Inverse;
            var localOrigin = (inverse * new vec4(origin, 1)).xyz;
            var localRay = (inverse * new vec4(ray, 0)).xyz;
            if (obj.EditableGrid == null && obj.SchematicDimensions is { } size &&
                !BuildGrid.IntersectsSourceBounds(localOrigin, localRay, size, distance)) continue;
            var candidate = SpawnMenu.GetBuildGrid(obj);
            if (!candidate.TryHit(localOrigin, localRay, distance, out var hit, out var side, out float t)) continue;
            (target, grid, cell, face, distance) = (obj, candidate, hit, side, t);
        }

        string brush = BuildBrush;
        if (target != null && grid != null)
        {
            string state = grid.Get(cell);
            if (pick)
            {
                SetBuildBrush(state);
                return;
            }
            var edits = new List<BuildCell>(target.BuildCells ?? []);
            bool paired = TryGetOtherBuildHalf(grid, cell, state, out var other, out string otherState);
            if (remove)
            {
                SetBuildCell(edits, grid, cell, BuildGrid.Air);
                if (paired) SetBuildCell(edits, grid, other, BuildGrid.Air);
            }
            else if (place && TryStackBuildSlab(state, brush, face, out string stacked))
                SetBuildCell(edits, grid, cell, stacked);
            else if (!shift && TryUseBuildBlock(state, out string used))
            {
                SetBuildCell(edits, grid, cell, used);
                if (paired && TryUseBuildBlock(otherState, out string otherUsed))
                    SetBuildCell(edits, grid, other, otherUsed);
            }
            else if (place && brush.Length != 0 && face != new ivec3(0) && BuildGrid.IsAir(grid.Get(cell + face)))
                PlaceBuildBlock(edits, grid, cell + face, brush);
            else return;
            BuildStructureEditing?.Invoke(target);
            spawn.RebuildBuildStructure(target, target.SourceAssetPath, target.ResourcePackId, edits.ToArray());
            _buildTarget = target;
        }
        else
        {
            if (!place || brush.Length == 0 || MathF.Abs(ray.y) < 1e-5f) return;
            float t = -origin.y / ray.y;
            if (t <= 0 || t >= reach) return;
            vec3 point = origin + ray * t;
            if (!float.IsFinite(point.LengthSqr)) return;
            if (_buildTarget is { } active && activeInScene && active.GetEffectiveVisibility() &&
                SpawnMenu.IsBuildTarget(active))
            {
                var existing = SpawnMenu.GetBuildGrid(active);
                var p = (active.GetWorldMatrix().Inverse * new vec4(point, 1)).xyz - existing.Origin;
                if (!float.IsFinite(p.LengthSqr) || MathF.Max(MathF.Abs(p.x), MathF.Max(MathF.Abs(p.y), MathF.Abs(p.z))) > BuildGrid.Limit)
                    throw new InvalidDataException("The selected structure is too far from the placement point.");
                var destination = new ivec3((int)MathF.Floor(p.x), (int)MathF.Floor(p.y), (int)MathF.Floor(p.z));
                if (!BuildGrid.IsAir(existing.Get(destination))) return;
                var edits = new List<BuildCell>(active.BuildCells ?? []);
                PlaceBuildBlock(edits, existing, destination, brush);
                BuildStructureEditing?.Invoke(active);
                spawn.RebuildBuildStructure(active, active.SourceAssetPath, active.ResourcePackId, edits.ToArray());
            }
            else
            {
                var edits = new List<BuildCell>();
                PlaceBuildBlock(edits, new BuildGrid(null, []), new ivec3(0), brush);
                var created = spawn.SpawnBuildStructure("", "", edits.ToArray());
                created.SetLocalPosition(new vec3(MathF.Floor(point.x) + 0.5f, 0, MathF.Floor(point.z) + 0.5f));
                _buildTarget = created;
                Timeline.Instance?.RefreshFromScene();
            }
        }
        ProjectManager.Instance.SetDirty(true);
    }

    private static void SetBuildCell(List<BuildCell> edits, BuildGrid grid, ivec3 cell, string state)
    {
        edits.RemoveAll(e => e.X == cell.x && e.Y == cell.y && e.Z == cell.z);
        string original = grid.GetOriginal(cell);
        if (state != original && !(BuildGrid.IsAir(state) && BuildGrid.IsAir(original)))
            edits.Add(new BuildCell(cell.x, cell.y, cell.z, state));
    }

    internal static void PlaceBuildBlock(List<BuildCell> edits, BuildGrid grid, ivec3 cell, string state)
    {
        if (!SpawnMenu.TryParsePaletteState(state, out string name, out var props) || BuildGrid.IsAir(name) ||
            !BlockRegistry.Blocks.Contains(name))
            throw new InvalidDataException($"The selected block '{state}' is not in the inventory.");
        if (name.EndsWith("_door", StringComparison.Ordinal))
        {
            ivec3 above = cell + new ivec3(0, 1, 0);
            if (!BuildGrid.IsAir(grid.Get(above)))
                throw new InvalidDataException("A door needs two empty cells.");
            props["half"] = "lower";
            SetBuildCell(edits, grid, cell, FormatBuildState(name, props));
            props["half"] = "upper";
            SetBuildCell(edits, grid, above, FormatBuildState(name, props));
        }
        else if (name.EndsWith("_bed", StringComparison.Ordinal))
        {
            var (facing, offset) = GetBedDirection(props);
            ivec3 head = cell + offset;
            if (!BuildGrid.IsAir(grid.Get(head)))
                throw new InvalidDataException(Localization.T("text.build.bed_needs_space"));
            SetBuildCell(edits, grid, cell, $"{name}[facing={facing},part=foot]");
            SetBuildCell(edits, grid, head, $"{name}[facing={facing},part=head]");
        }
        else SetBuildCell(edits, grid, cell, state);
    }

    private static (string Facing, ivec3 Offset) GetBedDirection(Dictionary<string, string> props)
    {
        string? facing = props.GetValueOrDefault("facing");
        foreach (var direction in BedDirections)
            if (direction.Facing == facing) return direction;
        return BedDirections[0];
    }

    internal static bool TryGetOtherBuildHalf(BuildGrid grid, ivec3 cell, string state, out ivec3 other, out string otherState)
    {
        other = cell;
        otherState = BuildGrid.Air;
        if (!SpawnMenu.TryParsePaletteState(state, out string name, out var props)) return false;
        if (name.EndsWith("_bed", StringComparison.Ordinal))
        {
            if (!props.TryGetValue("part", out var part) || part is not ("foot" or "head")) return false;
            var (facing, offset) = GetBedDirection(props);
            other += part == "foot" ? offset : -offset;
            otherState = grid.Get(other);
            return SpawnMenu.TryParsePaletteState(otherState, out string bedName, out var bedProps) &&
                   name == bedName && bedProps.GetValueOrDefault("part") == (part == "foot" ? "head" : "foot") &&
                   bedProps.GetValueOrDefault("facing") == facing;
        }
        if (!name.EndsWith("_door", StringComparison.Ordinal) ||
            !props.TryGetValue("half", out string? half) || half is not ("lower" or "upper")) return false;
        other += new ivec3(0, half == "lower" ? 1 : -1, 0);
        otherState = grid.Get(other);
        return SpawnMenu.TryParsePaletteState(otherState, out string otherName, out var otherProps) &&
               name == otherName && otherProps.TryGetValue("half", out string? otherHalf) &&
               otherHalf == (half == "lower" ? "upper" : "lower");
    }

    private static bool TryStackBuildSlab(string state, string brush, ivec3 face, out string next)
    {
        next = state;
        if (face.y == 0 || !SpawnMenu.TryParsePaletteState(state, out string name, out var props) ||
            !name.EndsWith("_slab", StringComparison.Ordinal) ||
            !SpawnMenu.TryParsePaletteState(brush, out string brushName, out _) || name != brushName)
            return false;
        string type = props.GetValueOrDefault("type", "bottom");
        if ((type != "bottom" || face.y < 0) && (type != "top" || face.y > 0)) return false;
        props["type"] = "double";
        if (props.ContainsKey("waterlogged")) props["waterlogged"] = "false";
        next = FormatBuildState(name, props);
        return true;
    }

    internal static bool TryUseBuildBlock(string state, out string next)
    {
        next = state;
        if (!SpawnMenu.TryParsePaletteState(state, out string name, out var properties)) return false;
        string? toggle = name switch
        {
            var n when n is not ("iron_door" or "iron_trapdoor") &&
                       (n.EndsWith("_door", StringComparison.Ordinal) ||
                       n.EndsWith("_trapdoor", StringComparison.Ordinal) ||
                       n.EndsWith("_fence_gate", StringComparison.Ordinal)) => "open",
            "lever" => "powered",
            "campfire" or "soul_campfire" => "lit",
            var n when n.EndsWith("_candle", StringComparison.Ordinal) || n == "candle" => "lit",
            _ => null
        };
        if (toggle == null) return false;
        bool enabled = properties.TryGetValue(toggle, out string? value) ? value == "true" : name.EndsWith("campfire", StringComparison.Ordinal);
        properties[toggle] = enabled ? "false" : "true";
        next = FormatBuildState(name, properties);
        return true;
    }

    private static string FormatBuildState(string name, Dictionary<string, string> properties) =>
        $"{name}[{string.Join(",", properties.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}"))}]";

    private void RenderBuildCrosshair(Vector2 min, Vector2 size)
    {
        if (!_buildMode || !_buildFirstPerson || !_input.IsFreeFlyActive) return;
        var draw = ImGui.GetWindowDrawList();
        var center = min + size * 0.5f;
        var horizontal = new Vector2(7 * UiTheme.Scale, 0);
        var vertical = new Vector2(0, 7 * UiTheme.Scale);
        draw.AddLine(center - horizontal, center + horizontal, 0xff000000, 3);
        draw.AddLine(center - vertical, center + vertical, 0xff000000, 3);
        draw.AddLine(center - horizontal, center + horizontal, 0xffffffff, 1);
        draw.AddLine(center - vertical, center + vertical, 0xffffffff, 1);
    }
}
