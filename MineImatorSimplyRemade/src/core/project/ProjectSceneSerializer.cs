using System.Globalization;
using System.Text.Json;
using MineImatorSimplyRemade.core.math;
using MineImatorSimplyRemade.core;
using MineImatorSimplyRemade.core.history;
using MineImatorSimplyRemade.core.mdl;
using MineImatorSimplyRemade.core.mdl.material;
using MineImatorSimplyRemade.core.mdl.meshes;
using MineImatorSimplyRemade.core.mdl.mineImator;
using MineImatorSimplyRemade.core.ui.Panels;
using MineImatorSimplyRemadeNuxi.core;
using MineImatorSimplyRemadeNuxi.core.objs;
using MineImatorSimplyRemadeNuxi.core.objs.sceneObjects;

namespace MineImatorSimplyRemade.core.project;

public static class ProjectSceneSerializer
{
    private sealed class ImportedIkRestoreState
    {
        private readonly Dictionary<string, string> _objectIds = new(StringComparer.Ordinal);
        private readonly List<(SceneObject Object, BoneConstraint[] Constraints, CopyConstraint[] CopyConstraints,
            Dictionary<string, List<ObjectKeyframe>> Tracks)> _imported = new();

        public void CaptureHierarchy(SceneObject obj)
        {
            _imported.Add((obj, obj is BoneSceneObject bone ? bone.Constraints.ToArray() : Array.Empty<BoneConstraint>(),
                obj.CopyConstraints.ToArray(),
                obj.Keyframes.Where(pair => pair.Key.StartsWith("constraint.", StringComparison.Ordinal) ||
                        pair.Key.StartsWith("copy_constraint.", StringComparison.Ordinal) ||
                        pair.Key.StartsWith("shader_graph.", StringComparison.Ordinal) && pair.Key.EndsWith(".target", StringComparison.Ordinal))
                    .ToDictionary(pair => pair.Key, pair => pair.Value)));
            foreach (var child in obj.Children)
                CaptureHierarchy(child);
        }

        public void RecordObjectId(SceneObject obj, ProjectSceneObjectEntry entry)
        {
            if (!string.IsNullOrEmpty(obj.ObjectId) && !string.IsNullOrWhiteSpace(entry.ObjectId))
                _objectIds[obj.ObjectId] = entry.ObjectId;
        }

        public void RemapReferences()
        {
            // Saved constraints/tracks are new instances and already contain saved IDs.
            foreach (var imported in _imported)
            {
                if (imported.Object is BoneSceneObject bone)
                    foreach (var constraint in imported.Constraints)
                        if (bone.Constraints.Contains(constraint))
                            RemapInverseKinematicsReferences(constraint.InverseKinematics, _objectIds);
                foreach (var constraint in imported.CopyConstraints)
                    if (imported.Object.CopyConstraints.Contains(constraint) &&
                        !string.IsNullOrEmpty(constraint.TargetObjectId) &&
                        _objectIds.TryGetValue(constraint.TargetObjectId, out string? targetId))
                        constraint.TargetObjectId = targetId;
                foreach (var pair in imported.Tracks)
                    if (imported.Object.Keyframes.TryGetValue(pair.Key, out var current) && ReferenceEquals(current, pair.Value))
                        RemapConstraintTrackReferences(pair.Key, current, _objectIds);
            }
        }
    }

    internal static ProjectSceneObjectEntry CaptureObjectState(SceneObject obj)
    {
        return SerializeNode(obj, includeChildren: false, out _);
    }

    internal static void ApplyObjectStates(
        PropertiesPanel? propertiesPanel,
        IEnumerable<(SceneObject Object, ProjectSceneObjectEntry Entry)> states)
    {
        (SceneObject Object, ProjectSceneObjectEntry Entry)[] stateArray = states.ToArray();
        foreach ((SceneObject obj, ProjectSceneObjectEntry entry) in stateArray)
            ApplyEntryToObject(obj, entry, propertiesPanel?.SpawnMenu);
        propertiesPanel?.LoadPendingAlbedoTextures(stateArray.Select(state => state.Object));
    }

    public static ProjectSceneObjectEntry SerializeObjectForLibrary(SceneObject obj)
    {
        var entry = SerializeNode(obj);
        return entry;
    }

    public static SceneObject? SpawnObjectFromEntry(ProjectSceneObjectEntry entry, Viewport viewport, SpawnMenu spawnMenu, SceneObject? parent = null)
    {
        if (entry == null || viewport == null || spawnMenu == null)
            return null;

        SceneObject obj = RestoreNode(entry, viewport, spawnMenu, parent);
        var objectIds = new Dictionary<string, string>(StringComparer.Ordinal);
        AssignFreshIds(obj);
        RemapReferences(obj);
        return obj;

        void AssignFreshIds(SceneObject node)
        {
            string oldId = node.ObjectId;
            node.ObjectId = Guid.NewGuid().ToString("N");
            if (!string.IsNullOrEmpty(oldId))
                objectIds[oldId] = node.ObjectId;
            foreach (var child in node.Children)
                AssignFreshIds(child);
        }

        void RemapReferences(SceneObject node)
        {
            RemapObjectReferences(node, objectIds);
            foreach (var child in node.Children)
                RemapReferences(child);
        }
    }

    public static bool TryApplySceneObjectRoots(
        ProjectManifest manifest,
        Viewport viewport,
        PropertiesPanel? propertiesPanel,
        IReadOnlyList<int> rootIndices)
    {
        foreach (int rootIndex in rootIndices)
        {
            if ((uint)rootIndex >= (uint)manifest.SceneObjects.Count ||
                (uint)rootIndex >= (uint)viewport.SceneObjects.Count ||
                !HasMatchingHierarchy(viewport.SceneObjects[rootIndex], manifest.SceneObjects[rootIndex]))
                return false;
        }

        foreach (int rootIndex in rootIndices)
            ApplyEntryToHierarchy(viewport.SceneObjects[rootIndex], manifest.SceneObjects[rootIndex], propertiesPanel?.SpawnMenu);

        propertiesPanel?.LoadPendingAlbedoTextures(viewport.SceneObjects);
        return true;
    }

    internal static bool TryApplySceneObjectStates(
        Viewport viewport,
        PropertiesPanel? propertiesPanel,
        IReadOnlyList<SceneHistoryAction.SceneObjectState> states)
    {
        var targets = new List<(SceneObject Object, ProjectSceneObjectEntry Entry)>(states.Count);
        foreach (SceneHistoryAction.SceneObjectState state in states)
        {
            if (state.IndexPath.Count == 0 || (uint)state.IndexPath[0] >= (uint)viewport.SceneObjects.Count)
                return false;

            SceneObject target = viewport.SceneObjects[state.IndexPath[0]];
            for (int depth = 1; depth < state.IndexPath.Count; depth++)
            {
                int childIndex = state.IndexPath[depth];
                if ((uint)childIndex >= (uint)target.Children.Count)
                    return false;
                target = target.Children[childIndex];
            }

            if (!string.Equals(target.ObjectId, state.Entry.ObjectId, StringComparison.Ordinal))
                return false;
            targets.Add((target, state.Entry));
        }

        foreach ((SceneObject target, ProjectSceneObjectEntry entry) in targets)
            ApplyEntryToObject(target, entry, propertiesPanel?.SpawnMenu);

        propertiesPanel?.LoadPendingAlbedoTextures(targets.Select(target => target.Object));
        return true;
    }

    private static bool HasMatchingHierarchy(SceneObject obj, ProjectSceneObjectEntry entry)
    {
        if (!string.Equals(obj.ObjectId, entry.ObjectId, StringComparison.Ordinal) || obj.Children.Count != entry.Children.Count)
            return false;

        for (int index = 0; index < obj.Children.Count; index++)
        {
            if (!HasMatchingHierarchy(obj.Children[index], entry.Children[index]))
                return false;
        }

        return true;
    }

    private static void ApplyEntryToHierarchy(SceneObject obj, ProjectSceneObjectEntry entry, SpawnMenu? spawnMenu)
    {
        ApplyEntryToObject(obj, entry, spawnMenu);
        for (int index = 0; index < obj.Children.Count; index++)
            ApplyEntryToHierarchy(obj.Children[index], entry.Children[index], spawnMenu);
    }

    public static void WriteSceneToManifest(ProjectManifest manifest, Viewport viewport, Timeline? timeline = null, PropertiesPanel? propertiesPanel = null)
    {
        SyncObjectLibraryFromScene(manifest, viewport.SceneObjects);
        WriteSceneMetadataToManifest(manifest, viewport, timeline, propertiesPanel);

        manifest.SceneObjects = viewport.SceneObjects
            .Where(obj => !obj.IsRuntimeTransient)
            .Select(SerializeNode)
            .ToList();
    }

    internal static void WriteSceneMetadataToManifest(ProjectManifest manifest, Viewport viewport, Timeline? timeline = null, PropertiesPanel? propertiesPanel = null)
    {
        propertiesPanel?.WriteProjectSettingsToManifest(manifest);

        manifest.WorkCamera = new ProjectWorkCameraState
        {
            Target = ToProjectVec3(viewport.Camera.Target),
            Yaw = viewport.Camera.Yaw,
            Pitch = viewport.Camera.Pitch,
            Distance = viewport.Camera.Distance
        };

        // Persist which camera the preview viewport is currently using (0 = work camera)
        manifest.ActivePreviewCameraIndex = viewport.PreviewViewport?.SelectedCameraIndex ?? 0;

        // Save currently selected object names so selection can be restored on undo/redo
        manifest.SelectedObjectNames = SelectionManager.Instance?.SelectedObjects
            .Select(obj => GetObjectPath(obj))
            .Where(name => !string.IsNullOrEmpty(name))
            .ToList() ?? new();

        if (timeline != null)
            manifest.Timeline = timeline.ExportProjectState();

        if (timeline != null)
            manifest.AudioTracks = timeline.AudioTracks
                .Select(t => t.ManifestEntry)
                .ToList();
    }

    public static void LoadSceneFromManifest(ProjectManifest manifest, Viewport viewport, SpawnMenu spawnMenu, Timeline? timeline = null, PropertiesPanel? propertiesPanel = null)
    {
        propertiesPanel?.LoadProjectSettingsFromManifest(manifest);

        ApplyWorkCameraState(manifest.WorkCamera, viewport.Camera);

        ClearScene(viewport);

        var importedIkState = new ImportedIkRestoreState();
        foreach (var root in manifest.SceneObjects)
            RestoreNode(root, viewport, spawnMenu, parent: null, importedIkState: importedIkState);
        importedIkState.RemapReferences();

        // Restore albedo textures that were saved with a path but not yet loaded onto the GPU
        propertiesPanel?.LoadPendingAlbedoTextures(viewport.SceneObjects);

        // Restore selection after scene is loaded
        SelectionManager.Instance?.ClearSelection();
        if (manifest.SelectedObjectNames != null && manifest.SelectedObjectNames.Count > 0 && SelectionManager.Instance != null)
        {
            foreach (var objectPath in manifest.SelectedObjectNames)
            {
                var obj = FindObjectByPath(viewport.SceneObjects, objectPath);
                if (obj != null)
                    SelectionManager.Instance.SelectObject(obj);
            }
        }

        timeline?.ImportProjectState(manifest.Timeline);

        if (timeline != null && manifest.AudioTracks != null)
            timeline.LoadAudioTracksFromManifest(manifest.AudioTracks);

        // Keep timeline FPS aligned with project settings after timeline state is restored.
        if (propertiesPanel != null)
            timeline?.SetFrameRate(propertiesPanel.GetFramerate());

        // Restore preview viewport selected camera index (after scene objects restored so spawned cameras exist)
        if (viewport.PreviewViewport != null)
            viewport.PreviewViewport.SelectedCameraIndex = manifest.ActivePreviewCameraIndex;

        // Re-apply active-camera flags now that the full scene exists so
        // SetActiveExclusive can demote every other camera in a single pass.
        var activeCam = FindActiveCameraFromEntries(manifest.SceneObjects, viewport.SceneObjects);
        if (activeCam != null)
            CameraSceneObject.SetActiveExclusive(activeCam);
    }

    private static CameraSceneObject? FindActiveCameraFromEntries(
        IEnumerable<ProjectSceneObjectEntry> entries,
        IEnumerable<SceneObject> loadedObjects)
    {
        // Walk entries in parallel to the loaded hierarchy and return the
        // CameraSceneObject that corresponds to an entry with CameraActive=true.
        using var entryEnum = entries.GetEnumerator();
        using var objEnum   = loadedObjects.GetEnumerator();
        while (entryEnum.MoveNext() && objEnum.MoveNext())
        {
            var match = FindActiveCameraRecursive(entryEnum.Current, objEnum.Current);
            if (match != null) return match;
        }
        return null;
    }

    private static CameraSceneObject? FindActiveCameraRecursive(
        ProjectSceneObjectEntry entry, SceneObject obj)
    {
        if (entry.CameraActive && obj is CameraSceneObject cam)
            return cam;

        using var childEntryEnum = entry.Children.GetEnumerator();
        using var childObjEnum   = obj.Children.GetEnumerator();
        while (childEntryEnum.MoveNext() && childObjEnum.MoveNext())
        {
            var match = FindActiveCameraRecursive(childEntryEnum.Current, childObjEnum.Current);
            if (match != null) return match;
        }
        return null;
    }

