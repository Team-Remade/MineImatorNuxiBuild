using System.Numerics;
using MineImatorSimplyRemade.core.math;
using Hexa.NET.ImGui;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemadeNuxi.core;

namespace MineImatorSimplyRemade.core.ui.Panels;

public partial class Viewport
{
    private const int DebrisMoveHandle = 6;
    private sealed record DebrisDrag(PropertiesPanel.DebrisBoundsEditor Editor, SchematicDebrisRegion Initial,
        int Handle, vec3 Anchor, vec3 Normal, vec3 Grab, mat4 WorldToLocal);
    private DebrisDrag? _debrisDrag;

    private PropertiesPanel.DebrisBoundsEditor? ActiveDebrisEditor() =>
        !IsPreviewViewport && PropertiesPanel?.TerrainDebrisEditor is { ShowHandles: true } edit &&
        SelectionManager.Instance?.IsSelected(edit.Owner) == true &&
        SceneObjects.Contains(edit.Owner) && SceneObjects.Contains(edit.Terrain) ? edit : null;

    private bool HandleTerrainDebrisInput(Camera camera, Vector2 min, Vector2 size, bool blocked)
    {
        var editor = ActiveDebrisEditor();
        if (editor == null || Timeline.Instance?.IsPlaying == true || size.X < 1 || size.Y < 1)
        {
            _debrisDrag = null;
            return false;
        }

        var io = ImGui.GetIO();
        Vector2 mouse = io.MousePos;
        if (_debrisDrag is { } drag && drag.Editor == editor)
        {
            if (io.AppFocusLost || ImGui.IsKeyPressed(ImGuiKey.Escape))
            {
                editor.Region = drag.Initial;
                _debrisDrag = null;
            }
            else
            {
                if (TryDebrisGrab(camera, min, size, mouse, drag.WorldToLocal, drag.Handle, drag.Anchor,
                        drag.Normal, out vec3 grab))
                    editor.Region = MoveDebrisBounds(drag.Initial, editor.Terrain.SchematicDimensions!.Value,
                        drag.Handle, grab - drag.Grab);
                if (!ImGui.IsMouseDown(ImGuiMouseButton.Left)) _debrisDrag = null;
            }
            return true;
        }

        _debrisDrag = null;
        if (blocked || io.AppFocusLost || io.WantTextInput || !ImGui.IsWindowHovered() ||
            _input.HasLeftPressCapture || _input.IsDragging || _input.IsGizmoDragging ||
            _input.IsPanning || _input.IsFreeFlyActive ||
            mouse.X < min.X || mouse.Y < min.Y || mouse.X >= min.X + size.X || mouse.Y >= min.Y + size.Y ||
            !ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            return false;

        mat4 world = editor.Terrain.GetWorldMatrix();
        mat4 matrix = camera.GetProjectionMatrix(size.X / size.Y) * camera.GetViewMatrix() * world;
        var (lo, hi) = DebrisLocalBounds(editor);
        float distance = MathF.Pow(9f * UiTheme.Scale, 2);
        float depth = float.PositiveInfinity;
        int handle = -1;
        vec3 anchor = vec3.Zero;
        for (int i = 0; i <= DebrisMoveHandle; i++)
        {
            vec3 point = DebrisHandlePosition(lo, hi, i);
            if (!TryProjectDebris(matrix, point, min, size, out var screen, out float z)) continue;
            if (i != DebrisMoveHandle)
            {
                vec3 axis = vec3.Zero;
                axis[i / 2] = 1;
                if (!TryProjectDebris(matrix, point + axis, min, size, out var along, out _) ||
                    Vector2.DistanceSquared(screen, along) < 4)
                    continue;
            }
            float d = Vector2.DistanceSquared(screen, mouse);
            if (d > distance || (d == distance && z >= depth)) continue;
            (distance, depth, handle, anchor) = (d, z, i, point);
        }
        if (handle < 0) return false;

        mat4 inverse = world.Inverse;
        vec3 normal = (inverse * new vec4(camera.ProjectRayNormal(min + size * 0.5f, min, size), 0)).xyz.Normalized;
        if (!TryDebrisGrab(camera, min, size, mouse, inverse, handle, anchor, normal, out var start)) return false;
        _debrisDrag = new DebrisDrag(editor, editor.Region, handle, anchor, normal, start, inverse);
        _input.ClearPendingPick();
        _pendingPickX = _pendingPickY = float.NaN;
        return true;
    }

    internal static SchematicDebrisRegion MoveDebrisBounds(SchematicDebrisRegion region, vec3 dimensions,
        int handle, vec3 displacement)
    {
        vec3 min = region.Min, max = region.Max;
        if (handle == DebrisMoveHandle)
        {
            for (int axis = 0; axis < 3; axis++)
            {
                float step = Math.Clamp(MathF.Round(displacement[axis]), -min[axis], dimensions[axis] - 1 - max[axis]);
                min[axis] += step;
                max[axis] += step;
            }
        }
        else
        {
            int axis = handle / 2;
            float step = MathF.Round(displacement[axis]);
            if ((handle & 1) == 0) min[axis] = Math.Clamp(min[axis] + step, 0, max[axis]);
            else max[axis] = Math.Clamp(max[axis] + step, min[axis], dimensions[axis] - 1);
        }
        return SchematicDebrisRegion.FromCorners(min, max, region.Shape);
    }

    private static bool TryDebrisGrab(Camera camera, Vector2 min, Vector2 size, Vector2 mouse, mat4 inverse,
        int handle, vec3 anchor, vec3 normal, out vec3 grabbed)
    {
        var origin = (inverse * new vec4(camera.ProjectRayOrigin(mouse, min, size), 1)).xyz;
        var ray = (inverse * new vec4(camera.ProjectRayNormal(mouse, min, size), 0)).xyz.Normalized;
        var offset = origin - anchor;
        if (handle == DebrisMoveHandle)
        {
            float denominator = vec3.Dot(ray, normal);
            grabbed = MathF.Abs(denominator) > 1e-4f
                ? origin - ray * (vec3.Dot(offset, normal) / denominator) : new vec3(float.NaN);
        }
        else
        {
            int axis = handle / 2;
            float parallel = ray[axis], denominator = 1 - parallel * parallel;
            grabbed = vec3.Zero;
            grabbed[axis] = denominator > 1e-4f
                ? (offset[axis] - vec3.Dot(ray, offset) * parallel) / denominator : float.NaN;
        }
        return float.IsFinite(grabbed.LengthSqr);
    }

    private static (vec3 Min, vec3 Max) DebrisLocalBounds(PropertiesPanel.DebrisBoundsEditor editor)
    {
        vec3 grid = SchematicDebrisRegion.GridOrigin(editor.Terrain.SchematicDimensions!.Value);
        return (grid + editor.Region.Min, grid + editor.Region.Max + vec3.Ones);
    }

    private static vec3 DebrisHandlePosition(vec3 lo, vec3 hi, int handle)
    {
        vec3 point = (lo + hi) * 0.5f;
        if (handle != DebrisMoveHandle) point[handle / 2] = ((handle & 1) == 0 ? lo : hi)[handle / 2];
        return point;
    }

    private static bool TryProjectDebris(mat4 matrix, vec3 point, Vector2 min, Vector2 size,
        out Vector2 screen, out float depth)
    {
        vec4 clip = matrix * new vec4(point, 1);
        depth = clip.z / clip.w;
        screen = min + new Vector2((1 + clip.x / clip.w) * size.X, (1 - clip.y / clip.w) * size.Y) * 0.5f;
        return clip.w > 0 && depth >= -1 && depth <= 1 && float.IsFinite(screen.X) && float.IsFinite(screen.Y);
    }

    private void RenderTerrainDebrisOverlay(Camera camera, Vector2 min, Vector2 size)
    {
        if (ActiveDebrisEditor() is not { } editor || size.X < 1 || size.Y < 1) return;
        var (lo, hi) = DebrisLocalBounds(editor);
        vec3 center = (lo + hi) * 0.5f, half = (hi - lo) * 0.5f;
        mat4 matrix = camera.GetProjectionMatrix(size.X / size.Y) * camera.GetViewMatrix() * editor.Terrain.GetWorldMatrix();
        var draw = ImGui.GetWindowDrawList();
        draw.PushClipRect(min, min + size, true);
        const uint outline = 0xff40c0ffu;

        if (editor.Region.Shape == SchematicDebrisShape.Box)
        {
            for (int i = 0; i < 8; i++)
                for (int axis = 0; axis < 3; axis++)
                    if ((i & (1 << axis)) == 0) Line(Corner(i), Corner(i | (1 << axis)));
        }
        else if (editor.Region.Shape == SchematicDebrisShape.Ellipsoid)
        {
            Ring(center, 0, 1);
            Ring(center, 0, 2);
            Ring(center, 1, 2);
        }
        else
        {
            vec3 top = new(center.x, hi.y, center.z), bottom = new(center.x, lo.y, center.z);
            Ring(top, 0, 2);
            Ring(bottom, 0, 2);
            foreach (vec3 edge in new[] { vec3.UnitX * half.x, -vec3.UnitX * half.x,
                         vec3.UnitZ * half.z, -vec3.UnitZ * half.z })
                Line(bottom + edge, top + edge);
        }

        for (int i = 0; i <= DebrisMoveHandle; i++)
        {
            if (!TryProjectDebris(matrix, DebrisHandlePosition(lo, hi, i), min, size, out var screen, out _)) continue;
            uint color = i == DebrisMoveHandle ? 0xffffffffu : outline;
            if (_debrisDrag?.Handle == i) color = 0xff30f0ffu;
            float radius = (i == DebrisMoveHandle ? 4f : 5f) * UiTheme.Scale;
            if (i == DebrisMoveHandle)
                draw.AddRectFilled(screen - new Vector2(radius), screen + new Vector2(radius), color);
            else
                draw.AddCircleFilled(screen, radius, color);
        }
        draw.PopClipRect();

        vec3 Corner(int corner) => new((corner & 1) == 0 ? lo.x : hi.x,
            (corner & 2) == 0 ? lo.y : hi.y, (corner & 4) == 0 ? lo.z : hi.z);

        void Line(vec3 a, vec3 b)
        {
            if (TryProjectDebris(matrix, a, min, size, out var p, out _) &&
                TryProjectDebris(matrix, b, min, size, out var q, out _))
                draw.AddLine(p, q, outline, 2f * UiTheme.Scale);
        }

        void Ring(vec3 position, int a, int b)
        {
            const int segments = 48;
            vec3 previous = position;
            previous[a] += half[a];
            for (int step = 1; step <= segments; step++)
            {
                float angle = step * (MathF.Tau / segments);
                vec3 next = position;
                next[a] += MathF.Cos(angle) * half[a];
                next[b] += MathF.Sin(angle) * half[b];
                Line(previous, next);
                previous = next;
            }
        }
    }
}
