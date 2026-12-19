using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemade.gizmo;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemadeNuxi.core;

/// <summary>
/// Manages the editor selection state.  Ported from ExampleSelectionManager (Godot reference),
/// skipping Gizmo3D, EditorCommandHistory, ProjectManager and timeline dependencies that do not
/// yet exist in this MonoGame codebase.
/// </summary>
public class SelectionManager
{
    // ── Singleton ────────────────────────────────────────────────────────────

    public static SelectionManager Instance { get; private set; }

    /// <summary>
    /// Creates the singleton instance.  Call once from App.Initialize() before any
    /// UI panel tries to access SelectionManager.Instance.
    /// </summary>
    public static void Initialize()
    {
        Instance = new SelectionManager();
    }

    // ── State ────────────────────────────────────────────────────────────────

    /// <summary>All currently selected scene objects (may be more than one).</summary>
    public List<SceneObject> SelectedObjects { get; } = new();

    /// <summary>
    /// Reference to the Timeline panel for auto-keyframing on gizmo transforms.
    /// Assign from MainWindow after both are created.
    /// </summary>
    public Timeline? Timeline { get; set; }

    /// <summary>
    /// The 3D gizmo used to transform selected objects.
    /// Assign from Viewport after both are created.
    /// </summary>
    private Gizmo3D? _gizmo;
    public Gizmo3D? Gizmo
    {
        set
        {
            if (_gizmo != null)
                _gizmo.TransformEnd -= OnGizmoTransformEnd;
            _gizmo = value;
            if (_gizmo != null)
                _gizmo.TransformEnd += OnGizmoTransformEnd;
        }
    }

    /// <summary>
    /// Incrementing counter used to generate unique pick-colour IDs.
    /// Starts at 1 so that ID 0 can mean "nothing".
    /// </summary>
    private int _nextPickColorId = 1;

    // ── Events ───────────────────────────────────────────────────────────────

    /// <summary>Raised whenever the selection changes (object added, removed, or cleared).</summary>
    public event Action SelectionChanged;

    // ── Private constructor (force use of Initialize()) ──────────────────────

    private SelectionManager() { }

    // ── Gizmo integration ────────────────────────────────────────────────────

    /// <summary>
    /// Re-syncs the gizmo's selection list with <see cref="SelectedObjects"/>.
    /// Safe to call when <see cref="Gizmo"/> is null.
    /// </summary>
    public void SyncGizmoSelection()
    {
        if (_gizmo == null) return;
        _gizmo.ClearSelection();
        foreach (var obj in SelectedObjects)
        {
            if (!obj.IsHiddenForRendering())
                _gizmo.Select(obj);
        }
    }

    private void OnGizmoTransformEnd(Gizmo3D.TransformMode mode, Gizmo3D.TransformPlane plane)
    {
        if (mode == Gizmo3D.TransformMode.Bend)
            MineImatorSimplyRemade.core.project.ProjectManager.Instance.SetDirty(true);

        // Record auto-keyframes for the transformed properties.
        if (Timeline != null)
        {
            string[] axes = plane switch
            {
                Gizmo3D.TransformPlane.X => ["x"],
                Gizmo3D.TransformPlane.Y => ["y"],
                Gizmo3D.TransformPlane.Z => ["z"],
                Gizmo3D.TransformPlane.XY => ["x", "y"],
                Gizmo3D.TransformPlane.XZ => ["x", "z"],
                Gizmo3D.TransformPlane.YZ => ["y", "z"],
                Gizmo3D.TransformPlane.View => ["x", "y", "z"],
                _ => throw new ArgumentOutOfRangeException(nameof(plane), plane, null)
            };
            if (mode == Gizmo3D.TransformMode.Translate ||
                (mode == Gizmo3D.TransformMode.Rotate && _gizmo?.IsLocalAxisEdit == true))
                axes = ["x", "y", "z"];

            foreach (var obj in SelectedObjects)
            {
                if (_gizmo?.IsSelected(obj) != true)
                    continue;

                string? property = mode switch
                {
                    Gizmo3D.TransformMode.Translate => "position",
                    Gizmo3D.TransformMode.Rotate => "rotation",
                    Gizmo3D.TransformMode.Scale => "scale",
                    Gizmo3D.TransformMode.Bend when obj is MiBoneSceneObject => "bend",
                    _ => null
                };

                if (property == null) continue;
                foreach (string axis in axes)
                    Timeline.RecordAutoKeyframe(obj, $"{property}.{axis}");
                if (mode == Gizmo3D.TransformMode.Translate && _gizmo.NormalAlignmentApplied)
                    foreach (string axis in new[] { "x", "y", "z" })
                        Timeline.RecordAutoKeyframe(obj, $"rotation.{axis}");
            }
        }

        // Notify all listeners (e.g. PropertiesPanel) so they can refresh.
        SelectionChanged?.Invoke();
    }