    private static ProjectSceneObjectEntry SerializeNode(SceneObject obj)
    {
        return SerializeNode(obj, includeChildren: true, out _);
    }

    private static ProjectSceneObjectEntry SerializeNode(SceneObject obj, bool includeChildren, out int meshCount)
    {
        // Keep SceneObjectFingerprint aligned with the authored values captured here.
        var pm = ProjectManager.Instance;
        var entry = new ProjectSceneObjectEntry
        {
            ObjectId = obj.ObjectId,
            LibrarySourceId = obj.LibrarySourceId,
            Name = obj.Name,
            ObjectType = obj.ObjectType,
            SpawnCategory = obj.SpawnCategory,
            BlockVariant = obj.BlockVariant,
            HasBannerPattern = obj.HasBannerPattern,
            BannerBaseColor = obj.BannerBaseColor,
            BannerPatternLayers = obj.BannerPatternLayers.Select(layer => layer.Clone()).ToList(),
            TextureType = obj.TextureType,
            ResourcePackId = MinecraftDataLoader.NormalizeResourcePackStack(obj.ResourcePackId),
            NormalResourcePackId = obj.NormalResourcePackId,
            EmissionResourcePackId = obj.EmissionResourcePackId,
            SourceAssetPath = pm.ToAssetReference(obj.SourceAssetPath),
            SourceNodePath = obj.SourceNodePath?.ToList(),
            RestoreExactChildren = obj.RestoreExactChildren,
            AlbedoTexturePath = pm.ToProjectRelativePath(obj.AlbedoTexturePath),
            NormalTexturePath = pm.ToAssetReference(obj.NormalTexturePath),
            EmissionTexturePath = pm.ToAssetReference(obj.EmissionTexturePath),
            SurfaceTexturePath = pm.ToAssetReference(obj.SurfaceTexturePath),
            OcclusionTexturePath = obj.OcclusionTexturePath == null ? null : pm.ToAssetReference(obj.OcclusionTexturePath),
            RoughnessTexturePath = obj.RoughnessTexturePath == null ? null : pm.ToAssetReference(obj.RoughnessTexturePath),
            MetallicTexturePath = obj.MetallicTexturePath == null ? null : pm.ToAssetReference(obj.MetallicTexturePath),
            HeightTexturePath = obj.HeightTexturePath == null ? null : pm.ToAssetReference(obj.HeightTexturePath),
            CameraTextureObjectId = obj.CameraTextureObjectId,
            TemporaryItemSheetPath = pm.ToProjectRelativePath(obj.TemporaryItemSheetPath),
            TemporaryItemSheetCacheKey = obj.TemporaryItemSheetCacheKey,
            TemporaryItemSheetColumns = obj.TemporaryItemSheetColumns,
            TemporaryItemSheetRows = obj.TemporaryItemSheetRows,
            TemporaryItemSheetColumnIndex = obj.TemporaryItemSheetColumnIndex,
            TemporaryItemSheetRowIndex = obj.TemporaryItemSheetRowIndex,
            TextureOverridePath = pm.ToAssetReference(obj.TextureOverridePath),
            Position = ToProjectVec3(obj.Position),
            Rotation = ToProjectVec3(obj.Rotation),
            BoneOffsetRotation = obj is MiBoneSceneObject { AuthoredOffsetRotation: { } offsetRotation }
                ? ToProjectVec3(offsetRotation) : null,
            Scale = ToProjectVec3(obj.Scale),
            CopyConstraints = obj.CopyConstraints.Select(SerializeCopyConstraint).ToList(),
            Wiggle = obj is BoneSceneObject wiggleBone ? wiggleBone.Wiggle : null,
            WiggleBake = obj is BoneSceneObject bakedBone ? bakedBone.WiggleBake : null,
            WiggleRig = obj.WiggleRig,
            WiggleCollider = obj.WiggleCollider,
            Modifiers = obj.Modifiers.Select(modifier => modifier.Validated()).ToList(),
            BendAngle = obj is MiBoneSceneObject bendBone && bendBone.BendParameters is { } bend
                ? ToProjectVec3(bend.Angle)
                : null,
            PivotOffset = ToProjectVec3(obj.PivotOffset),
            InheritPosition = obj.InheritPosition,
            InheritRotation = obj.InheritRotation,
            InheritScale = obj.InheritScale,
            UsePropertyInheritance = obj.UsePropertyInheritance,
            InheritAlpha = obj.InheritAlpha,
            InheritColor = obj.InheritColor,
            InheritTexture = obj.InheritTexture,
            InheritSurface = obj.InheritSurface,
            InheritSubsurface = obj.InheritSubsurface,
            InheritGlowColor = obj.InheritGlowColor,
            InheritSelect = obj.InheritSelect,
            InheritModifiers = obj.InheritModifiers,
            CombineChildren = obj.CombineChildren,
            InheritPose = obj.InheritPose,
            ScaleResize = obj.ScaleResize,
            LockBend = obj.LockBend,
            TagColor = obj.TagColor,
            // Preserve attachment if an internal part is restored as a regular library/fallback object.
            LockToBentHalf = obj is MiBoneSceneObject ? obj.LockBend > 0f : obj.LockToBentHalf,
            InheritBend = obj is MiBoneSceneObject bendSource ? bendSource.BendParameters?.InheritBend : null,
            InheritPivotOffset = obj.InheritPivotOffset,
            PivotOffsetInheritsModelOrigin = obj.PivotOffsetInheritsModelOrigin,
            InheritVisibility = obj.InheritVisibility,
            ObjectVisible = obj.ObjectVisible,
            IsHidden = obj.IsHidden,
            CastShadow = obj.CastShadow,
            IgnoreDepth = obj.IgnoreDepth,
            InvertFaces = obj.InvertFaces,
            BlurTexture = obj.BlurTexture,
            TextureMipmaps = obj.TextureMipmaps,
            IncludeInAmbientOcclusion = obj.IncludeInAmbientOcclusion,
            IncludeInFog = obj.IncludeInFog,
            AffectedByWind = obj.AffectedByWind,
            TerrainAffectedByWind = obj.TerrainAffectedByWind,
            WaterAffectedByWind = obj.WaterAffectedByWind,
            RenderInHighQuality = obj.RenderInHighQuality,
            RenderInLowQuality = obj.RenderInLowQuality,
            RenderDepthOffset = obj.RenderDepthOffset,
            IsSelectable = obj.IsSelectable,
            IsLocked = obj.IsLocked,
            HideInSceneTree = obj.HideInSceneTree,
            HasMaterialOverrides = obj.HasExplicitMaterialSettings,
            TileX = obj.GetEffectiveTileX(),
            TileY = obj.GetEffectiveTileY(),
            TileZ = obj.GetEffectiveTileZ(),
            SceneryRandomize = obj.SceneryRandomize,
            SceneryCutout = obj.SceneryCutout,
            BuildCells = obj.BuildCells,
            DebrisSpawnerId = obj.DebrisSpawnerId,
            BlockMeshOriginVersion = 1,
            PrimitivePlaneOrientation = obj.SpawnCategory == "Primitives" && obj.ObjectType == "Plane"
                ? obj.Visuals.OfType<PlaneMesh>().FirstOrDefault()?.Orientation ?? PlaneOrientation.XY
                : PlaneOrientation.XY,
            PrimitivePlaneSubdivisions = obj.SpawnCategory == "Primitives" && obj.ObjectType == "Plane"
                ? obj.Visuals.OfType<PlaneMesh>().FirstOrDefault()?.Subdivisions ?? Math.Clamp(obj.PrimitivePlaneSubdivisions, 1, 256)
                : 1,
            PrimitivePlaneFaceCamera = obj.SpawnCategory == "Primitives" && obj.ObjectType == "Plane"
                ? obj.PrimitivePlaneFaceCamera
                : false,
            PrimitiveCubeMapped = obj.SpawnCategory == "Primitives" && obj.ObjectType == "Cube"
                ? obj.PrimitiveCubeMapped
                : false,
            PrimitiveSphereSmooth = obj.PrimitiveSphereSmooth,
            PrimitiveSphereSegments = obj.PrimitiveSphereSegments,
            PrimitiveSphereRings = obj.PrimitiveSphereRings,
            PrimitiveIcosphereSubdivision = obj.PrimitiveIcosphereSubdivision,
            PrimitiveIcosphereMorph = obj.PrimitiveIcosphereMorph,
            PrimitiveTorusMajorRadius = obj.PrimitiveTorusMajorRadius,
            PrimitiveTorusMinorRadius = obj.PrimitiveTorusMinorRadius,
            PrimitiveRadialSegments = obj.PrimitiveRadialSegments,
            PrimitiveRadialSmooth = obj.PrimitiveRadialSmooth,
            PrimitiveRadialClosed = obj.PrimitiveRadialClosed,
            PrimitiveRadialMapped = obj.PrimitiveRadialMapped,
            TextMeshFontPath = pm.ToAssetReference(obj.TextMeshFontPath),
            TextMeshBaseString = obj.TextMeshBaseString,
            TextMeshStringOverride = obj.TextMeshStringOverride,
            TextMeshExtruded = obj.TextMeshExtruded,
            TextMeshExtrusionDepth = obj.TextMeshExtrusionDepth,
            TextMeshFaceCamera = obj.TextMeshFaceCamera,
            TextMeshHorizontalAlignment = obj.TextMeshHorizontalAlignment,
            TextMeshVerticalAlignment = obj.TextMeshVerticalAlignment,
            TextMeshAntialiasing = obj.TextMeshAntialiasing,
            TextMeshFontSize = obj.TextMeshFontSize,
            TextMeshOutlineEnabled = obj.TextMeshOutlineEnabled,
            TextMeshOutlineColor = ToProjectVec4(obj.TextMeshOutlineColor),
            TextMeshOutlineThickness = obj.TextMeshOutlineThickness,
            Keyframes = SerializeKeyframes(obj)
        };

        if (obj is { HasExplicitMaterialSettings: true, MaterialSettings: not null })
        {
            entry.AlbedoColor = ToProjectVec4(obj.MaterialSettings.AlbedoColor);
            entry.BlendColor = ToProjectVec4(obj.MaterialSettings.BlendColor);
            entry.MixColor = ToProjectVec4(obj.MaterialSettings.MixColor);
            entry.ColorAdjustments = ProjectColorAdjustments.FromRuntime(obj.MaterialSettings.ColorAdjustments);
            entry.CustomShader = obj.MaterialSettings.CustomShader;
            entry.Metallic = obj.MaterialSettings.Metallic;
            entry.Roughness = obj.MaterialSettings.Roughness;
            entry.PbrEnabled = obj.MaterialSettings.PbrEnabled;
            entry.Reflection = obj.MaterialSettings.Reflection;
            entry.Ior = obj.MaterialSettings.Ior;
            entry.Transmission = obj.MaterialSettings.Transmission;
            entry.Specular = obj.MaterialSettings.Specular;
            entry.RefractionDepth = obj.MaterialSettings.RefractionDepth;
            entry.NormalStrength = obj.MaterialSettings.NormalStrength;
            entry.OcclusionStrength = obj.MaterialSettings.OcclusionStrength;
            entry.HeightScale = obj.MaterialSettings.HeightScale;
            entry.NormalEnabled = obj.MaterialSettings.NormalEnabled;
            entry.Transparency = obj.MaterialSettings.Transparency;
            entry.AlphaMode = obj.MaterialSettings.AlphaMode;
            entry.BlendMode = obj.MaterialSettings.BlendMode;
            entry.AlphaClipThreshold = obj.MaterialSettings.AlphaClipThreshold;
            entry.DoubleSided = obj.MaterialSettings.DoubleSided;
            entry.TextureOffsetH = obj.MaterialSettings.TextureOffset.x;
            entry.TextureOffsetV = obj.MaterialSettings.TextureOffset.y;
            entry.TextureRepeatH = obj.MaterialSettings.TextureRepeat.x;
            entry.TextureRepeatV = obj.MaterialSettings.TextureRepeat.y;
            entry.TextureMirrorH = obj.MaterialSettings.TextureMirror.x;
            entry.TextureMirrorV = obj.MaterialSettings.TextureMirror.y;
            entry.EmissionEnabled = obj.MaterialSettings.EmissionEnabled;
            entry.EmissionColor = ToProjectVec4(obj.MaterialSettings.EmissionColor);
            entry.EmissionEnergy = obj.MaterialSettings.EmissionEnergy;
            entry.Subsurface = obj.MaterialSettings.Subsurface;
            entry.SubsurfaceRadiusR = obj.MaterialSettings.SubsurfaceRadius.x;
            entry.SubsurfaceRadiusG = obj.MaterialSettings.SubsurfaceRadius.y;
            entry.SubsurfaceRadiusB = obj.MaterialSettings.SubsurfaceRadius.z;
            entry.SubsurfaceColor = ToProjectVec4(obj.MaterialSettings.SubsurfaceColor);
            entry.SubsurfaceHighlight = obj.MaterialSettings.SubsurfaceHighlight;
            entry.SubsurfaceHighlightStrength = obj.MaterialSettings.SubsurfaceHighlightStrength;
            entry.EmissionIndirectOnly = obj.MaterialSettings.EmissionIndirectOnly;
            entry.AutoEmission = obj.MaterialSettings.AutoEmission;
            entry.AutoEmissionColor = ToProjectVec4(obj.MaterialSettings.AutoEmissionColor);
            entry.AutoEmissionEnergy = obj.MaterialSettings.AutoEmissionEnergy;
            entry.GlintMode = obj.MaterialSettings.GlintMode;
            entry.GlintScale = obj.MaterialSettings.GlintScale;
            entry.GlintSpeed = obj.MaterialSettings.GlintSpeed;
            entry.GlintStrength = obj.MaterialSettings.GlintStrength;
            entry.GlintTexturePath = pm.ToAssetReference(obj.MaterialSettings.GlintTexturePath);
        }

        if (obj.SpawnCategory == "Items")
        {
            entry.ItemTileKey = obj.ItemTileKey;
            if (string.IsNullOrWhiteSpace(entry.ItemTileKey))
                entry.ItemTileKey = ExtractItemTileKey(obj) ?? "";
            entry.ItemIs3D = obj.Visuals.OfType<ExtrudedItemMesh>().FirstOrDefault()?.Is3D ?? true;
            entry.ItemBounce = obj.ItemBounce;
            entry.ItemSpin = obj.ItemSpin;
            entry.ItemFaceCamera = obj.ItemFaceCamera;
        }

        if (obj is ProceduralEffectSceneObject procedural)
            entry.ProceduralEffect = procedural.Settings;
        if (obj is FluidSceneObject fluid)
        {
            entry.Fluid = ProjectFluidSettings.From(fluid.Settings);
            entry.FluidBake = fluid.Bake is { } fluidBake ? ProjectFluidBake.From(fluidBake) : null;
        }
        if (obj is PathSceneObject path)
            entry.Path = path.Settings;
        if (obj is PathPointSceneObject point)
        {
            entry.PathPointAngle = point.PathPointAngle;
            entry.PathPointScale = point.PathPointScale;
        }
        entry.PathFollowObjectId = obj.PathFollowObjectId;
        entry.PathFollowOffset = obj.PathFollowOffset;

        if (obj is ParticleSpawnerSceneObject particleSpawner)
        {
            entry.ParticlePreset = (System.Text.Json.Nodes.JsonObject?)particleSpawner.Preset?.DeepClone();
            entry.ParticleSeed = particleSpawner.Seed;
            entry.ParticleFreeze = particleSpawner.Freeze;
            entry.ParticleAttractorObjectId = particleSpawner.AttractorObjectId;
            entry.ParticleSpawnRegionPathObjectId = particleSpawner.SpawnRegionPathObjectId;
            entry.ParticleAttractorForce = particleSpawner.AttractorForce;
            entry.ParticleLibraryEntryId = particleSpawner.ParticleLibraryEntryId;
            entry.ParticleLibraryDisplayName = particleSpawner.ParticleLibraryDisplayName;
            entry.ParticleEmitting = particleSpawner.Emitting;
            entry.ParticleOneShot = particleSpawner.OneShot;
            entry.ParticleAmount = particleSpawner.Amount;
            entry.ParticleSpawnRate = particleSpawner.SpawnRate;
            entry.ParticleLifetimeMin = particleSpawner.LifetimeMin;
            entry.ParticleLifetimeMax = particleSpawner.LifetimeMax;
            entry.ParticleSimulationSpeed = particleSpawner.SimulationSpeed;
            entry.ParticleLinearDamping = particleSpawner.LinearDamping;
            entry.ParticleAngularDamping = particleSpawner.AngularDamping;
            entry.ParticleEmissionShape = (int)particleSpawner.EmissionShape;
            entry.ParticleUseDirectionalEmission = particleSpawner.UseDirectionalEmission;
            entry.ParticleDirection = ToProjectVec3(particleSpawner.Direction);
            entry.ParticleSpreadDegrees = particleSpawner.SpreadDegrees;
            entry.ParticleInitialSpeedMin = particleSpawner.InitialSpeedMin;
            entry.ParticleInitialSpeedMax = particleSpawner.InitialSpeedMax;
            entry.ParticleSpawnBoxExtents = ToProjectVec3(particleSpawner.SpawnBoxExtents);
            entry.ParticleInitialVelocityMin = ToProjectVec3(particleSpawner.InitialVelocityMin);
            entry.ParticleInitialVelocityMax = ToProjectVec3(particleSpawner.InitialVelocityMax);
            entry.ParticleGravity = ToProjectVec3(particleSpawner.Gravity);
            entry.ParticleInitialRotationMinDegrees = ToProjectVec3(particleSpawner.InitialRotationMinDegrees);
            entry.ParticleInitialRotationMaxDegrees = ToProjectVec3(particleSpawner.InitialRotationMaxDegrees);
            entry.ParticleAngularVelocityMinDegrees = ToProjectVec3(particleSpawner.AngularVelocityMinDegrees);
            entry.ParticleAngularVelocityMaxDegrees = ToProjectVec3(particleSpawner.AngularVelocityMaxDegrees);
            entry.ParticleStartScaleMin = particleSpawner.StartScaleMin;
            entry.ParticleStartScaleMax = particleSpawner.StartScaleMax;
            entry.ParticleEndScaleMin = particleSpawner.EndScaleMin;
            entry.ParticleEndScaleMax = particleSpawner.EndScaleMax;
            entry.ParticleTopLevelParticles = particleSpawner.TopLevelParticles;
        }

        if (obj is BoneSceneObject bone)
        {
            entry.BoneName = bone.BoneName;
            entry.ExcludeFromRagdoll = bone.ExcludeFromRagdoll;
            entry.BoneEndOffset = bone.EndOffset is { } endOffset ? ToProjectVec3(endOffset) : null;
            entry.BoneConstraints = bone.Constraints.Select(SerializeBoneConstraint).ToList();
        }

        if (obj is CameraSceneObject camera)
        {
            entry.CameraFov = camera.Fov;
            entry.CameraNear = camera.Near;
            entry.CameraFar = camera.Far;
            entry.CameraActive = camera.Active;
            entry.CameraBladeCount = camera.BladeCount;
            entry.CameraBladeAngle = camera.BladeAngle;
            entry.CameraBladeStretch = camera.BladeStretch;
            entry.CameraBlendColor = ToProjectVec3(camera.BlendColor);
            entry.CameraMixColor = ToProjectVec4(camera.MixColor);
            entry.CameraColorAdjustments = ProjectColorAdjustments.FromRuntime(camera.ColorAdjustments);
            entry.CameraOrbitEnabled = camera.OrbitEnabled;
            entry.CameraOrbitDistance = camera.OrbitDistance;
            entry.CameraOrbitRotationXY = camera.OrbitRotationXY;
            entry.CameraOrbitRotationZ = camera.OrbitRotationZ;
            entry.CameraOrbitLookAtPoint = camera.OrbitLookAtPoint;
            entry.CameraColorManagementOverrideEnabled = camera.ColorManagementOverrideEnabled;
            entry.CameraColorManagementEnabled = camera.ColorManagementEnabled;
            entry.CameraColorManagementToneMapper = Math.Clamp(camera.ColorManagementToneMapper, 0, 8);
            entry.CameraColorManagementExposure = float.IsFinite(camera.ColorManagementExposure) ? Math.Clamp(camera.ColorManagementExposure, -10f, 10f) : 0f;
            entry.CameraColorManagementGamma = float.IsFinite(camera.ColorManagementGamma) ? Math.Clamp(camera.ColorManagementGamma, 0.1f, 5f) : 2.2f;
            entry.CameraColorManagementLook = Math.Clamp(camera.ColorManagementLook, 0, 9);
            entry.CameraEffects = camera.Effects
                .Select(SerializeCameraEffect)
                .ToList();
        }

        if (obj is LightSceneObject light)
        {
            entry.LightColor = ToProjectVec4(light.LightColor);
            entry.LightEnergy = light.LightEnergy;
            entry.LightRange = light.LightRange;
            entry.LightIndirectEnergy = light.LightIndirectEnergy;
            entry.LightSpecular = light.LightSpecular;
            entry.LightSize = light.LightSize;
            entry.LightFadeSize = light.LightFadeSize;
            entry.LightRealisticFalloff = light.LightRealisticFalloff;
            entry.LightShadowEnabled = light.LightShadowEnabled;
            entry.FillLightShadowEnabled = light.FillLightShadowEnabled;
            entry.LightType = (int)light.Type;
            entry.LightSpotAngle = light.LightSpotAngle;
            entry.LightSpotBlend = light.LightSpotBlend;
            entry.LightAreaWidth = light.LightAreaWidth;
            entry.LightAreaHeight = light.LightAreaHeight;
        }

        meshCount = 0;
        AppendOwnShapeKeyWeights(obj, entry.ShapeKeyWeights, ref meshCount);
        if (!includeChildren)
            return entry;

        foreach (var child in obj.Children)
        {
            if (child.IsRuntimeTransient)
            {
                AppendShapeKeyWeightsRecursive(child, entry.ShapeKeyWeights, ref meshCount);
                continue;
            }

            var childEntry = SerializeNode(child, includeChildren: true, out int childMeshCount);
            entry.Children.Add(childEntry);
            // Preserve the saved depth-first mesh indices without flattening every subtree.
            foreach (var weight in childEntry.ShapeKeyWeights)
                entry.ShapeKeyWeights.Add(new ProjectShapeKeyWeightEntry
                {
                    MeshIndex = meshCount + weight.MeshIndex,
                    Name = weight.Name,
                    Weight = weight.Weight
                });
            meshCount += childMeshCount;
        }

        return entry;
    }

