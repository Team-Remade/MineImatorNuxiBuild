using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using MineImatorSimplyRemade;
using MineImatorSimplyRemade.core.mdl.mineImator;

namespace MineImatorSimplyRemade.core.project;

public sealed class ProjectManager
{
    private static readonly Lazy<ProjectManager> _lazy = new(() => new ProjectManager());
    public static ProjectManager Instance => _lazy.Value;

    public const string ModelImportFilter = "glb,gltf,fbx,obj,dae,3ds,ply,stl,x3d,mimodel,miobject,miproject,nxObj,json";
    public const string ImageImportFilter = "png,jpg,jpeg,bmp,tga,gif,webp,tiff,hdr,exr";
    public const string SoundImportFilter = "wav,mp3,ogg,flac,m4a";
    public const string SceneryImportFilter = "schematic,schem,meshcache";
    public const string AssetImportFilter = ModelImportFilter + "," + ImageImportFilter + "," + SoundImportFilter + "," + SceneryImportFilter;

    public static ProjectAssetType DetectImportAssetType(string path)
    {
        string extension = Path.GetExtension(path).TrimStart('.');
        if (ModelImportFilter.Split(',').Contains(extension, StringComparer.OrdinalIgnoreCase))
            return ProjectAssetType.Model;
        if (ImageImportFilter.Split(',').Contains(extension, StringComparer.OrdinalIgnoreCase))
            return ProjectAssetType.Image;
        if (SoundImportFilter.Split(',').Contains(extension, StringComparer.OrdinalIgnoreCase))
            return ProjectAssetType.Sound;
        return ProjectAssetType.Other;
    }

    private const string ProjectFileExtension = ".nxProj";
    private const int MaxRecentProjects = 100;
    private ProjectManager() { }

    public ProjectManifest Manifest { get; private set; } = new();
    public string ProjectFolder { get; private set; } = "";
    public string ProjectFilePath { get; private set; } = "";
    public bool IsDirty { get; private set; }
    public string DefaultProjectRoot => ResolveDefaultProjectRoot();
    public string RecentProjectsFilePath => Path.Combine(AppDataRoot, "recentProjects.json");

    private static string AppDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MineImatorSimplyRemade");

    private string LegacyRecentProjectsFilePath => Path.Combine(AppContext.BaseDirectory, "recentProjects.json");

    private string DataRoot => DataAssetRemapper.Current.DataRoot;

    public bool HasProject =>
        !string.IsNullOrEmpty(ProjectFolder) &&
        !string.IsNullOrEmpty(ProjectFilePath) &&
        Directory.Exists(ProjectFolder);

    public string ToProjectRelativePath(string absolutePath)
    {
        if (string.IsNullOrWhiteSpace(absolutePath) || !HasProject)
            return absolutePath;
        if (!Path.IsPathRooted(absolutePath))
            return absolutePath;
        try
        {
            return Path.GetRelativePath(ProjectFolder, absolutePath);
        }
        catch
        {
            return absolutePath;
        }
    }

    public string ResolveProjectPath(string path)
    {
        return ResolveAssetPath(path);
    }

    public string ResolveAssetPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        string normalized = path.Replace('\\', '/');
        if (normalized.StartsWith("data://", StringComparison.OrdinalIgnoreCase))
            return DataAssetRemapper.Current.Resolve(normalized) ?? path;

        string candidate;
        try
        {
            candidate = Path.GetFullPath(!Path.IsPathRooted(normalized) && HasProject
                ? Path.Combine(ProjectFolder, normalized)
                : normalized);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }

        if (File.Exists(candidate))
            return candidate;