    // ── Public API ───────────────────────────────────────────────────────────

    /// <summary>
    /// Adds <paramref name="obj"/> to the selection.
    /// Recursively includes descendants whose selection inheritance chain is enabled.
    /// No-op if nothing changes or if <c>obj.IsSelectable</c> is false.
    /// </summary>
    public void SelectObject(SceneObject obj)
    {
        if (obj == null) return;
        if (!obj.IsSelectable) return;
        if (!AddInheritedSelection(obj)) return;

        SyncGizmoSelection();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Replaces the current selection with <paramref name="obj"/> and emits one
    /// selection change notification. A matching selection is a no-op.
    /// </summary>
    public void SelectOnly(SceneObject? obj)
    {
        var desired = new List<SceneObject>();
        if (obj != null && obj.IsSelectable)
            CollectInheritedSelection(obj, desired);

        bool unchanged = SelectedObjects.Count == desired.Count;
        if (unchanged)
        {
            for (int i = 0; i < desired.Count; i++)
            {
                if (!ReferenceEquals(SelectedObjects[i], desired[i]))
                {
                    unchanged = false;
                    break;
                }
            }
        }
        if (unchanged) return;

        var desiredSet = desired.ToHashSet();
        foreach (var selected in SelectedObjects)
            if (!desiredSet.Contains(selected))
                selected.SetSelected(false);

        foreach (var selected in desired)
            if (!selected.IsSelected)
                selected.SetSelected(true);

        SelectedObjects.Clear();
        SelectedObjects.AddRange(desired);
        SyncGizmoSelection();
        SelectionChanged?.Invoke();
    }

    private bool AddInheritedSelection(SceneObject obj)
    {
        bool changed = false;
        if (obj.IsSelectable && !SelectedObjects.Contains(obj))
        {
            SelectedObjects.Add(obj);
            obj.SetSelected(true);
            changed = true;
        }
        foreach (var child in obj.Children)
        {
            if (!obj.CombineChildren && child.InheritSelect)
                changed |= AddInheritedSelection(child);
        }
        return changed;
    }

    private static void CollectInheritedSelection(SceneObject obj, List<SceneObject> destination)
    {
        if (obj.IsSelectable)
            destination.Add(obj);
        foreach (var child in obj.Children)
            if (!obj.CombineChildren && child.InheritSelect)
                CollectInheritedSelection(child, destination);
    }

    /// <summary>
    /// Removes <paramref name="obj"/> from the selection.
    /// No-op if it is not currently selected.
    /// </summary>
    public void DeselectObject(SceneObject obj)
    {
        if (obj == null) return;
        if (!SelectedObjects.Contains(obj)) return;

        SelectedObjects.Remove(obj);
        obj.SetSelected(false);

        SyncGizmoSelection();
        SelectionChanged?.Invoke();
    }

    /// <summary>
    /// Selects <paramref name="obj"/> if it is not selected, or deselects it if it is.
    /// </summary>
    public void ToggleSelection(SceneObject obj)
    {
        if (obj == null) return;

        if (SelectedObjects.Contains(obj))
            DeselectObject(obj);
        else
            SelectObject(obj);
    }

    /// <summary>
    /// Deselects all objects and fires <see cref="SelectionChanged"/>.
    /// </summary>
    public void ClearSelection()
    {
        if (SelectedObjects.Count == 0) return;

        foreach (var obj in SelectedObjects)
            obj.SetSelected(false);

        SelectedObjects.Clear();

        SyncGizmoSelection();
        SelectionChanged?.Invoke();
    }

    /// <summary>Returns whether <paramref name="obj"/> is in the current selection.</summary>
    public bool IsSelected(SceneObject obj)
    {
        return obj != null && SelectedObjects.Contains(obj);
    }

    /// <summary>
    /// Generates a new globally-unique object identifier and a unique pick-colour ID.
    /// </summary>
    /// <returns>
    /// A tuple of (<c>uuid</c>) a GUID string, and (<c>pickColorId</c>) a
    /// monotonically-increasing integer suitable for colour-picking in a render pass.
    /// </returns>
    public (string uuid, int pickColorId) GetNextObjectId()
    {
        var uuid = Guid.NewGuid().ToString();
        var pickColorId = _nextPickColorId;
        _nextPickColorId++;
        return (uuid, pickColorId);
    }
}