    private static SceneObject RestoreNode(
        ProjectSceneObjectEntry entry,
        Viewport viewport,
        SpawnMenu spawnMenu,
        SceneObject? parent,
        vec3 parentOriginDelta = default,
        ImportedIkRestoreState? importedIkState = null)
    {
        bool completeImportedState = importedIkState == null;
        importedIkState ??= new ImportedIkRestoreState();
        vec3 originDelta = UpgradeBlockMeshOrigin(entry);
        SceneObject obj = CreateSpawnedObject(entry, spawnMenu) ?? CreateFallbackObject(entry, viewport);
        importedIkState.CaptureHierarchy(obj);

        if (parent != null)
        {
            viewport.SceneObjects.Remove(obj);
            parent.AddChild(obj);
        }

        // Apply serialized state after parent linkage so inherited bend can
        // resolve against the correct parent during SetBendAngle regeneration.
        RebaseBonePositionKeyframes(obj, entry, parentOriginDelta);
        importedIkState.RecordObjectId(obj, entry);
        ApplyEntryToObject(obj, entry, spawnMenu);

        RestoreChildren(entry, obj, viewport, spawnMenu, originDelta, importedIkState);
        if (completeImportedState)
            importedIkState.RemapReferences();

        return obj;
    }

    private static void RestoreChildren(ProjectSceneObjectEntry entry, SceneObject obj, Viewport viewport, SpawnMenu spawnMenu,
        vec3 originDelta, ImportedIkRestoreState importedIkState)
    {
        var usedChildren = new HashSet<SceneObject>();

        foreach (var childEntry in entry.Children)
        {
            SceneObject? existingChild = FindMatchingChild(obj, childEntry, usedChildren);
            if (existingChild != null)
            {
                usedChildren.Add(existingChild);
                vec3 childOriginDelta = UpgradeBlockMeshOrigin(childEntry);
                RebaseBonePositionKeyframes(existingChild, childEntry, originDelta);
                importedIkState.RecordObjectId(existingChild, childEntry);
                ApplyEntryToObject(existingChild, childEntry, spawnMenu);
                RestoreChildren(childEntry, existingChild, viewport, spawnMenu, childOriginDelta, importedIkState);
                continue;
            }

            usedChildren.Add(RestoreNode(childEntry, viewport, spawnMenu, obj, originDelta, importedIkState));
        }
        if (entry.RestoreExactChildren)
            foreach (var child in obj.Children.ToArray())
                if (!usedChildren.Contains(child) && !child.IsRuntimeTransient)
                    obj.RemoveChild(child);
    }

    private static SceneObject? FindMatchingChild(SceneObject parent, ProjectSceneObjectEntry entry, HashSet<SceneObject> usedChildren)
    {
        if (entry.SourceNodePath is { Count: > 0 })
            return parent.Children.FirstOrDefault(child => !usedChildren.Contains(child) &&
                child.SourceNodePath != null && child.SourceNodePath.SequenceEqual(entry.SourceNodePath) &&
                (string.IsNullOrEmpty(entry.SourceAssetPath) || string.Equals(
                    ProjectManager.Instance.ResolveAssetPath(child.SourceAssetPath), ResolveSourcePath(entry),
                    StringComparison.OrdinalIgnoreCase)));

        bool Eligible(SceneObject child) => !usedChildren.Contains(child) &&
            (!entry.RestoreExactChildren || child.SourceNodePath is not { Count: > 0 });
        var named = parent.Children.FirstOrDefault(child => Eligible(child) &&
            !string.IsNullOrWhiteSpace(entry.Name) && string.Equals(child.Name, entry.Name, StringComparison.Ordinal));
        if (named != null) return named;
        foreach (var child in parent.Children)
        {
            if (!Eligible(child))
                continue;

            if (!string.IsNullOrWhiteSpace(entry.ObjectType) &&
                string.Equals(child.ObjectType, entry.ObjectType, StringComparison.Ordinal) &&
                string.Equals(child.SpawnCategory, entry.SpawnCategory, StringComparison.Ordinal))
                return child;
        }

        return null;
    }