        return DataAssetRemapper.Current.Resolve(candidate) ?? candidate;
    }

    public string ToAssetReference(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return path;

        string reference = DataAssetRemapper.Current.ToReference(path);
        return reference.StartsWith("data://", StringComparison.OrdinalIgnoreCase)
            ? reference
            : ToProjectRelativePath(reference);
    }

    public void RemapDataReferences(ProjectManifest manifest)
    {
        string Remap(string path)
        {
            string resolved = ResolveAssetPath(path);
            if (!File.Exists(resolved))
                return path;

            string reference = DataAssetRemapper.Current.ToReference(resolved);
            return reference.StartsWith("data://", StringComparison.OrdinalIgnoreCase) ? reference : path;
        }

        void RemapNodes(IEnumerable<ProjectSceneObjectEntry> nodes)
        {
            foreach (var node in nodes)
            {
                node.SourceAssetPath = Remap(node.SourceAssetPath);
                node.TextureOverridePath = Remap(node.TextureOverridePath);
                node.NormalTexturePath = Remap(node.NormalTexturePath);
                node.EmissionTexturePath = Remap(node.EmissionTexturePath);
                node.GlintTexturePath = Remap(node.GlintTexturePath);
                foreach (var effect in node.CameraEffects)
                    effect.LensDirt.TexturePath = Remap(effect.LensDirt.TexturePath);
                node.SurfaceTexturePath = Remap(node.SurfaceTexturePath);
                node.OcclusionTexturePath = node.OcclusionTexturePath == null ? null : Remap(node.OcclusionTexturePath);
                node.RoughnessTexturePath = node.RoughnessTexturePath == null ? null : Remap(node.RoughnessTexturePath);
                node.MetallicTexturePath = node.MetallicTexturePath == null ? null : Remap(node.MetallicTexturePath);
                node.HeightTexturePath = node.HeightTexturePath == null ? null : Remap(node.HeightTexturePath);
                RemapNodes(node.Children);
            }
        }

        foreach (var asset in manifest.Assets)
            if (!asset.StoredInProject)
                asset.SourcePath = Remap(asset.SourcePath);

        RemapNodes(manifest.SceneObjects);
        RemapNodes(manifest.ObjectLibrary);
        manifest.Settings.WatermarkImagePath = Remap(manifest.Settings.WatermarkImagePath);
    }

    public string ImagesFolder => Path.Combine(ProjectFolder, "images");
    public string ModelsFolder => Path.Combine(ProjectFolder, "models");
    public string SoundsFolder => Path.Combine(ProjectFolder, "sounds");
    public string OtherFolder => Path.Combine(ProjectFolder, "other");
    public string ResourcePacksFolder => Path.Combine(ProjectFolder, "mods", "resourcepacks");

    public void CreateNewProject(string projectName)
    {
        string safeName = MakeSafeName(projectName);
        Directory.CreateDirectory(DefaultProjectRoot);

        string uniqueFolderName = MakeUniqueFolderName(DefaultProjectRoot, safeName);
        string projectFolder = Path.Combine(DefaultProjectRoot, uniqueFolderName);

        ProjectFolder = projectFolder;
        ProjectFilePath = Path.Combine(projectFolder, uniqueFolderName + ProjectFileExtension);

        Manifest = new ProjectManifest
        {
            ProjectName = safeName,
            CreatedUtc = DateTime.UtcNow.ToString("o"),
            LastSavedUtc = DateTime.UtcNow.ToString("o"),
            Assets = new List<ProjectAssetEntry>()
        };

        Directory.CreateDirectory(ProjectFolder);
        Directory.CreateDirectory(ImagesFolder);
        Directory.CreateDirectory(ModelsFolder);
        Directory.CreateDirectory(SoundsFolder);
        Directory.CreateDirectory(OtherFolder);
        MinecraftDataLoader.SetProjectRoot(ProjectFolder);

        TrackRecentProject(ProjectFilePath, Manifest.ProjectName);
        SaveManifest();
        SetDirty(false);
    }

    public void CreateNewProject(string projectFolder, string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectFolder))
        {
            CreateNewProject(projectName);
            return;
        }

        string safeName = MakeSafeName(projectName);
        ProjectFolder = Path.GetFullPath(projectFolder);
        Directory.CreateDirectory(ProjectFolder);

        string fileName = MakeSafeName(Path.GetFileName(ProjectFolder));
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = safeName;

        ProjectFilePath = Path.Combine(ProjectFolder, fileName + ProjectFileExtension);

        Manifest = new ProjectManifest
        {
            ProjectName = safeName,
            CreatedUtc = DateTime.UtcNow.ToString("o"),
            LastSavedUtc = DateTime.UtcNow.ToString("o"),
            Assets = new List<ProjectAssetEntry>()
        };

        Directory.CreateDirectory(ImagesFolder);
        Directory.CreateDirectory(ModelsFolder);
        Directory.CreateDirectory(SoundsFolder);
        Directory.CreateDirectory(OtherFolder);
        MinecraftDataLoader.SetProjectRoot(ProjectFolder);

        TrackRecentProject(ProjectFilePath, Manifest.ProjectName);
        SaveManifest();
        SetDirty(false);
    }

    public bool LoadProject(string projectPath)
    {
        if (string.IsNullOrWhiteSpace(projectPath))
            return false;

        string fullPath = Path.GetFullPath(projectPath);
        string projectFile;

        if (Directory.Exists(fullPath))
        {
            string[] candidates = Directory.GetFiles(fullPath, "*" + ProjectFileExtension);
            if (candidates.Length == 0)
                return false;
            projectFile = candidates[0];
        }
        else if (File.Exists(fullPath) &&
                 string.Equals(Path.GetExtension(fullPath), ProjectFileExtension, StringComparison.OrdinalIgnoreCase))
        {
            projectFile = fullPath;
        }
        else
        {
            return false;
        }

        string json = File.ReadAllText(projectFile);
        var manifest = JsonSerializer.Deserialize(json, AppJsonContext.Default.ProjectManifest);
        if (manifest == null)
            return false;

        ProjectFolder = Path.GetDirectoryName(projectFile) ?? "";
        ProjectFilePath = projectFile;
        Manifest = manifest;
        RemapDataReferences(Manifest);

        Directory.CreateDirectory(ImagesFolder);
        Directory.CreateDirectory(ModelsFolder);
        Directory.CreateDirectory(SoundsFolder);
        Directory.CreateDirectory(OtherFolder);
        MinecraftDataLoader.SetProjectRoot(ProjectFolder);

        TrackRecentProject(ProjectFilePath, Manifest.ProjectName);
        SetDirty(false);

        return true;
    }

    public void SaveManifest()
    {
        if (!HasProject)
            throw new InvalidOperationException("No project is currently open.");

        Manifest.LastSavedUtc = DateTime.UtcNow.ToString("o");
        WriteManifest(ProjectFilePath, Manifest);
        SetDirty(false);
    }

    internal static void WriteManifest(string path, ProjectManifest manifest)
    {
        var writerOptions = new JsonWriterOptions { Indented = true, MaxDepth = AppJsonContext.MaxDepth };
        string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            // Replace the last good save only after serialization has completed successfully.
            using (var stream = File.Create(temporaryPath))
            using (var writer = new Utf8JsonWriter(stream, writerOptions))
            {
                JsonSerializer.Serialize(writer, manifest, AppJsonContext.Default.ProjectManifest);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    public void SaveProjectAs(string projectName)
    {
        if (!HasProject)
            throw new InvalidOperationException("No project is currently open.");

        string safeName = MakeSafeName(projectName);
        Directory.CreateDirectory(DefaultProjectRoot);

        string uniqueFolderName = MakeUniqueFolderName(DefaultProjectRoot, safeName);
        string destinationFolder = Path.Combine(DefaultProjectRoot, uniqueFolderName);
        string destinationProjectFile = Path.Combine(destinationFolder, uniqueFolderName + ProjectFileExtension);

        CopyDirectory(ProjectFolder, destinationFolder);

        string copiedOriginalProjectFile = Path.Combine(destinationFolder, Path.GetFileName(ProjectFilePath));
        if (!string.Equals(copiedOriginalProjectFile, destinationProjectFile, StringComparison.OrdinalIgnoreCase) &&
            File.Exists(copiedOriginalProjectFile))
        {
            File.Move(copiedOriginalProjectFile, destinationProjectFile, overwrite: true);
        }

        ProjectFolder = destinationFolder;
        ProjectFilePath = destinationProjectFile;
        Manifest.ProjectName = safeName;
        MinecraftDataLoader.SetProjectRoot(ProjectFolder);

        TrackRecentProject(ProjectFilePath, Manifest.ProjectName);
        SaveManifest();
        SetDirty(false);
    }

    public void SetDirty(bool isDirty)
    {
        IsDirty = isDirty;
    }

    public string ImportResourcePack(string sourcePath)
    {
        if (!HasProject)
            throw new InvalidOperationException("No project is currently open.");

        if (string.IsNullOrWhiteSpace(sourcePath))
            throw new ArgumentException("Resource pack path is empty.", nameof(sourcePath));

        string fullSourcePath = Path.GetFullPath(sourcePath);
        bool isDirectory = Directory.Exists(fullSourcePath);
        bool isFile = File.Exists(fullSourcePath);

        if (!isDirectory && !isFile)
            throw new FileNotFoundException("Resource pack source was not found.", sourcePath);

        Directory.CreateDirectory(ResourcePacksFolder);

        if (isDirectory)
        {
            string folderName = MakeSafeName(Path.GetFileName(fullSourcePath));
            if (string.IsNullOrWhiteSpace(folderName))
                folderName = "resourcepack";

            string destinationFolder = Path.Combine(ResourcePacksFolder, MakeUniqueFolderName(ResourcePacksFolder, folderName));
            CopyDirectory(fullSourcePath, destinationFolder);
            return destinationFolder;
        }

        string ext = Path.GetExtension(fullSourcePath);
        if (!string.Equals(ext, ".zip", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Resource pack import currently supports .zip files or unpacked folders.");

        string destinationPath = Path.Combine(ResourcePacksFolder, Path.GetFileName(fullSourcePath));
        destinationPath = MakeUniqueFilePath(destinationPath);
        File.Copy(fullSourcePath, destinationPath, overwrite: false);
        return destinationPath;
    }

    public ProjectAssetEntry AddAsset(string sourcePath, ProjectAssetType assetType, int tileWidth = 0, int tileHeight = 0)
    {
        if (!HasProject)
            throw new InvalidOperationException("No project is currently open.");

        string fullSourcePath = ResolveAssetPath(sourcePath);
        if (string.IsNullOrWhiteSpace(fullSourcePath) || !File.Exists(fullSourcePath))
            throw new FileNotFoundException("Source asset not found.", sourcePath);

        if (string.Equals(Path.GetExtension(fullSourcePath), ".blend", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("Blender files are not supported for import. Export the model to a supported format first.");

        int sheetWidth = 0, sheetHeight = 0;
        if (tileWidth != 0 || tileHeight != 0)
        {
            if (assetType != ProjectAssetType.Image)
                throw new ArgumentException("Only images can be imported as texture sheets.");
            (sheetWidth, sheetHeight) = TextureSheet.Validate(fullSourcePath, tileWidth, tileHeight);
        }

        string displayName = Path.GetFileName(fullSourcePath);

        bool fromDataDirectory = IsPathUnderDirectory(fullSourcePath, DataRoot);

        string relativePath = "";
        bool storedInProject = !fromDataDirectory;

        if (storedInProject)
        {
            relativePath = CopyAssetIntoProject(fullSourcePath, assetType);
        }

        var entry = new ProjectAssetEntry
        {
            DisplayName = displayName,
            RelativePath = relativePath,
            AssetType = assetType,
            SourcePath = fromDataDirectory ? DataAssetRemapper.Current.ToReference(fullSourcePath) : fullSourcePath,
            StoredInProject = storedInProject,
            TextureTileWidth = tileWidth,
            TextureTileHeight = tileHeight,
            TextureSheetWidth = sheetWidth,
            TextureSheetHeight = sheetHeight
        };
        Manifest.Assets.Add(entry);
        SaveManifest();
        return entry;
    }

    public string GetAssetFullPath(ProjectAssetEntry asset)
    {
        if (asset.StoredInProject && !string.IsNullOrWhiteSpace(asset.RelativePath))
            return Path.Combine(ProjectFolder, asset.RelativePath);
        return asset.StoredInProject ? asset.SourcePath : ResolveAssetPath(asset.SourcePath);
    }

    public ProjectAssetEntry? FindTextureSheet(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string fullPath = ResolveAssetPath(path);
        return Manifest.Assets.FirstOrDefault(asset => asset.TextureTileWidth > 0 && asset.TextureTileHeight > 0 &&
            (string.Equals(GetAssetFullPath(asset), fullPath, StringComparison.OrdinalIgnoreCase) ||
             asset.TextureSheetTiles.Values.Any(tile =>
                 string.Equals(ResolveAssetPath(tile), fullPath, StringComparison.OrdinalIgnoreCase))));
    }

    public string GetTextureSheetTile(ProjectAssetEntry sheet, int column, int row)
    {
        if (!HasProject || !Manifest.Assets.Contains(sheet))
            throw new InvalidOperationException("The texture sheet is not in the current project.");
        string source = GetAssetFullPath(sheet);
        var (width, height) = TextureSheet.Validate(source, sheet.TextureTileWidth, sheet.TextureTileHeight);
        if (width != sheet.TextureSheetWidth || height != sheet.TextureSheetHeight)
            throw new InvalidDataException("The texture sheet dimensions have changed. Import it again.");
        if (column < 0 || row < 0 || column >= width / sheet.TextureTileWidth || row >= height / sheet.TextureTileHeight)
            throw new ArgumentOutOfRangeException(nameof(column), "The selected tile is outside the texture sheet.");

        string key = $"{column},{row}";
        if (sheet.TextureSheetTiles.TryGetValue(key, out string? existing) && File.Exists(ResolveAssetPath(existing)))
            return ResolveAssetPath(existing);

        // Material paths remain real image files, so all renderers, undo and object exports
        // use the same texture pipeline without changing UVs or other material slots.
        string folder = Path.Combine(ImagesFolder, "texture-sheets");
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
        TextureSheet.WriteTile(source, target, sheet.TextureTileWidth, sheet.TextureTileHeight, column, row);
        sheet.TextureSheetTiles[key] = ToProjectRelativePath(target);
        SaveManifest();
        SetDirty(true);
        return target;
    }

    public void RegisterTextureSheetTileAlias(string tilePath, string convertedPath)
    {
        var sheet = FindTextureSheet(tilePath);
        if (sheet == null || string.Equals(ResolveAssetPath(tilePath), ResolveAssetPath(convertedPath), StringComparison.OrdinalIgnoreCase))
            return;
        var tile = sheet.TextureSheetTiles.First(entry =>
            string.Equals(ResolveAssetPath(entry.Value), ResolveAssetPath(tilePath), StringComparison.OrdinalIgnoreCase));
        string relative = ToProjectRelativePath(convertedPath);
        sheet.TextureSheetTiles[tile.Key.Split('|')[0] + "|" + relative] = relative;
        SaveManifest();
    }

    public bool AssetMatchesPath(ProjectAssetEntry asset, string fullPath)
    {
        if (!File.Exists(fullPath))
            return false;
        fullPath = Path.GetFullPath(fullPath);

        string assetPath = GetAssetFullPath(asset);
        if (File.Exists(assetPath) && string.Equals(Path.GetFullPath(assetPath), fullPath, StringComparison.OrdinalIgnoreCase))
            return true;

        if (!asset.StoredInProject)
            return false;

        // A copied asset's old source is provenance, not a remappable built-in identity.
        string sourcePath = asset.SourcePath;
        if (string.IsNullOrWhiteSpace(sourcePath) || sourcePath.StartsWith(DataAssetRemapper.ReferencePrefix, StringComparison.OrdinalIgnoreCase))
            return false;
        try
        {
            sourcePath = Path.GetFullPath(HasProject && !Path.IsPathRooted(sourcePath)
                ? Path.Combine(ProjectFolder, sourcePath)
                : sourcePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return File.Exists(sourcePath) && string.Equals(sourcePath, fullPath, StringComparison.OrdinalIgnoreCase);
    }

    public IReadOnlyList<ProjectAssetEntry> GetProjectAssets()
    {
        return Manifest.Assets.AsReadOnly();
    }

    public void EnsureModelAssetIntegrity(ProjectAssetEntry asset)
    {
        if (!HasProject || asset == null || asset.AssetType != ProjectAssetType.Model || !asset.StoredInProject)
            return;

        string sourcePath = ResolveAssetPath(asset.SourcePath);
        if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
            return;

        string targetModelPath = GetAssetFullPath(asset);
        string? modelFolder = Path.GetDirectoryName(targetModelPath);
        if (string.IsNullOrWhiteSpace(modelFolder))
            return;

        Directory.CreateDirectory(modelFolder);
        CopyModelDependencyTree(sourcePath, modelFolder);
    }

    public bool RemoveAsset(ProjectAssetEntry asset)
    {
        if (!HasProject)
            throw new InvalidOperationException("No project is currently open.");

        if (asset == null)
            return false;

        bool removed = Manifest.Assets.Remove(asset);
        if (!removed)
            return false;

        DeleteAssetFiles(asset);
        SaveManifest();
        return true;
    }

    public IReadOnlyList<RecentProjectEntry> GetRecentProjects()
    {
        var state = LoadRecentProjectsState();
        return state.Projects.AsReadOnly();
    }

    public void TrackRecentProject(string projectFilePath, string projectName)
    {
        if (string.IsNullOrWhiteSpace(projectFilePath))
            return;

        string fullProjectPath = Path.GetFullPath(projectFilePath);
        var state = LoadRecentProjectsState();

        RecentProjectEntry? existingEntry = state.Projects.FirstOrDefault(entry =>
            string.Equals(Path.GetFullPath(entry.ProjectFilePath), fullProjectPath, StringComparison.OrdinalIgnoreCase));

        string thumbnailPath = ResolveRecentProjectThumbnailPath(fullProjectPath, existingEntry?.ThumbnailPath ?? "");

        state.Projects.RemoveAll(entry =>
            string.Equals(Path.GetFullPath(entry.ProjectFilePath), fullProjectPath, StringComparison.OrdinalIgnoreCase));

        state.Projects.Insert(0, new RecentProjectEntry
        {
            ProjectName = string.IsNullOrWhiteSpace(projectName)
                ? Path.GetFileNameWithoutExtension(fullProjectPath)
                : projectName,
            ProjectFilePath = fullProjectPath,
            LastOpenedUtc = DateTime.UtcNow.ToString("o"),
            ThumbnailPath = thumbnailPath
        });

        if (state.Projects.Count > MaxRecentProjects)
            state.Projects = state.Projects.Take(MaxRecentProjects).ToList();

        SaveRecentProjectsState(state);
    }

    private static string ResolveRecentProjectThumbnailPath(string projectFilePath, string existingThumbnailPath)
    {
        if (!string.IsNullOrWhiteSpace(existingThumbnailPath))
        {
            string fullExistingPath = Path.GetFullPath(existingThumbnailPath);
            if (File.Exists(fullExistingPath))
                return fullExistingPath;
        }

        string projectFolder = Path.GetDirectoryName(projectFilePath) ?? "";
        if (string.IsNullOrWhiteSpace(projectFolder))
            return "";

        string fallbackThumbnailPath = Path.Combine(projectFolder, "thumbnail.png");
        return File.Exists(fallbackThumbnailPath) ? fallbackThumbnailPath : "";
    }

    public void UpdateRecentProjectThumbnail(string projectFilePath, string thumbnailPath)
    {
        if (string.IsNullOrWhiteSpace(projectFilePath))
            return;

        string fullProjectPath = Path.GetFullPath(projectFilePath);
        var state = LoadRecentProjectsState();
        var entry = state.Projects.FirstOrDefault(item =>
            string.Equals(Path.GetFullPath(item.ProjectFilePath), fullProjectPath, StringComparison.OrdinalIgnoreCase));
        if (entry == null)
            return;

        entry.ThumbnailPath = string.IsNullOrWhiteSpace(thumbnailPath) ? "" : Path.GetFullPath(thumbnailPath);
        SaveRecentProjectsState(state);
    }

    public void RemoveRecentProject(string projectFilePath)
    {
        if (string.IsNullOrWhiteSpace(projectFilePath))
            return;

        string fullProjectPath = Path.GetFullPath(projectFilePath);
        var state = LoadRecentProjectsState();
        state.Projects.RemoveAll(entry =>
            string.Equals(Path.GetFullPath(entry.ProjectFilePath), fullProjectPath, StringComparison.OrdinalIgnoreCase));
        SaveRecentProjectsState(state);
    }

    private RecentProjectsState LoadRecentProjectsState()
    {
        if (File.Exists(RecentProjectsFilePath))
            return ReadRecentProjectsStateFrom(RecentProjectsFilePath);

        if (File.Exists(LegacyRecentProjectsFilePath))
        {
            var legacyState = ReadRecentProjectsStateFrom(LegacyRecentProjectsFilePath);
            SaveRecentProjectsState(legacyState);
            return legacyState;
        }

        return new RecentProjectsState();
    }

    private RecentProjectsState ReadRecentProjectsStateFrom(string path)
    {
        if (!File.Exists(path))
            return new RecentProjectsState();

        try
        {
            string json = File.ReadAllText(path);
            return JsonSerializer.Deserialize(json, AppJsonContext.Default.RecentProjectsState)
                   ?? new RecentProjectsState();
        }
        catch
        {
            return new RecentProjectsState();
        }
    }

    private void SaveRecentProjectsState(RecentProjectsState state)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(RecentProjectsFilePath) ?? AppDataRoot);

        var writerOptions = new JsonWriterOptions { Indented = true };
        using var stream = File.Create(RecentProjectsFilePath);
        using var writer = new Utf8JsonWriter(stream, writerOptions);
        JsonSerializer.Serialize(writer, state, AppJsonContext.Default.RecentProjectsState);
        writer.Flush();
    }

    private string CopyAssetIntoProject(string sourcePath, ProjectAssetType assetType)
    {
        if (assetType == ProjectAssetType.Model)
            return CopyModelIntoProject(sourcePath);

        string assetFolderName = GetAssetFolderName(assetType);
        string relativePath = Path.Combine(assetFolderName, Path.GetFileName(sourcePath));
        relativePath = MakeUniqueRelativePath(relativePath);

        string fullTargetPath = Path.Combine(ProjectFolder, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(fullTargetPath) ?? ProjectFolder);
        File.Copy(sourcePath, fullTargetPath, overwrite: false);
        if (core.mdl.MeshCacheData.IsSchematic(sourcePath) && File.Exists(sourcePath + ".meshcache"))
            File.Copy(sourcePath + ".meshcache", fullTargetPath + ".meshcache", overwrite: false);
        return relativePath;
    }

    private void DeleteAssetFiles(ProjectAssetEntry asset)
    {
        // Assets that were never copied into the project (e.g. built-in assets
        // referenced directly from the app's "data" folder) must never be
        // deleted from disk. Only the project manifest entry should be removed.
        if (!asset.StoredInProject)
            return;

        string fullPath = GetAssetFullPath(asset);

        // Belt-and-suspenders: never delete a file that lives under the data folder,
        // even if StoredInProject was somehow set incorrectly.
        if (IsPathUnderDirectory(Path.GetFullPath(fullPath), DataRoot))
            return;

        try
        {
            if (asset.StoredInProject && asset.AssetType == ProjectAssetType.Model)
            {
                string? assetFolder = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrWhiteSpace(assetFolder) && Directory.Exists(assetFolder))
                {
                    Directory.Delete(assetFolder, recursive: true);
                    return;
                }
            }

            if (File.Exists(fullPath))
                File.Delete(fullPath);
            if (core.mdl.MeshCacheData.IsSchematic(fullPath) && File.Exists(fullPath + ".meshcache"))
                File.Delete(fullPath + ".meshcache");
        }
        catch
        {
            // Keep the manifest removal even if file deletion fails.
        }
    }

    private string CopyModelIntoProject(string sourcePath)
    {
        string modelName = Path.GetFileNameWithoutExtension(sourcePath);
        string modelFolderName = MakeUniqueFolderName(ModelsFolder, MakeSafeName(modelName));
        string modelFolder = Path.Combine(ModelsFolder, modelFolderName);
        Directory.CreateDirectory(modelFolder);

        CopyModelDependencyTree(sourcePath, modelFolder);

        return Path.Combine("models", modelFolderName, Path.GetFileName(sourcePath));
    }

    private static void CopyModelDependencyTree(string sourcePath, string modelFolder)
    {
        string fullSourcePath = Path.GetFullPath(sourcePath);
        string sourceRoot = Path.GetDirectoryName(fullSourcePath) ?? string.Empty;

        if (string.Equals(Path.GetExtension(fullSourcePath), ".json", StringComparison.OrdinalIgnoreCase))
        {
            core.mdl.BlockModelLoader.CopyIntoFolder(fullSourcePath, modelFolder);
            return;
        }

        if (string.Equals(Path.GetExtension(fullSourcePath), ".obj", StringComparison.OrdinalIgnoreCase))
            CopyObjDependencyTree(fullSourcePath, modelFolder);
        else
            foreach (string dep in CollectModelDependencyFiles(fullSourcePath))
                CopyDependencyFileIntoFolder(dep, sourceRoot, modelFolder);

        // Keep legacy behaviour: include direct sibling textures even when they are
        // not explicitly referenced in JSON.
        if (Directory.Exists(sourceRoot))
        {
            foreach (string textureFile in Directory.GetFiles(sourceRoot))
            {
                if (!IsTextureFile(textureFile)) continue;
                CopyDependencyFileIntoFolder(textureFile, sourceRoot, modelFolder);
            }
        }
    }

    private static void CopyObjDependencyTree(string sourcePath, string modelFolder)
    {
        string sourceRoot = Path.GetDirectoryName(sourcePath)!;
        string externalFolder = "_obj_dependencies";
        while (Directory.Exists(Path.Combine(sourceRoot, externalFolder)) || File.Exists(Path.Combine(sourceRoot, externalFolder)))
            externalFolder += "_";

        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();

        string TargetFor(string source)
        {
            if (targets.TryGetValue(source, out string? target))
                return target;

            string relative = Path.GetRelativePath(sourceRoot, source);
            if (!IsPathUnderDirectory(source, sourceRoot))
            {
                // External files must not escape the isolated model folder or collide by basename.
                string directoryHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(Path.GetDirectoryName(source)!)));
                relative = Path.Combine(externalFolder, directoryHash, Path.GetFileName(source));
            }
            target = Path.Combine(modelFolder, relative);
            targets.Add(source, target);
            pending.Enqueue(source);
            return target;
        }

        TargetFor(sourcePath);
        while (pending.Count > 0)
        {
            string source = pending.Dequeue();
            if (!File.Exists(source))
                continue;
            string target = targets[source];
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target))
                File.Copy(source, target);
            if (IsTextureFile(source) && File.Exists(source + ".mcmeta"))
                TargetFor(source + ".mcmeta");

            string extension = Path.GetExtension(source);
            bool isObj = extension.Equals(".obj", StringComparison.OrdinalIgnoreCase);
            if (!isObj && !extension.Equals(".mtl", StringComparison.OrdinalIgnoreCase))
                continue;

            string original = File.ReadAllText(source);
            string[] lines = original.Split('\n');
            for (int lineIndex = 0; lineIndex < lines.Length; lineIndex++)
            {
                string line = lines[lineIndex];
                var tokens = TokenizeObjDependencyLine(line);
                if (tokens.Count < 2)
                    continue;
                string directive = tokens[0].Value.ToLowerInvariant();
                if (isObj ? directive != "mtllib" :
                    !(directive.StartsWith("map_", StringComparison.Ordinal) || directive is "bump" or "disp" or "decal" or "refl" or "norm"))
                    continue;

                int first = isObj ? 1 : FindMtlTexturePath(tokens);
                if (first < 0 || first >= tokens.Count)
                    continue;
                var replacements = new List<(int Start, int Length, string Value)>();
                while (first < tokens.Count)
                {
                    int last = tokens.Count - 1;
                    string reference = string.Join(" ", tokens.Skip(first).Select(t => t.Value));
                    // An existing full name wins over splitting an unquoted name containing spaces.
                    if (isObj)
                    {
                        while (last > first && ResolveDependencyPath(Path.GetDirectoryName(source)!, reference) == null)
                        {
                            last--;
                            reference = string.Join(" ", tokens.Skip(first).Take(last - first + 1).Select(t => t.Value));
                        }
                    }
                    try
                    {
                        string dependency = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(source)!, reference.Replace('\\', '/')));
                        string dependencyTarget = TargetFor(dependency);
                        string rewritten = Path.GetRelativePath(Path.GetDirectoryName(target)!, dependencyTarget).Replace('\\', '/');
                        if (rewritten != reference.Replace('\\', '/'))
                        {
                            if (rewritten.Any(char.IsWhiteSpace) || rewritten.Contains('#'))
                                rewritten = "\"" + rewritten + "\"";
                            replacements.Add((tokens[first].Start, tokens[last].End - tokens[first].Start, rewritten));
                        }
                    }
                    catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                    {
                        // Ignore malformed references just as the other dependency collectors do.
                    }
                    first = last + 1;
                }
                foreach (var replacement in replacements.AsEnumerable().Reverse())
                    line = line.Remove(replacement.Start, replacement.Length).Insert(replacement.Start, replacement.Value);
                lines[lineIndex] = line;
            }

            string rewrittenText = string.Join("\n", lines);
            // Repair original copies, but never replace an independently edited project asset.
            if (rewrittenText != original && File.ReadAllText(target) == original)
                File.WriteAllText(target, rewrittenText);
        }
    }

    private static List<(string Value, int Start, int End)> TokenizeObjDependencyLine(string line)
    {
        var tokens = new List<(string Value, int Start, int End)>();
        for (int i = 0; i < line.Length;)
        {
            if (char.IsWhiteSpace(line[i])) { i++; continue; }
            if (line[i] == '#') break;
            int start = i;
            char quote = '\0';
            var value = new System.Text.StringBuilder();
            while (i < line.Length)
            {
                char c = line[i];
                if (quote == '\0' && (char.IsWhiteSpace(c) || c == '#')) break;
                if (c == quote) quote = '\0';
                else if (quote == '\0' && i == start && c is '\"' or '\'') quote = c;
                else value.Append(c);
                i++;
            }
            tokens.Add((value.ToString(), start, i));
        }
        return tokens;
    }

    private static int FindMtlTexturePath(List<(string Value, int Start, int End)> tokens)
    {
        int i = 1;
        while (i < tokens.Count && tokens[i].Value.StartsWith('-'))
        {
            string option = tokens[i++].Value.ToLowerInvariant();
            if (option is "-o" or "-s" or "-t")
            {
                int count = 0;
                while (i < tokens.Count && count < 3 && double.TryParse(tokens[i].Value,
                           System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                { i++; count++; }
                if (count == 0) return -1;
            }
            else if (option == "-mm") i += 2;
            else if (option is "-blendu" or "-blendv" or "-boost" or "-bm" or "-cc" or "-clamp" or
                     "-imfchan" or "-texres" or "-type" or "-colorspace") i++;
            else return -1;
        }
        return i;
    }

    private static HashSet<string> CollectModelDependencyFiles(string rootFile)
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Queue<string>();
        pending.Enqueue(Path.GetFullPath(rootFile));

        while (pending.Count > 0)
        {
            string current = pending.Dequeue();
            if (!File.Exists(current))
                continue;
            if (!files.Add(current))
                continue;

            string ext = Path.GetExtension(current).ToLowerInvariant();
            string currentDir = Path.GetDirectoryName(current) ?? string.Empty;
            if (IsTextureFile(current) && File.Exists(current + ".mcmeta"))
                pending.Enqueue(current + ".mcmeta");

            if (ext is ".miobject" or ".miproject")
            {
                foreach (string dep in GetMiObjectDependencies(current, currentDir))
                    if (!files.Contains(dep))
                        pending.Enqueue(dep);
            }
            else if (ext == ".mimodel")
            {
                foreach (string dep in GetMiModelDependencies(current, currentDir))
                    if (!files.Contains(dep))
                        pending.Enqueue(dep);
            }
            else if (ext == ".json")
            {
                try
                {
                    var document = core.mdl.BlockModelLoader.ReadDocument(current, _ => { });
                    var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    core.mdl.BlockModelLoader.RewriteTextures(document, reference =>
                    {
                        if (File.Exists(reference)) textures.Add(Path.GetFullPath(reference));
                        return reference;
                    });
                    foreach (string texture in textures)
                        if (!files.Contains(texture))
                            pending.Enqueue(texture);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or
                                           InvalidOperationException or ArgumentException or NotSupportedException)
                {
                    // Invalid block JSON is still copied, but has no discoverable texture dependencies.
                }
            }
        }

        return files;
    }

    private static IEnumerable<string> GetMiObjectDependencies(string miObjectPath, string baseDir)
    {
        MiObject? miObject;
        try
        {
            miObject = JsonSerializer.Deserialize(
                MineImatorLoader.EscapeJsonControlCharacters(File.ReadAllText(miObjectPath)), AppJsonContext.Default.MiObject);
        }
        catch
        {
            yield break;
        }

        if (miObject == null)
            yield break;

        var resourceMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (miObject.Resources != null)
        {
            foreach (var resource in miObject.Resources)
            {
                if (string.IsNullOrWhiteSpace(resource?.Id) || string.IsNullOrWhiteSpace(resource.Filename))
                    continue;
                resourceMap[resource.Id] = resource.Filename;

                string? filenamePath = ResolveDependencyPath(baseDir, resource.Filename);
                if (filenamePath != null)
                    yield return filenamePath;
                foreach (string cacheReference in core.mdl.MeshCacheData.CacheCandidates(resource.Filename))
                    if (ResolveDependencyPath(baseDir, cacheReference) is { } cachePath)
                        yield return cachePath;
            }
        }

        if (miObject.Templates == null)
            yield break;

        foreach (var template in miObject.Templates)
        {
            foreach (string reference in EnumerateTemplateFileRefs(template))
            {
                string resolvedRef = resourceMap.TryGetValue(reference, out var mapped)
                    ? mapped
                    : reference;
                string? depPath = ResolveDependencyPath(baseDir, resolvedRef);
                if (depPath != null)
                    yield return depPath;
            }
        }
    }

    private static IEnumerable<string> EnumerateTemplateFileRefs(MiTemplate template)
    {
        if (template == null)
            yield break;

        if (!string.IsNullOrWhiteSpace(template.Scenery))
            yield return template.Scenery;
        if (!string.IsNullOrWhiteSpace(template.Model))
            yield return template.Model;
        if (!string.IsNullOrWhiteSpace(template.ModelTex))
            yield return template.ModelTex;
        if (!string.IsNullOrWhiteSpace(template.ModelTexMaterial))
            yield return template.ModelTexMaterial;
        if (!string.IsNullOrWhiteSpace(template.ModelTexNormal))
            yield return template.ModelTexNormal;
    }

    private static IEnumerable<string> GetMiModelDependencies(string miModelPath, string baseDir)
    {
        MiModel? model;
        try
        {
            model = JsonSerializer.Deserialize(
                MineImatorLoader.EscapeJsonControlCharacters(File.ReadAllText(miModelPath)), AppJsonContext.Default.MiModel);
        }
        catch
        {
            yield break;
        }

        if (model == null)
            yield break;

        foreach (string reference in EnumerateMiModelFileRefs(model))
        {
            string? depPath = ResolveDependencyPath(baseDir, reference);
            if (depPath != null)
                yield return depPath;
        }
    }

    private static IEnumerable<string> EnumerateMiModelFileRefs(MiModel model)
    {
        if (!string.IsNullOrWhiteSpace(model.Texture))
            yield return model.Texture;
        if (!string.IsNullOrWhiteSpace(model.TextureMaterial))
            yield return model.TextureMaterial;
        if (!string.IsNullOrWhiteSpace(model.TextureNormal))
            yield return model.TextureNormal;

        if (model.Textures != null)
        {
            foreach (var kv in model.Textures)
            {
                if (!string.IsNullOrWhiteSpace(kv.Value))
                    yield return kv.Value;
            }
        }

        if (model.Parts != null)
        {
            foreach (string partRef in EnumeratePartFileRefs(model.Parts))
                yield return partRef;
        }
    }

    private static IEnumerable<string> EnumeratePartFileRefs(IEnumerable<MiPart> parts)
    {
        foreach (var part in parts)
        {
            if (!string.IsNullOrWhiteSpace(part.Texture))
                yield return part.Texture;
            if (!string.IsNullOrWhiteSpace(part.TextureMaterial))
                yield return part.TextureMaterial;
            if (!string.IsNullOrWhiteSpace(part.TextureNormal))
                yield return part.TextureNormal;

            if (part.Textures != null)
            {
                foreach (var kv in part.Textures)
                {
                    if (!string.IsNullOrWhiteSpace(kv.Value))
                        yield return kv.Value;
                }
            }

            if (part.Shapes != null)
            {
                foreach (var shape in part.Shapes)
                {
                    if (!string.IsNullOrWhiteSpace(shape.Texture))
                        yield return shape.Texture;
                    if (!string.IsNullOrWhiteSpace(shape.TextureMaterial))
                        yield return shape.TextureMaterial;
                    if (!string.IsNullOrWhiteSpace(shape.TextureNormal))
                        yield return shape.TextureNormal;
                }
            }

            if (part.Parts is { Count: > 0 })
            {
                foreach (string nestedRef in EnumeratePartFileRefs(part.Parts))
                    yield return nestedRef;
            }
        }
    }

    private static string? ResolveDependencyPath(string baseDir, string pathRef)
    {
        if (string.IsNullOrWhiteSpace(pathRef))
            return null;

        try
        {
            string resolved = Path.IsPathRooted(pathRef)
                ? Path.GetFullPath(pathRef)
                : Path.GetFullPath(Path.Combine(baseDir, pathRef));
            return File.Exists(resolved) ? resolved : null;
        }
        catch
        {
            return null;
        }
    }

    private static void CopyDependencyFileIntoFolder(string sourceFile, string sourceRoot, string modelFolder)
    {
        string relativePath;
        try
        {
            relativePath = Path.GetRelativePath(sourceRoot, sourceFile);
        }
        catch
        {
            relativePath = Path.GetFileName(sourceFile);
        }

        if (string.IsNullOrWhiteSpace(relativePath) || relativePath.StartsWith(".."))
            relativePath = Path.GetFileName(sourceFile);

        string targetPath = Path.Combine(modelFolder, relativePath);
        string? targetDir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(targetDir))
            Directory.CreateDirectory(targetDir);

        if (!File.Exists(targetPath))
            File.Copy(sourceFile, targetPath, overwrite: false);
    }

    private static bool IsTextureFile(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".tga" or ".dds" or ".gif" or ".webp" or ".tiff";
    }

    private static string ResolveDefaultProjectRoot()
    {
        string basePath = Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;
        return Path.Combine(basePath, "Projects");
    }

    private static bool IsPathUnderDirectory(string path, string directory)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(directory))
            return false;

        string fullPath = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string fullDir = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return fullPath.StartsWith(fullDir + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(fullPath, fullDir, StringComparison.OrdinalIgnoreCase);
    }

    private static string GetAssetFolderName(ProjectAssetType assetType)
    {
        return assetType switch
        {
            ProjectAssetType.Image => "images",
            ProjectAssetType.Sound => "sounds",
            ProjectAssetType.Other => "other",
            _ => "other"
        };
    }

    private static string MakeUniqueFolderName(string rootDirectory, string baseName)
    {
        string safeName = MakeSafeName(baseName);
        string result = safeName;
        int index = 1;
        while (Directory.Exists(Path.Combine(rootDirectory, result)))
            result = safeName + "_" + index++;
        return result;
    }

    private static string MakeSafeName(string text)
    {
        string safeName = string.Concat(text.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim();
        if (string.IsNullOrWhiteSpace(safeName))
            safeName = "UntitledProject";
        return safeName;
    }

    private static void CopyDirectory(string sourceDir, string destinationDir)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (string filePath in Directory.GetFiles(sourceDir))
        {
            string destinationFile = Path.Combine(destinationDir, Path.GetFileName(filePath));
            File.Copy(filePath, destinationFile, overwrite: true);
        }

        foreach (string subDirectory in Directory.GetDirectories(sourceDir))
        {
            string destinationSubDirectory = Path.Combine(destinationDir, Path.GetFileName(subDirectory));
            CopyDirectory(subDirectory, destinationSubDirectory);
        }
    }

    private string MakeUniqueRelativePath(string relativePath)
    {
        string fullPath = Path.Combine(ProjectFolder, relativePath);
        if (!File.Exists(fullPath))
            return relativePath;

        string dir = Path.GetDirectoryName(relativePath) ?? string.Empty;
        string fileName = Path.GetFileNameWithoutExtension(relativePath);
        string ext = Path.GetExtension(relativePath);
        int index = 1;

        string candidate;
        do
        {
            candidate = Path.Combine(dir, fileName + "_" + index + ext);
            index++;
        } while (File.Exists(Path.Combine(ProjectFolder, candidate)));

        return candidate;
    }

    private static string MakeUniqueFilePath(string filePath)
    {
        if (!File.Exists(filePath))
            return filePath;

        string directory = Path.GetDirectoryName(filePath) ?? ".";
        string fileName = Path.GetFileNameWithoutExtension(filePath);
        string extension = Path.GetExtension(filePath);

        int index = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(directory, fileName + "_" + index + extension);
            index++;
        } while (File.Exists(candidate));

        return candidate;
    }
}
