using LedCube.App.Settings;
using LedCube.Core.Visualization.Builder;

namespace LedCube.App.VisualizerBuilder;

public sealed record SavedVisualizerInfo(string Name, string Path, string Id)
{
    public override string ToString() => Name;
}

public sealed class JsonVisualizerDefinitionStore
{
    private readonly string _directory;

    public JsonVisualizerDefinitionStore(string? directory = null)
    {
        _directory = Path.GetFullPath(directory ?? Path.Combine(
            Path.GetDirectoryName(JsonApplicationSettingsStore.GetDefaultPath())!, "visualizers"));
    }

    public string DirectoryPath => _directory;

    public async Task<IReadOnlyList<SavedVisualizerInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_directory)) return [];
        var result = new List<SavedVisualizerInfo>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(_directory, "*.json").Order(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
                    var definition = await LoadAsync(path, cancellationToken).ConfigureAwait(false);
                    result.Add(new SavedVisualizerInfo(definition.Name, path, definition.Id));
                }
                catch (VisualizerDefinitionException) { }
                catch (IOException) { }
            }
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        return result;
    }

    public async Task<VisualizerDefinition> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        EnsureManagedPath(path);
        try
        {
            var json = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var definition = VisualizerDefinitionSerializer.Deserialize(json);
            VisualizerDefinitionValidator.ThrowIfInvalid(definition);
            return definition;
        }
        catch (VisualizerDefinitionException) { throw; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new VisualizerDefinitionException($"Could not open '{Path.GetFileName(path)}': {exception.Message}", exception);
        }
    }

    public async Task DeleteAsync(SavedVisualizerInfo saved)
    {
        EnsureManagedPath(saved.Path);
        var file = new FileInfo(saved.Path);
        if (!file.Exists || file.LinkTarget is not null || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The saved visualizer is no longer a regular file.");
        for (var dir = file.Directory; dir is not null; dir = dir.Parent)
            if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint))
                throw new IOException("Cannot delete through a linked directory.");

        var json = await File.ReadAllTextAsync(file.FullName).ConfigureAwait(false);
        using var parsed = System.Text.Json.JsonDocument.Parse(json);
        var root = parsed.RootElement;
        if (!root.TryGetProperty("id", out var id) || id.GetString() != saved.Id ||
            !root.TryGetProperty("name", out var name) || name.GetString() != saved.Name ||
            !root.TryGetProperty("layers", out _) || !root.TryGetProperty("schemaVersion", out _))
            throw new IOException("The saved visualizer's identity has changed.");
        VisualizerDefinitionValidator.ThrowIfInvalid(VisualizerDefinitionSerializer.Deserialize(json));
        file.Delete();
    }

    public async Task<string> SaveAsync(VisualizerDefinition definition, string? existingPath = null,
        CancellationToken cancellationToken = default)
    {
        if (existingPath is null)
            return await SaveAsAsync(definition, definition.Name, false, cancellationToken).ConfigureAwait(false);
        VisualizerDefinitionValidator.ThrowIfInvalid(definition);
        Directory.CreateDirectory(_directory);
        var path = existingPath;
        EnsureManagedPath(path);
        if ((await LoadAsync(path, cancellationToken).ConfigureAwait(false)).Id != definition.Id)
            throw new IOException("The saved visualizer has been replaced.");
        return await WriteAsync(definition, path, true, cancellationToken, requireExisting: true).ConfigureAwait(false);
    }

    public async Task<string> SaveAsAsync(VisualizerDefinition definition, string name, bool overwrite,
        CancellationToken cancellationToken = default)
    {
        VisualizerDefinitionValidator.ThrowIfInvalid(definition);
        Directory.CreateDirectory(_directory);
        var path = PathForName(name);
        if (File.Exists(path) && !overwrite)
            throw new VisualizerFileExistsException(Path.GetFileName(path));
        return await WriteAsync(definition, path, overwrite, cancellationToken).ConfigureAwait(false);
    }

    public string PathForName(string name)
    {
        var slug = string.Concat(name.Trim().Select(character =>
            char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : '-')).Trim('-');
        if (string.IsNullOrWhiteSpace(slug)) slug = "visualizer";
        return Path.Combine(_directory, $"{slug}.json");
    }

    private static async Task<string> WriteAsync(VisualizerDefinition definition, string path, bool overwrite,
        CancellationToken cancellationToken, bool requireExisting = false)
    {
        var temporaryPath = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, VisualizerDefinitionSerializer.Serialize(definition), cancellationToken)
                .ConfigureAwait(false);
            if (requireExisting) File.Replace(temporaryPath, path, null);
            else File.Move(temporaryPath, path, overwrite);
            return path;
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    private void EnsureManagedPath(string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_directory));
        var fullPath = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!string.Equals(Path.GetDirectoryName(fullPath), root, comparison) ||
            !string.Equals(Path.GetExtension(fullPath), ".json", comparison) ||
            !string.Equals(fullPath, path, comparison))
            throw new VisualizerDefinitionException("Visualizer files must be inside the application's visualizers directory.");
    }
}

public sealed class VisualizerFileExistsException(string fileName)
    : IOException($"A visualizer named '{fileName}' already exists.")
{
    public string FileName { get; } = fileName;
}