    private static SceneObject? CreateSpawnedObject(ProjectSceneObjectEntry entry, SpawnMenu spawnMenu)
    {
        if (spawnMenu.Viewport == null)
            return null;

        if (entry.SourceNodePath is { } sourceNodePath &&
            (sourceNodePath.Count > 0 || entry.SpawnCategory == "Model part"))
        {
            string sourcePath = ResolveSourcePath(entry);
            if (!File.Exists(sourcePath))
                throw new InvalidDataException($"The source asset for subpart '{entry.Name}' is missing.");

            string? textureOverride = string.IsNullOrWhiteSpace(entry.TextureOverridePath)
                ? null
                : ResolveTextureOverridePath(entry.TextureOverridePath);
            SceneObject sourceRoot = (entry.SpawnCategory == "Scenery"
                ? spawnMenu.SpawnSchematicFromPath(sourcePath, entry.ResourcePackId)
                : spawnMenu.SpawnCustomModelFromPath(sourcePath, textureOverride, registerAsset: false))
                ?? throw new InvalidDataException($"The source asset for subpart '{entry.Name}' could not be loaded.");

            if (entry.SpawnCategory == "Model part")
            {
                spawnMenu.Viewport.SceneObjects.Remove(sourceRoot);
                var part = SpawnMenu.ExtractModelPart(sourceRoot, sourceNodePath);
                spawnMenu.Viewport.SceneObjects.Add(part);
                return part;
            }

            SceneObject selectedRoot = sourceRoot;
            foreach (int childIndex in sourceNodePath)
            {
                if ((uint)childIndex >= (uint)selectedRoot.Children.Count)
                {
                    spawnMenu.Viewport.SceneObjects.Remove(sourceRoot);
                    throw new InvalidDataException($"The source node path for subpart '{entry.Name}' is invalid.");
                }
                selectedRoot = selectedRoot.Children[childIndex];
            }

            // Detach without deleting: MiBone nodes still need their original ModelOwner for bend regeneration.
            selectedRoot.Parent?.RemoveChild(selectedRoot);
            spawnMenu.Viewport.SceneObjects.Remove(sourceRoot);
            spawnMenu.Viewport.SceneObjects.Add(selectedRoot);
            return selectedRoot;
        }

        if (entry.SpawnCategory == "Items")
        {
            string tileKey = string.IsNullOrWhiteSpace(entry.ItemTileKey)
                ? (ExtractItemTileKey(entry.ObjectType) ?? "")
                : entry.ItemTileKey;
            if (string.IsNullOrWhiteSpace(tileKey)) return null;

            ItemAtlasSource atlasSource = entry.TextureType == "block"
                ? ItemAtlasSource.BlockAtlas
                : ItemAtlasSource.ItemAtlas;

            if (entry.TextureType != "block")
                spawnMenu.EnsureTemporaryItemSheetTile(entry, tileKey);

            return spawnMenu.SpawnItemObject(tileKey, atlasSource, entry.ItemIs3D);
        }

        if (entry.SpawnCategory == "Blocks")
        {
            var variants = BlockRegistry.GetVariants(entry.ObjectType, entry.ResourcePackId);
            var variant = variants.FirstOrDefault(v => v.VariantKey == entry.BlockVariant)
                          ?? variants.FirstOrDefault();
            if (variant == null) return null;
            return spawnMenu.SpawnBlockObject(entry.ObjectType, variant, entry.ResourcePackId,
                                              entry.TileX, entry.TileY, entry.TileZ);
        }

        if (entry.SpawnCategory == "Camera")
            return spawnMenu.SpawnCameraObject(entry.Name);

        if (entry.SpawnCategory == "Light")
            return spawnMenu.SpawnLightObject(entry.Name);

        if (entry.ObjectType == "Path")
            return spawnMenu.SpawnPathObject(entry.Name, addDefaultPoints: false);

        if (entry.ObjectType == "Path Point")
            return spawnMenu.SpawnPathPointObject(entry.Name);

        if (entry.SpawnCategory == "Primitives")
            return spawnMenu.SpawnPrimitiveObject(entry.ObjectType, entry.Name, 0, "", entry.PrimitivePlaneOrientation,
                entry.PrimitiveCubeMapped, entry.PrimitiveSphereSmooth, entry.PrimitiveSphereSegments, entry.PrimitiveSphereRings,
                entry.PrimitiveRadialSegments, entry.PrimitiveRadialSmooth, entry.PrimitiveRadialClosed, entry.PrimitiveRadialMapped,
                entry.PrimitiveIcosphereSubdivision, entry.PrimitiveIcosphereMorph,
                entry.PrimitiveTorusMajorRadius, entry.PrimitiveTorusMinorRadius);

        if (entry.SpawnCategory == "Particle Spawners")
            return spawnMenu.SpawnParticleSpawnerObject(entry.Name, entry.ParticleLibraryEntryId, entry.ParticleLibraryDisplayName);

        if (entry.ObjectType == "Fluid Simulation")
            return spawnMenu.SpawnFluidObject(entry.Name, entry.Fluid?.ToRuntime() ?? new());
        if (entry.SpawnCategory == "Effects")
            return spawnMenu.SpawnProceduralEffectObject(entry.Name, entry.ProceduralEffect ?? new());

        if (entry.SpawnCategory == "Scenery")
        {
            string resolved = ResolveSourcePath(entry);
            if (entry.BuildCells is { } cells)
                return spawnMenu.SpawnBuildStructure(resolved, entry.ResourcePackId, cells);
            if (entry.SceneryCutout is { } cutout)
                return spawnMenu.SpawnSchematicCutout(resolved, entry.ResourcePackId, cutout);
            if (File.Exists(resolved))
                return spawnMenu.SpawnSchematicFromPath(resolved, entry.ResourcePackId,
                    Math.Clamp(entry.TileX, 1, SceneObject.MaxTilesPerAxis),
                    Math.Clamp(entry.TileY, 1, SceneObject.MaxTilesPerAxis),
                    Math.Clamp(entry.TileZ, 1, SceneObject.MaxTilesPerAxis), entry.SceneryRandomize);
            return null;
        }

        string resolvedPath = ResolveSourcePath(entry);
        if (File.Exists(resolvedPath))
        {
            string? textureOverride = string.IsNullOrWhiteSpace(entry.TextureOverridePath)
                ? null
                : ResolveTextureOverridePath(entry.TextureOverridePath);
            return spawnMenu.SpawnCustomModelFromPath(resolvedPath, textureOverride, registerAsset: false);
        }

        return null;
    }

    /// <summary>
    /// Resolves <see cref="ProjectSceneObjectEntry.SourceAssetPath"/> through the
    /// project's asset list so that assets copied into the project folder can be
    /// found regardless of whether the path is stored as absolute (legacy saves)
    /// or project-relative (current saves).
    /// </summary>
    private static string ResolveSourcePath(ProjectSceneObjectEntry entry)
    {
        if (string.IsNullOrWhiteSpace(entry.SourceAssetPath))
            return entry.SourceAssetPath;

        var pm = ProjectManager.Instance;

        string resolved = pm.ResolveAssetPath(entry.SourceAssetPath);
        if (File.Exists(resolved))
            return resolved;

        if (entry.SourceAssetPath.StartsWith(DataAssetRemapper.ReferencePrefix, StringComparison.OrdinalIgnoreCase))
            return resolved;

        if (!pm.HasProject)
            return resolved;

        // Only an unambiguous existing project asset can repair a missing source.
        string fileName = Path.GetFileName(entry.SourceAssetPath.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(fileName))
            return resolved;

        var matches = pm.GetProjectAssets()
            .Where(a => string.Equals(a.DisplayName, fileName, StringComparison.OrdinalIgnoreCase))
            .Select(a => pm.ResolveAssetPath(pm.GetAssetFullPath(a)))
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(2)
            .ToList();

        return matches.Count == 1 ? matches[0] : resolved;
    }

    /// <summary>
    /// Resolves a texture-override path that may be absolute (legacy) or
    /// project-relative (current saves) back to an absolute path.
    /// </summary>
    private static string ResolveTextureOverridePath(string path)
    {
        return ProjectManager.Instance.ResolveAssetPath(path);
    }

    private static SceneObject CreateFallbackObject(ProjectSceneObjectEntry entry, Viewport viewport)
    {
        SceneObject obj = entry.ObjectType == "Path" ? new PathSceneObject()
            : entry.ObjectType == "Path Point" ? new PathPointSceneObject()
            : entry.ObjectType == "Fluid Simulation" ? new FluidSceneObject()
            : entry.SpawnCategory == "Effects"
            ? new ProceduralEffectSceneObject()
            : entry.BoneName != null || entry.BoneConstraints != null
            ? new BoneSceneObject()
            : new SceneObject();
        obj.Name = entry.Name;
        obj.ObjectType = string.IsNullOrWhiteSpace(entry.ObjectType) ? "Object" : entry.ObjectType;
        obj.SpawnCategory = entry.SpawnCategory;

        obj.AssignObjectId();
        viewport.SceneObjects.Add(obj);
        return obj;
    }

    private static void ApplyEntryToObject(SceneObject obj, ProjectSceneObjectEntry entry, SpawnMenu? spawnMenu)
    {
        if (spawnMenu?.Gl != null && (obj.BuildCells != null || entry.BuildCells != null) &&
            (obj.BuildCells == null || entry.BuildCells == null || !obj.BuildCells.SequenceEqual(entry.BuildCells)))
            spawnMenu.RebuildBuildStructure(obj, ResolveSourcePath(entry), entry.ResourcePackId, entry.BuildCells);
        if (obj.SceneryCutout != null && entry.SceneryCutout is { } region && obj.SceneryCutout != region &&
            spawnMenu?.Gl != null)
            spawnMenu.RebuildTerrainCutout(obj, ResolveSourcePath(entry), entry.ResourcePackId, region);
        string resourcePackStack = MinecraftDataLoader.NormalizeResourcePackStack(entry.ResourcePackId);
        bool resourcePackChanged = !string.Equals(
            MinecraftDataLoader.NormalizeResourcePackStack(obj.ResourcePackId), resourcePackStack, StringComparison.Ordinal);

        // Keep scene UUIDs stable across project reloads. Pick-colour IDs remain
        // the fresh values assigned by the spawn pipeline and are independent.
        if (!string.IsNullOrWhiteSpace(entry.ObjectId))
            obj.ObjectId = entry.ObjectId;

        obj.LibrarySourceId = string.IsNullOrWhiteSpace(entry.LibrarySourceId)
            ? entry.LibraryEntryId
            : entry.LibrarySourceId;
        obj.Name = entry.Name;
        obj.ObjectType = entry.ObjectType;
        obj.SpawnCategory = entry.SpawnCategory;
        obj.BlockVariant = entry.BlockVariant;
        obj.HasBannerPattern = entry.HasBannerPattern || entry.BannerPatternLayers is { Count: > 0 };
        obj.BannerBaseColor = BannerPatternSystem.NormalizeColor(entry.BannerBaseColor);
        obj.BannerPatternLayers = entry.BannerPatternLayers?.Select(layer => layer.Clone()).ToList() ?? [];
        obj.TextureType = entry.TextureType;
        obj.ResourcePackId = resourcePackStack;
        obj.NormalResourcePackId = entry.NormalResourcePackId ?? "";
        obj.EmissionResourcePackId = entry.EmissionResourcePackId ?? "";
        // Old saves omit construction identity on internal parts; retain it from the freshly loaded source.
        if (!string.IsNullOrEmpty(entry.SourceAssetPath) || obj.SourceNodePath is not { Count: > 0 })
            obj.SourceAssetPath = ResolveSourcePath(entry);
        obj.SourceNodePath = entry.SourceNodePath?.ToList() ?? obj.SourceNodePath;
        obj.RestoreExactChildren = entry.RestoreExactChildren;
        if (!string.IsNullOrEmpty(entry.TextureOverridePath) || obj.SourceNodePath is not { Count: > 0 })
            obj.TextureOverridePath = ResolveTextureOverridePath(entry.TextureOverridePath);
        // Assign empty paths too so history can remove previously authored maps.
        obj.NormalTexturePath = ProjectManager.Instance.ResolveAssetPath(entry.NormalTexturePath ?? "");
        obj.EmissionTexturePath = ProjectManager.Instance.ResolveAssetPath(entry.EmissionTexturePath ?? "");
        obj.SurfaceTexturePath = ProjectManager.Instance.ResolveAssetPath(entry.SurfaceTexturePath ?? "");
        obj.OcclusionTexturePath = entry.OcclusionTexturePath == null ? null : ProjectManager.Instance.ResolveAssetPath(entry.OcclusionTexturePath);
        obj.RoughnessTexturePath = entry.RoughnessTexturePath == null ? null : ProjectManager.Instance.ResolveAssetPath(entry.RoughnessTexturePath);
        obj.MetallicTexturePath = entry.MetallicTexturePath == null ? null : ProjectManager.Instance.ResolveAssetPath(entry.MetallicTexturePath);
        obj.HeightTexturePath = entry.HeightTexturePath == null ? null : ProjectManager.Instance.ResolveAssetPath(entry.HeightTexturePath);
        obj.CameraTextureObjectId = entry.CameraTextureObjectId ?? "";

        // Restore albedo texture path (actual texture loading happens after scene is loaded).
        // AlbedoTexturePath is intentionally kept project-relative because the loading code
        // does Path.Combine(ProjectFolder, obj.AlbedoTexturePath).
        if (!string.IsNullOrEmpty(entry.AlbedoTexturePath))
        {
            obj.AlbedoTexturePath = entry.AlbedoTexturePath;
        }

        obj.SetLocalPosition(ToVec3(entry.Position));
        if (obj is MiBoneSceneObject rotationBone && entry.BoneOffsetRotation is { } offsetRotation)
            rotationBone.OffsetRotation = ToVec3(offsetRotation);
        else
            obj.SetLocalRotation(ToVec3(entry.Rotation));
        obj.SetLocalScale(ToVec3(entry.Scale));
        obj.WiggleRig = entry.WiggleRig ?? new();
        obj.WiggleCollider = entry.WiggleCollider ?? new();
        obj.WiggleCollider.Validate();
        obj.Modifiers = entry.Modifiers?.Select(modifier => modifier.Validated()).ToList() ?? [];
        if (obj.Modifiers.Any(modifier => modifier.Type == SceneModifierType.Cloth))
            Viewport.PreserveClothPixelGeometry(obj);
        foreach (var modifier in obj.Modifiers)
        {
            modifier.ClothBake?.Validate();
            modifier.RigidBodyBake?.Validate();
            if (modifier.RagdollBakes is { } ragdoll)
            {
                if (ragdoll.Count == 0 || ragdoll.Count > RigidBodySimulation.MaxBodies || ragdoll.Values.Any(b => b == null))
                    throw new InvalidDataException("Invalid saved ragdoll bake.");
                foreach (var bake in ragdoll.Values) bake.Validate();
                if (ragdoll.Values.Sum(b => (long)b.Frames.Length * (b.BendFrames == null ? 16 : 19) * sizeof(float)) > RigidBodyBake.MaxBytes)
                    throw new InvalidDataException("Saved ragdoll bake exceeds the supported size.");
            }
        }
        if (entry.CopyConstraints != null)
        {
            obj.CopyConstraints.Clear();
            foreach (var constraint in entry.CopyConstraints)
                if (constraint != null)
                    obj.CopyConstraints.Add(DeserializeCopyConstraint(constraint));
        }
        if (obj is BoneSceneObject bone)
        {
            bone.Wiggle = entry.Wiggle ?? new();
            bone.Wiggle.Validate();
            entry.WiggleBake?.Validate();
            bone.WiggleBake = entry.WiggleBake;
            bone.ExcludeFromRagdoll = entry.ExcludeFromRagdoll;
            bone.SetEvaluatedWiggleWorld(null);
            if (entry.BoneName != null)
                bone.BoneName = entry.BoneName;
            if (entry.BoneConstraints != null)
            {
                bone.EndOffset = entry.BoneEndOffset != null ? ToVec3(entry.BoneEndOffset) : null;
                bone.Constraints.Clear();
                foreach (var constraint in entry.BoneConstraints)
                    bone.Constraints.Add(DeserializeBoneConstraint(constraint));
            }
        }
        if (obj is MiBoneSceneObject bendBone)
        {
            if (entry.InheritBend.HasValue && bendBone.BendParameters is { } bend)
            {
                bend.InheritBend = entry.InheritBend.Value;
                bendBone.SetBendParameters(bend, entry.LockBend ?? bendBone.LockBend);
                if (entry.BendAngle == null)
                    bendBone.SetBendAngle(bend.Angle);
            }
            if (entry.BendAngle != null)
                bendBone.SetBendAngle(ToVec3(entry.BendAngle));
        }

        obj.PivotOffset = ToVec3(entry.PivotOffset);
        obj.InheritPosition = entry.InheritPosition;
        obj.InheritRotation = entry.InheritRotation;
        obj.InheritScale = entry.InheritScale;
        obj.UsePropertyInheritance = entry.UsePropertyInheritance;
        obj.InheritAlpha = entry.InheritAlpha;
        obj.InheritColor = entry.InheritColor;
        obj.InheritTexture = entry.InheritTexture;
        obj.InheritSurface = entry.InheritSurface;
        obj.InheritSubsurface = entry.InheritSubsurface;
        obj.InheritGlowColor = entry.InheritGlowColor;
        obj.InheritSelect = entry.InheritSelect;
        obj.InheritModifiers = entry.InheritModifiers;
        obj.CombineChildren = entry.CombineChildren;
        obj.InheritPose = entry.InheritPose;
        obj.ScaleResize = entry.ScaleResize;
        if (entry.LockBend.HasValue)
        {
            if (obj is MiBoneSceneObject lockBone)
                lockBone.SetLockBend(entry.LockBend.Value);
            else
                obj.LockBend = entry.LockBend.Value;
        }
        obj.LockToBentHalf = entry.LockToBentHalf ?? (entry.LockBend ?? 1f) > 0f;
        obj.TagColor = entry.TagColor;
        obj.PivotOffsetInheritsModelOrigin = entry.PivotOffsetInheritsModelOrigin;
        obj.InheritPivotOffset = entry.InheritPivotOffset;
        obj.InheritVisibility = entry.InheritVisibility;
        obj.ObjectVisible = entry.ObjectVisible;
        obj.IsHidden = entry.IsHidden;
        obj.CastShadow = entry.CastShadow;
        obj.IgnoreDepth = entry.IgnoreDepth;
        obj.InvertFaces = entry.InvertFaces;
        obj.BlurTexture = entry.BlurTexture;
        obj.TextureMipmaps = entry.TextureMipmaps;
        obj.IncludeInAmbientOcclusion = entry.IncludeInAmbientOcclusion;
        obj.IncludeInFog = entry.IncludeInFog;
        obj.AffectedByWind = entry.AffectedByWind;
        obj.TerrainAffectedByWind = entry.TerrainAffectedByWind;
        obj.WaterAffectedByWind = entry.WaterAffectedByWind;
        obj.RenderInHighQuality = entry.RenderInHighQuality;
        obj.RenderInLowQuality = entry.RenderInLowQuality;
        obj.RenderDepthOffset = entry.RenderDepthOffset;
        obj.IsSelectable = entry.IsSelectable;
        obj.IsLocked = entry.IsLocked;
        obj.HideInSceneTree = entry.HideInSceneTree;

        obj.TileX = entry.TileX;
        obj.TileY = entry.TileY;
        obj.TileZ = entry.TileZ;
        obj.SceneryRandomize = entry.SceneryRandomize;
        obj.SceneryCutout = entry.SceneryCutout;
        obj.BuildCells = entry.BuildCells;
        obj.DebrisSpawnerId = entry.DebrisSpawnerId;
        obj.ItemTileKey = entry.ItemTileKey;
        obj.ItemBounce = entry.ItemBounce;
        obj.ItemSpin = entry.ItemSpin;
        obj.ItemFaceCamera = entry.ItemFaceCamera;
        foreach (var itemMesh in obj.Visuals.OfType<ExtrudedItemMesh>())
            itemMesh.Set3D(entry.ItemIs3D);
        obj.TemporaryItemSheetPath = entry.TemporaryItemSheetPath;
        obj.TemporaryItemSheetCacheKey = entry.TemporaryItemSheetCacheKey;
        obj.TemporaryItemSheetColumns = entry.TemporaryItemSheetColumns;
        obj.TemporaryItemSheetRows = entry.TemporaryItemSheetRows;
        obj.TemporaryItemSheetColumnIndex = entry.TemporaryItemSheetColumnIndex;
        obj.TemporaryItemSheetRowIndex = entry.TemporaryItemSheetRowIndex;

        if (obj is ProceduralEffectSceneObject procedural)
            procedural.Settings = entry.ProceduralEffect ?? new();
        if (obj is FluidSceneObject fluid)
        {
            fluid.Settings = entry.Fluid?.ToRuntime() ?? new();
            fluid.Bake = entry.FluidBake?.ToRuntime();
        }
        if (obj is PathSceneObject path)
            path.Settings = entry.Path ?? new();
        if (obj is PathPointSceneObject point)
        {
            point.PathPointAngle = entry.PathPointAngle;
            point.PathPointScale = entry.PathPointScale;
        }
        if (obj.FollowPathModifier == null)
        {
            obj.PathFollowObjectId = entry.PathFollowObjectId ?? "";
            obj.PathFollowOffset = entry.PathFollowOffset;
            if (obj.FollowPathModifier == null && entry.Keyframes.ContainsKey("path_follow.target"))
                obj.Modifiers.Insert(0, new SceneModifier { Type = SceneModifierType.FollowPath });
        }
        obj.SetEvaluatedPathFrame(null);

        if (obj is ParticleSpawnerSceneObject particleSpawner)
        {
            particleSpawner.SetPreset(entry.ParticlePreset);
            particleSpawner.Seed = entry.ParticleSeed;
            particleSpawner.Freeze = entry.ParticleFreeze;
            particleSpawner.AttractorObjectId = entry.ParticleAttractorObjectId;
            particleSpawner.SpawnRegionPathObjectId = entry.ParticleSpawnRegionPathObjectId ?? "";
            particleSpawner.AttractorForce = entry.ParticleAttractorForce;
            particleSpawner.ParticleLibraryEntryId = entry.ParticleLibraryEntryId ?? "";
            particleSpawner.ParticleLibraryDisplayName = entry.ParticleLibraryDisplayName ?? "";
            particleSpawner.Emitting = entry.ParticleEmitting;
            particleSpawner.OneShot = entry.ParticleOneShot;
            particleSpawner.Amount = entry.ParticleAmount;
            particleSpawner.SpawnRate = entry.ParticleSpawnRate;
            particleSpawner.LifetimeMin = entry.ParticleLifetimeMin;
            particleSpawner.LifetimeMax = entry.ParticleLifetimeMax;
            particleSpawner.SimulationSpeed = entry.ParticleSimulationSpeed;
            particleSpawner.LinearDamping = entry.ParticleLinearDamping;
            particleSpawner.AngularDamping = entry.ParticleAngularDamping;
            particleSpawner.EmissionShape = Enum.IsDefined(typeof(ParticleEmissionShape), entry.ParticleEmissionShape)
                ? (ParticleEmissionShape)entry.ParticleEmissionShape
                : ParticleEmissionShape.Box;
            particleSpawner.UseDirectionalEmission = entry.ParticleUseDirectionalEmission;
            particleSpawner.Direction = ToVec3(entry.ParticleDirection);
            particleSpawner.SpreadDegrees = entry.ParticleSpreadDegrees;
            particleSpawner.InitialSpeedMin = entry.ParticleInitialSpeedMin;
            particleSpawner.InitialSpeedMax = entry.ParticleInitialSpeedMax;
            particleSpawner.SpawnBoxExtents = ToVec3(entry.ParticleSpawnBoxExtents);
            particleSpawner.InitialVelocityMin = ToVec3(entry.ParticleInitialVelocityMin);
            particleSpawner.InitialVelocityMax = ToVec3(entry.ParticleInitialVelocityMax);
            particleSpawner.Gravity = ToVec3(entry.ParticleGravity);
            particleSpawner.InitialRotationMinDegrees = ToVec3(entry.ParticleInitialRotationMinDegrees);
            particleSpawner.InitialRotationMaxDegrees = ToVec3(entry.ParticleInitialRotationMaxDegrees);
            particleSpawner.AngularVelocityMinDegrees = ToVec3(entry.ParticleAngularVelocityMinDegrees);
            particleSpawner.AngularVelocityMaxDegrees = ToVec3(entry.ParticleAngularVelocityMaxDegrees);
            particleSpawner.StartScaleMin = entry.ParticleStartScaleMin;
            particleSpawner.StartScaleMax = entry.ParticleStartScaleMax;
            particleSpawner.EndScaleMin = entry.ParticleEndScaleMin;
            particleSpawner.EndScaleMax = entry.ParticleEndScaleMax;
            particleSpawner.TopLevelParticles = entry.ParticleTopLevelParticles;
            particleSpawner.ResetRuntime();
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Plane")
        {
            obj.PrimitivePlaneSubdivisions = Math.Clamp(entry.PrimitivePlaneSubdivisions, 1, 256);
            var planeMesh = obj.Visuals.OfType<PlaneMesh>().FirstOrDefault();
            if (planeMesh != null)
            {
                planeMesh.SetOrientation(entry.PrimitivePlaneOrientation);
                planeMesh.SetSubdivisions(obj.PrimitivePlaneSubdivisions);
            }
            obj.PrimitivePlaneFaceCamera = entry.PrimitivePlaneFaceCamera;
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Cube")
        {
            obj.PrimitiveCubeMapped = entry.PrimitiveCubeMapped;
            var cubeMesh = obj.Visuals.OfType<CubeMesh>().FirstOrDefault();
            if (cubeMesh != null)
                cubeMesh.SetMapped(entry.PrimitiveCubeMapped);
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Sphere")
        {
            obj.PrimitiveSphereSmooth = entry.PrimitiveSphereSmooth;
            obj.PrimitiveSphereSegments = Math.Clamp(entry.PrimitiveSphereSegments, 3, 256);
            obj.PrimitiveSphereRings = Math.Clamp(entry.PrimitiveSphereRings, 2, 254);
            obj.Visuals.OfType<SphereMesh>().FirstOrDefault()?.SetGeometry(
                obj.PrimitiveSphereSegments, obj.PrimitiveSphereRings, obj.PrimitiveSphereSmooth);
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType is "Cone" or "Cylinder")
        {
            obj.PrimitiveRadialSegments = Math.Clamp(entry.PrimitiveRadialSegments, 3, 256);
            obj.PrimitiveRadialSmooth = entry.PrimitiveRadialSmooth;
            obj.PrimitiveRadialClosed = entry.PrimitiveRadialClosed;
            obj.PrimitiveRadialMapped = entry.PrimitiveRadialMapped;
            foreach (var mesh in obj.Visuals)
            {
                if (mesh is RadialMesh radial)
                {
                    radial.SetGeometry(obj.PrimitiveRadialSegments, obj.PrimitiveRadialSmooth, obj.PrimitiveRadialClosed);
                    radial.SetMapped(obj.PrimitiveRadialMapped);
                }
            }

        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Icosphere")
        {
            obj.PrimitiveIcosphereSubdivision = Math.Clamp(entry.PrimitiveIcosphereSubdivision, 0, 5);
            obj.PrimitiveIcosphereMorph = Math.Clamp(entry.PrimitiveIcosphereMorph, -2f, 5f);
            obj.Visuals.OfType<IcosphereMesh>().FirstOrDefault()?.SetGeometry(
                obj.PrimitiveIcosphereSubdivision, obj.PrimitiveSphereSmooth, obj.PrimitiveIcosphereMorph);
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Torus")
        {
            obj.PrimitiveTorusMajorRadius = Math.Clamp(entry.PrimitiveTorusMajorRadius, 0f, 5f);
            obj.PrimitiveTorusMinorRadius = Math.Clamp(entry.PrimitiveTorusMinorRadius, 0f, 5f);
            obj.Visuals.OfType<TorusMesh>().FirstOrDefault()?.SetGeometry(
                obj.PrimitiveRadialSegments, obj.PrimitiveRadialSmooth,
                obj.PrimitiveTorusMajorRadius, obj.PrimitiveTorusMinorRadius);
        }

        if (obj.SpawnCategory == "Primitives" && obj.ObjectType == "Text Mesh")
        {
            obj.TextMeshFontPath = entry.TextMeshFontPath;
            obj.TextMeshBaseString = entry.TextMeshBaseString;
            obj.TextMeshStringOverride = entry.TextMeshStringOverride;
            obj.TextMeshExtruded = entry.TextMeshExtruded;
            obj.TextMeshExtrusionDepth = Math.Clamp(entry.TextMeshExtrusionDepth, 0.001f, 10f);
            obj.TextMeshFaceCamera = entry.TextMeshFaceCamera;
            obj.TextMeshHorizontalAlignment = Math.Clamp(entry.TextMeshHorizontalAlignment, 0, 2);
            obj.TextMeshVerticalAlignment = Math.Clamp(entry.TextMeshVerticalAlignment, 0, 2);
            obj.TextMeshAntialiasing = entry.TextMeshAntialiasing;
            obj.TextMeshFontSize = Math.Clamp(entry.TextMeshFontSize, 1f, 512f);
            obj.TextMeshOutlineEnabled = entry.TextMeshOutlineEnabled;
            obj.TextMeshOutlineColor = ToVec4(entry.TextMeshOutlineColor);
            obj.TextMeshOutlineThickness = Math.Clamp(entry.TextMeshOutlineThickness, 0f, 64f);
            TextMeshFactory.Rebuild(obj);
        }

        if (entry.HasMaterialOverrides)
        {
            obj.SetExplicitMaterialSettings();
            var material = obj.MaterialSettings;
            material.AlbedoColor = ToVec4(entry.AlbedoColor);
            material.BlendColor = ToVec4(entry.BlendColor);
            material.MixColor = ToVec4(entry.MixColor);
            material.ColorAdjustments = entry.ColorAdjustments.ToRuntime();
            material.CustomShader = entry.CustomShader;
            if (material.CustomShader is { Enabled: true, ValidationError: { } graphError })
                Console.Error.WriteLine($"[Shader Graph] {obj.Name}: {graphError} Using the standard material.");
            material.Metallic = entry.Metallic;
            material.Roughness = entry.Roughness;
            material.PbrEnabled = entry.PbrEnabled;
            material.Reflection = float.IsFinite(entry.Reflection) ? Math.Clamp(entry.Reflection, 0f, 1f) : 0f;
            material.Ior = float.IsFinite(entry.Ior) ? Math.Clamp(entry.Ior, 1f, 4f) : 1.45f;
            material.Transmission = float.IsFinite(entry.Transmission) ? Math.Clamp(entry.Transmission, 0f, 1f) : 0f;
            material.Specular = float.IsFinite(entry.Specular) ? Math.Clamp(entry.Specular, 0f, 1f) : 0.5f;
            material.RefractionDepth = float.IsFinite(entry.RefractionDepth) ? Math.Clamp(entry.RefractionDepth, 0f, 16f) : 0.2f;
            material.NormalStrength = Math.Clamp(entry.NormalStrength, 0f, 2f);
            material.OcclusionStrength = Math.Clamp(entry.OcclusionStrength, 0f, 1f);
            material.HeightScale = Math.Clamp(entry.HeightScale, 0f, 0.1f);
            material.NormalEnabled = entry.NormalEnabled;
            material.Transparency = entry.Transparency;
            material.AlphaMode = Enum.IsDefined(typeof(MaterialAlphaMode), entry.AlphaMode)
                ? entry.AlphaMode : MaterialAlphaMode.Blend;
            material.AlphaClipThreshold = Math.Clamp(entry.AlphaClipThreshold, 0f, 1f);
            material.BlendMode = Enum.IsDefined(typeof(MaterialBlendMode), entry.BlendMode)
                ? entry.BlendMode : MaterialBlendMode.Normal;
            material.DoubleSided = entry.DoubleSided;
            material.TextureOffset = new vec2(entry.TextureOffsetH, entry.TextureOffsetV);
            material.TextureRepeat = new vec2(Math.Max(0.0001f, entry.TextureRepeatH), Math.Max(0.0001f, entry.TextureRepeatV));
            material.TextureMirror = new bvec2(entry.TextureMirrorH, entry.TextureMirrorV);
            material.EmissionEnabled = entry.EmissionEnabled;
            material.EmissionColor = ToVec4(entry.EmissionColor);
            material.EmissionEnergy = entry.EmissionEnergy;
            material.Subsurface = entry.Subsurface;
            material.SubsurfaceRadius = new vec3(
                Math.Max(0f, entry.SubsurfaceRadiusR),
                Math.Max(0f, entry.SubsurfaceRadiusG),
                Math.Max(0f, entry.SubsurfaceRadiusB));
            material.SubsurfaceColor = ToVec4(entry.SubsurfaceColor);
            material.SubsurfaceHighlight = Math.Clamp(entry.SubsurfaceHighlight, -0.95f, 0.95f);
            material.SubsurfaceHighlightStrength = Math.Max(0f, entry.SubsurfaceHighlightStrength);
            material.EmissionIndirectOnly = entry.EmissionIndirectOnly;
            material.AutoEmission = entry.AutoEmission;
            material.AutoEmissionColor = ToVec4(entry.AutoEmissionColor);
            material.AutoEmissionEnergy = float.IsFinite(entry.AutoEmissionEnergy)
                ? Math.Clamp(entry.AutoEmissionEnergy, 0f, 10f) : 1f;
            material.GlintMode = Enum.IsDefined(typeof(MaterialGlintMode), entry.GlintMode)
                ? entry.GlintMode : MaterialGlintMode.None;
            material.GlintScale = float.IsFinite(entry.GlintScale) ? Math.Clamp(entry.GlintScale, 0.001f, 1000f) : 1f;
            material.GlintSpeed = float.IsFinite(entry.GlintSpeed) ? entry.GlintSpeed : 1f;
            material.GlintStrength = float.IsFinite(entry.GlintStrength) ? Math.Max(0f, entry.GlintStrength) : 1f;
            material.GlintTexturePath = ProjectManager.Instance.ResolveAssetPath(entry.GlintTexturePath ?? "");
            obj.MaterialSettings = material;
            obj.SetExplicitMaterialSettings();
            obj.PropagateMaterialSettingsToChildren();
        }
        else
        {
            // Fresh imports have local channel defaults; an older saved object
            // without overrides must resume legacy sharing instead of keeping them.
            obj.RestoreInheritedMaterialSettings();
        }

        // History applies authored state in place. Only a changed stack needs new
        // Minecraft meshes; the existing replacement path leaves children and transforms intact.
        if (resourcePackChanged)
            spawnMenu?.ApplyResourcePackToSpawnedObject(obj, resourcePackStack);

        var keyframes = DeserializeKeyframes(entry.Keyframes);
        foreach (var pair in obj.Keyframes)
            if (((obj is BoneSceneObject && entry.BoneConstraints == null &&
                    pair.Key.StartsWith("constraint.", StringComparison.Ordinal)) ||
                 (entry.CopyConstraints == null && pair.Key.StartsWith("copy_constraint.", StringComparison.Ordinal))) &&
                entry.Keyframes?.ContainsKey(pair.Key) != true)
                keyframes[pair.Key] = pair.Value;
        obj.Keyframes = keyframes;
        ApplyShapeKeyWeights(obj, entry.ShapeKeyWeights);

        if (obj is CameraSceneObject camera)
        {
            camera.Fov = entry.CameraFov;
            camera.Near = entry.CameraNear;
            camera.Far = entry.CameraFar;
            camera.BladeCount = Math.Clamp(entry.CameraBladeCount, 0, 16);
            camera.BladeAngle = entry.CameraBladeAngle;
            camera.BladeStretch = Math.Clamp(entry.CameraBladeStretch, -100f, 100f);
            camera.BlendColor = ToVec3(entry.CameraBlendColor);
            camera.MixColor = ToVec4(entry.CameraMixColor);
            camera.ColorAdjustments = entry.CameraColorAdjustments.ToRuntime();
            camera.OrbitEnabled = entry.CameraOrbitEnabled;
            camera.OrbitDistance = entry.CameraOrbitDistance;
            camera.OrbitRotationXY = entry.CameraOrbitRotationXY;
            camera.OrbitRotationZ = entry.CameraOrbitRotationZ;
            camera.OrbitLookAtPoint = entry.CameraOrbitLookAtPoint;
            camera.UpdateVisualPosition();
            camera.ColorManagementOverrideEnabled = entry.CameraColorManagementOverrideEnabled;
            camera.ColorManagementEnabled = entry.CameraColorManagementEnabled;
            camera.ColorManagementToneMapper = Math.Clamp(entry.CameraColorManagementToneMapper, 0, 8);
            camera.ColorManagementExposure = float.IsFinite(entry.CameraColorManagementExposure) ? Math.Clamp(entry.CameraColorManagementExposure, -10f, 10f) : 0f;
            camera.ColorManagementGamma = float.IsFinite(entry.CameraColorManagementGamma) ? Math.Clamp(entry.CameraColorManagementGamma, 0.1f, 5f) : 2.2f;
            camera.ColorManagementLook = Math.Clamp(entry.CameraColorManagementLook, 0, 9);
            camera.Effects.Clear();
            if (entry.CameraEffects != null)
            {
                foreach (var effect in entry.CameraEffects)
                {
                    camera.Effects.Add(DeserializeCameraEffect(effect));
                }
            }
            // CameraActive is applied after the whole scene is loaded so that
            // SetActiveExclusive can also clear other cameras' Active flags.
            camera.SyncCameraToTransform();
        }

        if (obj is LightSceneObject light)
        {
            light.LightColor = ToVec4(entry.LightColor);
            light.LightEnergy = entry.LightEnergy;
            light.LightRange = entry.LightRange;
            light.LightIndirectEnergy = entry.LightIndirectEnergy;
            light.LightSpecular = entry.LightSpecular;
            light.LightSize = entry.LightSize;
            light.LightFadeSize = entry.LightFadeSize;
            light.LightRealisticFalloff = entry.LightRealisticFalloff;
            light.LightShadowEnabled = entry.LightShadowEnabled;
            light.FillLightShadowEnabled = entry.FillLightShadowEnabled;
            light.Type = (LightType)entry.LightType;
            light.LightSpotAngle = entry.LightSpotAngle;
            light.LightSpotBlend = entry.LightSpotBlend;
            light.LightAreaWidth = float.IsFinite(entry.LightAreaWidth) ? Math.Clamp(entry.LightAreaWidth, 0f, 10000f) : 1f;
            light.LightAreaHeight = float.IsFinite(entry.LightAreaHeight) ? Math.Clamp(entry.LightAreaHeight, 0f, 10000f) : 1f;
        }

        if (obj.HasBannerPattern)
            BannerPatternSystem.ApplyToScene(obj, obj.BannerBaseColor, obj.BannerPatternLayers);
    }

    private static void ClearScene(Viewport viewport)
    {
        foreach (var spawner in Viewport.EnumerateClothObjects(viewport.SceneObjects).OfType<ParticleSpawnerSceneObject>().ToArray())
            spawner.ResetRuntime();
        foreach (var mesh in viewport.SceneObjects.ToList().SelectMany(obj => obj.GetMeshInstancesRecursively()))
        {
            mesh.Dispose();
        }

        viewport.SceneObjects.Clear();
    }

    private static string? ExtractItemTileKey(SceneObject obj)
    {
        return !string.IsNullOrWhiteSpace(obj.ObjectType) ? ExtractItemTileKey(obj.ObjectType) : null;
    }

    private static string? ExtractItemTileKey(string objectType)
    {
        int open = objectType.IndexOf('[');
        int close = objectType.LastIndexOf(']');
        if (open < 0 || close <= open) return null;
        return objectType[(open + 1)..close];
    }

    private static ProjectVec3 ToProjectVec3(vec3 value)
    {
        return new ProjectVec3 { X = value.x, Y = value.y, Z = value.z };
    }

    private static vec3 ToVec3(ProjectVec3 value)
    {
        return new vec3(value.X, value.Y, value.Z);
    }

    private static ProjectVec4 ToProjectVec4(vec4 value)
    {
        return new ProjectVec4 { X = value.x, Y = value.y, Z = value.z, W = value.w };
    }

    private static ProjectCopyConstraintEntry SerializeCopyConstraint(CopyConstraint constraint)
    {
        return new ProjectCopyConstraintEntry
        {
            Enabled = constraint.Enabled,
            Type = constraint.Type,
            TargetObjectId = constraint.TargetObjectId,
            Offset = ToProjectVec3(constraint.Offset),
            AxisX = constraint.AxisX,
            AxisY = constraint.AxisY,
            AxisZ = constraint.AxisZ,
            SourceAxisX = constraint.SourceAxisX,
            SourceAxisY = constraint.SourceAxisY,
            SourceAxisZ = constraint.SourceAxisZ,
            Blend = constraint.Blend,
            BentHalf = constraint.BentHalf,
            Rotate = constraint.Rotate,
            SourceRotationAxis = constraint.SourceRotationAxis,
            BendAxis = constraint.BendAxis,
            RotationMultiplier = constraint.RotationMultiplier,
            UseBendAxisMask = constraint.UseBendAxisMask,
            SourceRotationAxisX = constraint.SourceRotationAxisX,
            SourceRotationAxisY = constraint.SourceRotationAxisY,
            SourceRotationAxisZ = constraint.SourceRotationAxisZ
        };
    }

    private static CopyConstraint DeserializeCopyConstraint(ProjectCopyConstraintEntry constraint)
    {
        return new CopyConstraint
        {
            Enabled = constraint.Enabled,
            Type = constraint.Type,
            TargetObjectId = constraint.TargetObjectId ?? "",
            Offset = constraint.Offset != null ? ToVec3(constraint.Offset)
                : constraint.Type == CopyConstraintType.Scale ? vec3.Ones : vec3.Zero,
            AxisX = constraint.AxisX,
            AxisY = constraint.AxisY,
            AxisZ = constraint.AxisZ,
            SourceAxisX = Math.Clamp(constraint.SourceAxisX, 0, 2),
            SourceAxisY = Math.Clamp(constraint.SourceAxisY, 0, 2),
            SourceAxisZ = Math.Clamp(constraint.SourceAxisZ, 0, 2),
            Blend = constraint.Blend,
            BentHalf = constraint.BentHalf,
            Rotate = constraint.Rotate,
            SourceRotationAxis = Math.Clamp(constraint.SourceRotationAxis, 0, 2),
            BendAxis = Math.Clamp(constraint.BendAxis, 0, 2),
            RotationMultiplier = constraint.RotationMultiplier,
            UseBendAxisMask = constraint.UseBendAxisMask,
            SourceRotationAxisX = constraint.SourceRotationAxisX is { } sourceX ? Math.Clamp(sourceX, 0, 2) : null,
            SourceRotationAxisY = constraint.SourceRotationAxisY is { } sourceY ? Math.Clamp(sourceY, 0, 2) : null,
            SourceRotationAxisZ = constraint.SourceRotationAxisZ is { } sourceZ ? Math.Clamp(sourceZ, 0, 2) : null
        };
    }

    private static ProjectBoneConstraintEntry SerializeBoneConstraint(BoneConstraint constraint)
    {
        var ik = constraint.InverseKinematics;
        return new ProjectBoneConstraintEntry
        {
            Enabled = constraint.Enabled,
            Type = constraint.Type,
            InverseKinematics = new ProjectInverseKinematicsSettings
            {
                TargetObjectId = ik.TargetObjectId,
                PoleObjectId = ik.PoleObjectId,
                ChainLength = ik.ChainLength,
                Iterations = ik.Iterations,
                PoleAngle = ik.PoleAngle,
                Influence = ik.Influence,
                LockOrientation = ik.LockOrientation,
                Bones = ik.Bones.Select(bone => new ProjectIkBoneSettings
                {
                    BoneObjectId = bone.BoneObjectId,
                    AllowRotation = bone.AllowRotation,
                    AllowBend = bone.AllowBend
                }).ToList()
            }
        };
    }

    private static BoneConstraint DeserializeBoneConstraint(ProjectBoneConstraintEntry constraint)
    {
        var ik = constraint.InverseKinematics ?? new ProjectInverseKinematicsSettings();
        return new BoneConstraint
        {
            Enabled = constraint.Enabled,
            Type = constraint.Type,
            InverseKinematics = new InverseKinematicsSettings
            {
                TargetObjectId = ik.TargetObjectId ?? "",
                PoleObjectId = ik.PoleObjectId ?? "",
                ChainLength = ik.ChainLength,
                Iterations = ik.Iterations,
                PoleAngle = ik.PoleAngle,
                Influence = ik.Influence,
                LockOrientation = ik.LockOrientation,
                Bones = (ik.Bones ?? new()).Select(bone => new IkBoneSettings
                {
                    BoneObjectId = bone.BoneObjectId ?? "",
                    AllowRotation = bone.AllowRotation,
                    AllowBend = bone.AllowBend
                }).ToList()
            }
        };
    }

    internal static void RemapObjectReferences(SceneObject obj, IReadOnlyDictionary<string, string> objectIds)
    {
        if (!string.IsNullOrEmpty(obj.DebrisSpawnerId))
            obj.DebrisSpawnerId = objectIds.TryGetValue(obj.DebrisSpawnerId, out string? debrisId) ? debrisId : "";
        for (int i = 0; i < obj.Modifiers.Count; i++)
        {
            if (objectIds.TryGetValue(obj.Modifiers[i].PathObjectId, out string? modifierPathId))
                obj.Modifiers[i] = obj.Modifiers[i] with { PathObjectId = modifierPathId };
            if (obj.Modifiers[i].Type == SceneModifierType.Cloth)
                obj.Modifiers[i] = obj.Modifiers[i] with
                {
                    Cloth = obj.Modifiers[i].Cloth with
                    {
                        Groups = obj.Modifiers[i].Cloth.Groups.Select(group =>
                            objectIds.TryGetValue(group.SeamObjectId, out string? target)
                                ? group with { SeamObjectId = target } : group).ToArray()
                    }
                };
        }
        if (!string.IsNullOrEmpty(obj.PathFollowObjectId) && objectIds.TryGetValue(obj.PathFollowObjectId, out string? pathId))
            obj.PathFollowObjectId = pathId;
        if (obj is ParticleSpawnerSceneObject particle)
        {
            if (objectIds.TryGetValue(particle.AttractorObjectId, out string? attractorId))
                particle.AttractorObjectId = attractorId;
            if (objectIds.TryGetValue(particle.SpawnRegionPathObjectId, out string? regionPathId))
                particle.SpawnRegionPathObjectId = regionPathId;
            if (particle.Preset?["particles"]?["types"] is System.Text.Json.Nodes.JsonArray types)
                foreach (var type in types.OfType<System.Text.Json.Nodes.JsonObject>())
                    if (objectIds.TryGetValue(ParticlePreset.Text(type, ParticlePreset.DeathSpawnerKey), out string? spawnerId))
                        type[ParticlePreset.DeathSpawnerKey] = spawnerId;
        }
        if (objectIds.TryGetValue(obj.CameraTextureObjectId, out string? cameraId))
            obj.CameraTextureObjectId = cameraId;
        if (obj.MaterialSettings?.CustomShader is { } graph)
        {
            var nodes = graph.Nodes.Select(node => node.Kind == ShaderNodeKind.Path &&
                objectIds.TryGetValue(node.Target ?? "", out string? target)
                    ? node with { Target = target } : node).ToArray();
            if (!nodes.SequenceEqual(graph.Nodes))
                obj.MaterialSettings.CustomShader = graph with { Nodes = [.. nodes] };
        }
        foreach (var pair in obj.Keyframes)
            RemapConstraintTrackReferences(pair.Key, pair.Value, objectIds);
        foreach (var constraint in obj.CopyConstraints)
            if (!string.IsNullOrEmpty(constraint.TargetObjectId) &&
                objectIds.TryGetValue(constraint.TargetObjectId, out string? targetId))
                constraint.TargetObjectId = targetId;

        if (obj is not BoneSceneObject bone)
            return;
        foreach (var constraint in bone.Constraints)
            RemapInverseKinematicsReferences(constraint.InverseKinematics, objectIds);
    }

    private static void RemapInverseKinematicsReferences(InverseKinematicsSettings ik, IReadOnlyDictionary<string, string> objectIds)
    {
        if (objectIds.TryGetValue(ik.TargetObjectId, out string? targetId))
            ik.TargetObjectId = targetId;
        if (objectIds.TryGetValue(ik.PoleObjectId, out string? poleId))
            ik.PoleObjectId = poleId;
        foreach (var settings in ik.Bones)
            if (objectIds.TryGetValue(settings.BoneObjectId, out string? boneId))
                settings.BoneObjectId = boneId;
    }

    private static void RemapConstraintTrackReferences(string key, List<ObjectKeyframe> track,
        IReadOnlyDictionary<string, string> objectIds)
    {
        bool isIkReference = key.StartsWith("constraint.", StringComparison.Ordinal) &&
            (key.EndsWith(".ik.target", StringComparison.Ordinal) || key.EndsWith(".ik.pole", StringComparison.Ordinal));
        bool isCopyReference = key.StartsWith("copy_constraint.", StringComparison.Ordinal) &&
            key.EndsWith(".target", StringComparison.Ordinal);
        bool isShaderGraphReference = key.StartsWith("shader_graph.", StringComparison.Ordinal) &&
            key.EndsWith(".target", StringComparison.Ordinal);
        if ((!isIkReference && !isCopyReference && !isShaderGraphReference && !Timeline.IsModifierReferencePath(key) &&
             key is not ("path_follow.target" or "particle.attractor_target")) || track == null)
            return;
        foreach (var keyframe in track)
        {
            if (isShaderGraphReference && ShaderGraphTimelineChannels.TryRemapTarget(key, objectIds, keyframe.Value, out var remapped))
            {
                keyframe.Value = remapped ?? "";
                continue;
            }
            string? id = keyframe.Value is JsonElement { ValueKind: JsonValueKind.String } json
                ? json.GetString()
                : keyframe.Value as string;
            if (id != null && objectIds.TryGetValue(id, out string? replacement))
                keyframe.Value = replacement;
        }
    }

    private static ProjectCameraEffectEntry SerializeCameraEffect(CameraEffect effect)
    {
        var dirt = effect.LensDirt.Clone();
        dirt.TexturePath = ProjectManager.Instance.ToAssetReference(dirt.TexturePath);
        return new ProjectCameraEffectEntry
        {
            Enabled = effect.Enabled,
            Type = effect.Type,
            DepthOfField = effect.DepthOfField.Clone(),
            Bloom = effect.Bloom.Clone(),
            LensDirt = dirt,
            Vignette = effect.Vignette.Clone(),
            ChromaticAberration = effect.ChromaticAberration.Clone(),
            Distort = effect.Distort.Clone(),
            Pixelate = effect.Pixelate.Clone(),
            HeatDistort = effect.HeatDistort.Clone(),
            Vhs = effect.Vhs.Clone(),
            CinematicBars = effect.CinematicBars.Clone(),
            Outline = effect.Outline.Clone(),
            ColorCorrection = effect.ColorCorrection.Clone(),
            MotionBlur = new ProjectMotionBlurSettings { ShutterAngle = effect.MotionBlur.ShutterAngle },
            Shake = new ProjectCameraShakeSettings
            {
                Mode = effect.Shake.Mode,
                Trauma = effect.Shake.Trauma,
                Strength = ToProjectVec3(effect.Shake.Strength),
                Speed = ToProjectVec3(effect.Shake.Speed),
                Offset = ToProjectVec3(effect.Shake.Offset)
            },
            FilmGrain = new ProjectFilmGrainSettings
            {
                Strength = effect.FilmGrain.Strength,
                Saturation = effect.FilmGrain.Saturation,
                Size = effect.FilmGrain.Size
            }
        };
    }

    private static CameraEffect DeserializeCameraEffect(ProjectCameraEffectEntry effect)
    {
        var dirt = effect.LensDirt?.Clone() ?? new LensDirtSettings();
        dirt.TexturePath = ProjectManager.Instance.ResolveAssetPath(dirt.TexturePath);
        return new CameraEffect
        {
            Enabled = effect.Enabled,
            Type = effect.Type,
            DepthOfField = effect.DepthOfField?.Clone() ?? new DepthOfFieldSettings(),
            Bloom = effect.Bloom?.Clone() ?? new BloomSettings(),
            LensDirt = dirt,
            Vignette = effect.Vignette?.Clone() ?? new VignetteSettings(),
            ChromaticAberration = effect.ChromaticAberration?.Clone() ?? new ChromaticAberrationSettings(),
            Distort = effect.Distort?.Clone() ?? new DistortSettings(),
            Pixelate = effect.Pixelate?.Clone() ?? new PixelateSettings(),
            HeatDistort = effect.HeatDistort?.Clone() ?? new HeatDistortSettings(),
            Vhs = effect.Vhs?.Clone() ?? new VhsSettings(),
            CinematicBars = effect.CinematicBars?.Clone() ?? new CinematicBarsSettings(),
            Outline = effect.Outline?.Clone() ?? new OutlineSettings(),
            ColorCorrection = effect.ColorCorrection?.Clone() ?? new ColorCorrectionSettings(),
            MotionBlur = new MotionBlurSettings { ShutterAngle = effect.MotionBlur?.ShutterAngle ?? 180f },
            Shake = new CameraShakeSettings
            {
                Mode = effect.Shake?.Mode ?? CameraShakeMode.Both,
                Trauma = effect.Shake?.Trauma ?? 1f,
                Strength = effect.Shake != null ? ToVec3(effect.Shake.Strength) : new vec3(0.03f, 0.03f, 0.03f),
                Speed = effect.Shake != null ? ToVec3(effect.Shake.Speed) : new vec3(3f, 3.5f, 2.5f),
                Offset = effect.Shake != null ? ToVec3(effect.Shake.Offset) : vec3.Zero
            },
            FilmGrain = new FilmGrainSettings
            {
                Strength = effect.FilmGrain?.Strength ?? 0.15f,
                Saturation = effect.FilmGrain?.Saturation ?? 0.5f,
                Size = effect.FilmGrain?.Size ?? 1f
            }
        };
    }

    private static vec4 ToVec4(ProjectVec4 value)
    {
        return new vec4(value.X, value.Y, value.Z, value.W);
    }

    internal static vec3 UpgradeBlockMeshOrigin(ProjectSceneObjectEntry entry)
    {
        if (entry.BlockMeshOriginVersion != 0 || entry.SpawnCategory != "Blocks")
            return vec3.Zero;

        var variants = BlockRegistry.GetVariants(entry.ObjectType, entry.ResourcePackId);
        var variant = variants.FirstOrDefault(v => v.VariantKey == entry.BlockVariant)
                      ?? variants.FirstOrDefault();
        // CEM ignores tiling, unlike JSON models and fallback cubes.
        var delta = !string.IsNullOrEmpty(variant?.CemPath)
            ? new vec3(0.5f)
            : new vec3(Math.Clamp(entry.TileX, 1, SceneObject.MaxTilesPerAxis),
                       Math.Clamp(entry.TileY, 1, SceneObject.MaxTilesPerAxis),
                       Math.Clamp(entry.TileZ, 1, SceneObject.MaxTilesPerAxis)) * 0.5f;
        entry.PivotOffset = ToProjectVec3(ToVec3(entry.PivotOffset) - delta);

        // The parent's mesh stays put, but its visual attachment frame shifts.
        foreach (var child in entry.Children)
        {
            if (!child.InheritPivotOffset || !child.InheritPosition)
                continue;

            vec3 childDelta = child.PivotOffsetInheritsModelOrigin ? delta : -delta;
            child.Position = ToProjectVec3(ToVec3(child.Position) + childDelta);
            OffsetPositionKeyframes(child, childDelta);
        }

        entry.BlockMeshOriginVersion = 1;
        return delta;
    }

    private static void RebaseBonePositionKeyframes(SceneObject obj, ProjectSceneObjectEntry entry, vec3 delta)
    {
        if (obj is not MiBoneSceneObject bone || delta == vec3.Zero ||
            !entry.InheritPivotOffset || !entry.InheritPosition)
            return;

        if (!entry.PivotOffsetInheritsModelOrigin)
            delta = -delta;
        // Bone timeline positions use the model's rotated base-pose frame.
        vec3 position = bone.Position;
        vec3 offset = bone.OffsetPosition;
        bone.SetLocalPosition(position + delta);
        vec3 offsetDelta = bone.OffsetPosition - offset;
        bone.SetLocalPosition(position);
        OffsetPositionKeyframes(entry, offsetDelta - delta);
    }

    private static void OffsetPositionKeyframes(ProjectSceneObjectEntry entry, vec3 delta)
    {
        foreach (var axis in new[] { ("position.x", delta.x), ("position.y", delta.y), ("position.z", delta.z) })
        {
            if (!entry.Keyframes.TryGetValue(axis.Item1, out var keyframes))
                continue;
            foreach (var keyframe in keyframes)
            {
                string? value = keyframe.Value is JsonElement json
                    ? json.ToString()
                    : Convert.ToString(keyframe.Value, CultureInfo.InvariantCulture);
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float position))
                    keyframe.Value = position + axis.Item2;
            }
        }
    }

    private static Dictionary<string, List<ProjectKeyframeEntry>> SerializeKeyframes(SceneObject obj)
    {
        var result = new Dictionary<string, List<ProjectKeyframeEntry>>();

        foreach (var pair in obj.Keyframes)
        {
            if (pair.Value == null || pair.Value.Count == 0)
                continue;

            result[pair.Key] = pair.Value
                .Select(kf => new ProjectKeyframeEntry
                {
                    Frame = kf.Frame,
                    Value = pair.Key is "material.texture" or "material.normal_texture" or "text.font" ||
                        pair.Key.EndsWith(".lens_dirt.texture", StringComparison.Ordinal)
                        ? ProjectManager.Instance.ToProjectRelativePath(kf.Value is JsonElement json && json.ValueKind == JsonValueKind.String
                            ? json.GetString() ?? "" : Convert.ToString(kf.Value, CultureInfo.InvariantCulture) ?? "")
                        : kf.Value,
                    InterpolationType = kf.InterpolationType
                })
                .OrderBy(kf => kf.Frame)
                .ToList();
        }

        return result;
    }

    private static Dictionary<string, List<ObjectKeyframe>> DeserializeKeyframes(Dictionary<string, List<ProjectKeyframeEntry>>? source)
    {
        var result = new Dictionary<string, List<ObjectKeyframe>>();

        if (source == null)
            return result;

        foreach (var pair in source)
        {
            if (pair.Value == null || pair.Value.Count == 0)
                continue;

            result[pair.Key] = pair.Value
                .Select(kf => new ObjectKeyframe
                {
                    Frame = kf.Frame,
                    Value = kf.Value,
                    InterpolationType = kf.InterpolationType
                })
                .OrderBy(kf => kf.Frame)
                .ToList();
        }

        return result;
    }

    /// <summary>
    /// Captures the current (non-keyframed) weight of every non-default shape
    /// key on <paramref name="obj"/>'s meshes. Shape key deltas/geometry are
    /// never serialized (meshes are re-imported from <see cref="SceneObject.SourceAssetPath"/>
    /// on load) so only the lightweight name→weight state is saved here.
    /// </summary>
    private static void AppendOwnShapeKeyWeights(SceneObject obj, List<ProjectShapeKeyWeightEntry> result, ref int meshIndex)
    {
        foreach (var mesh in obj.Visuals)
        {
            foreach (var key in mesh.ShapeKeys)
                if (key.Weight != 0f)
                    result.Add(new ProjectShapeKeyWeightEntry { MeshIndex = meshIndex, Name = key.Name, Weight = key.Weight });
            meshIndex++;
        }
    }

    private static void AppendShapeKeyWeightsRecursive(SceneObject obj, List<ProjectShapeKeyWeightEntry> result, ref int meshIndex)
    {
        AppendOwnShapeKeyWeights(obj, result, ref meshIndex);
        foreach (var child in obj.Children)
            AppendShapeKeyWeightsRecursive(child, result, ref meshIndex);
    }

    /// <summary>
    /// Restores saved shape key weights onto <paramref name="obj"/>'s freshly
    /// (re-)imported meshes. Matches primarily by shape key <c>Name</c> within
    /// the mesh at the saved <c>MeshIndex</c> (robust to morph-target reordering
    /// within a mesh); if that mesh no longer has a matching name (e.g. the
    /// source model's mesh order changed too), falls back to searching every
    /// mesh on the object for the first shape key with that name.
    /// </summary>
    private static void ApplyShapeKeyWeights(SceneObject obj, List<ProjectShapeKeyWeightEntry>? entries)
    {
        if (entries == null || entries.Count == 0) return;

        var meshes = obj.GetMeshInstancesRecursively();
        if (meshes.Count == 0) return;

        foreach (var saved in entries)
        {
            if (string.IsNullOrEmpty(saved.Name)) continue;

            Mesh? targetMesh = null;
            int keyIndex = -1;

            if (saved.MeshIndex >= 0 && saved.MeshIndex < meshes.Count)
            {
                int idx = meshes[saved.MeshIndex].ShapeKeys.FindIndex(sk => sk.Name == saved.Name);
                if (idx >= 0) { targetMesh = meshes[saved.MeshIndex]; keyIndex = idx; }
            }

            if (targetMesh == null)
            {
                foreach (var mesh in meshes)
                {
                    int idx = mesh.ShapeKeys.FindIndex(sk => sk.Name == saved.Name);
                    if (idx >= 0) { targetMesh = mesh; keyIndex = idx; break; }
                }
            }

            targetMesh?.SetShapeKeyWeight(keyIndex, saved.Weight);
        }
    }

    private static void ApplyWorkCameraState(ProjectWorkCameraState? state, Camera camera)
    {
        if (state == null)
        {
            camera.ResetToDefaultPose();
            return;
        }

        camera.Target = ToVec3(state.Target);
        camera.Yaw = state.Yaw;
        camera.Pitch = Math.Clamp(state.Pitch, -MathF.PI / 2f + 0.01f, MathF.PI / 2f - 0.01f);
        camera.Distance = Math.Max(0.1f, state.Distance);
    }

    /// <summary>
    /// Gets a unique path for an object based on its hierarchy.
    /// Format: "RootName/ChildName/GrandchildName" etc.
    /// </summary>
    private static string GetObjectPath(SceneObject obj)
    {
        var parts = new List<string>();
        var current = obj;
        
        while (current != null)
        {
            parts.Insert(0, current.Name);
            current = current.Parent;
        }

        return string.Join("/", parts);
    }

    /// <summary>
    /// Finds an object by its hierarchical path in the scene.
    /// Path format: "RootName/ChildName/GrandchildName"
    /// </summary>
    private static SceneObject? FindObjectByPath(List<SceneObject> rootObjects, string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        var parts = path.Split('/');
        if (parts.Length == 0)
            return null;

        // Find root object
        SceneObject? current = rootObjects.FirstOrDefault(obj => obj.Name == parts[0]);
        if (current == null)
            return null;

        // Find child objects through the hierarchy
        for (int i = 1; i < parts.Length; i++)
        {
            current = current.Children.FirstOrDefault(child => child.Name == parts[i]);
            if (current == null)
                return null;
        }

        return current;
    }

    private static void SyncObjectLibraryFromScene(ProjectManifest manifest, IReadOnlyList<SceneObject> sceneRoots)
    {
        manifest.ObjectLibrary ??= new List<ProjectSceneObjectEntry>();

        foreach (var root in sceneRoots)
        {
            if (root.IsRuntimeTransient)
                continue;

            EnsureLibrarySourceIdsRecursive(root);

            string sourceId = root.LibrarySourceId;
            if (ContainsLibraryEntryId(manifest.ObjectLibrary, sourceId))
                continue;

            var libraryEntry = SerializeNode(root);
            libraryEntry.LibraryEntryId = sourceId;
            libraryEntry.LibrarySourceId = sourceId;
            if (string.IsNullOrWhiteSpace(libraryEntry.Name))
                libraryEntry.Name = string.IsNullOrWhiteSpace(libraryEntry.ObjectType) ? "Object" : libraryEntry.ObjectType;

            manifest.ObjectLibrary.Add(libraryEntry);
        }

    }

    private static bool ContainsLibraryEntryId(IEnumerable<ProjectSceneObjectEntry> nodes, string libraryEntryId)
    {
        if (string.IsNullOrWhiteSpace(libraryEntryId))
            return false;

        foreach (var node in nodes)
        {
            if (string.Equals(node.LibraryEntryId, libraryEntryId, StringComparison.OrdinalIgnoreCase))
                return true;

            if (ContainsLibraryEntryId(node.Children, libraryEntryId))
                return true;
        }

        return false;
    }

    private static void EnsureLibrarySourceIdsRecursive(SceneObject obj)
    {
        if (string.IsNullOrWhiteSpace(obj.LibrarySourceId))
            obj.LibrarySourceId = string.IsNullOrWhiteSpace(obj.ObjectId) ? Guid.NewGuid().ToString("N") : obj.ObjectId;

        foreach (var child in obj.Children)
            if (!child.IsRuntimeTransient)
                EnsureLibrarySourceIdsRecursive(child);
    }
}
