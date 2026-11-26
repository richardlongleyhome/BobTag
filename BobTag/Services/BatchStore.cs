using System.Collections.Concurrent;
using System.Text.Json;

namespace BobTag.Services;

/// <summary>One loaded album: where its files are, plus BobTag's working folder for it.</summary>
public class BatchManifest
{
    /// <summary>The folder the MP3s are in (saves go here).</summary>
    public string Folder { get; set; } = "";

    public List<BatchFile> Files { get; set; } = [];

    /// <summary>The folder this album was most recently saved to, for "Show in folder".</summary>
    public string? LastSavedPath { get; set; }
}

public class BatchFile
{
    /// <summary>File name, used as the track's key on the page.</summary>
    public string Name { get; set; } = "";

    /// <summary>Full path of the original file.</summary>
    public string Path { get; set; } = "";
}

/// <summary>
/// Keeps track of each loaded album ("batch"). The MP3s stay where they are; each batch has a working folder,
/// <c>%TEMP%\BobTag\&lt;batch id&gt;\</c>, holding a manifest of the files' locations, replacement images and
/// temporary files used while saving.
/// </summary>
public class BatchStore
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    private const string ManifestFile = "manifest.json";
    private const string PendingFolder = "pending";

    private readonly string _root;
    private readonly ILogger<BatchStore> _logger;
    private readonly ConcurrentBag<Guid> _createdBatches = [];

    public BatchStore(ILogger<BatchStore> logger)
    {
        _logger = logger;
        _root = Path.Combine(Path.GetTempPath(), "BobTag");
        Directory.CreateDirectory(_root);
    }

    /// <summary>Creates a batch for MP3 files that are all in one folder.</summary>
    public Guid Create(IReadOnlyList<string> paths)
    {
        CleanupOldBatches();

        var id = Guid.NewGuid();
        Directory.CreateDirectory(BatchDir(id));

        var manifest = new BatchManifest
        {
            Folder = Path.GetDirectoryName(paths[0]) ?? "",
            Files = paths.Select(p => new BatchFile { Name = Path.GetFileName(p), Path = p }).ToList(),
        };
        SaveManifest(id, manifest);

        _createdBatches.Add(id);
        return id;
    }

    public BatchManifest? GetManifest(Guid id)
    {
        var path = Path.Combine(BatchDir(id), ManifestFile);
        return File.Exists(path) ? JsonSerializer.Deserialize<BatchManifest>(File.ReadAllText(path)) : null;
    }

    public void SaveManifest(Guid id, BatchManifest manifest) =>
        File.WriteAllText(Path.Combine(BatchDir(id), ManifestFile), JsonSerializer.Serialize(manifest));

    /// <summary>Full paths of the batch's MP3s that still exist, or null if the batch doesn't exist.</summary>
    public IReadOnlyList<string>? GetMp3Paths(Guid id) =>
        GetManifest(id)?.Files.Select(f => f.Path).Where(File.Exists).ToList();

    /// <summary>Full path of one of the batch's files, by name, or null if unknown or missing.</summary>
    public string? GetFilePath(Guid id, string? fileName)
    {
        if (string.IsNullOrEmpty(fileName))
            return null;
        var file = GetManifest(id)?.Files.FirstOrDefault(f => string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase));
        return file is not null && File.Exists(file.Path) ? file.Path : null;
    }

    /// <summary>Creates an empty temporary folder inside the batch's working folder.</summary>
    public string CreateWorkFolder(Guid id)
    {
        var dir = Path.Combine(BatchDir(id), "work-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void DeleteWorkFolder(string dir) => TryDelete(dir);

    /// <summary>
    /// Stores a replacement image (already resized to JPEG by the browser) in the batch's pending folder.
    /// Returns its id, or null if the batch doesn't exist or the data isn't a JPEG.
    /// </summary>
    public async Task<Guid?> SavePendingImageAsync(Guid batch, IFormFile image, CancellationToken ct)
    {
        var dir = BatchDir(batch);
        if (!Directory.Exists(dir))
            return null;

        using var buffer = new MemoryStream();
        await image.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (bytes.Length < 3 || bytes[0] != 0xFF || bytes[1] != 0xD8 || bytes[2] != 0xFF)
            return null;

        var pendingDir = Path.Combine(dir, PendingFolder);
        Directory.CreateDirectory(pendingDir);

        var id = Guid.NewGuid();
        await File.WriteAllBytesAsync(Path.Combine(pendingDir, $"{id:N}.jpg"), bytes, ct);
        return id;
    }

    /// <summary>Full path of a pending replacement image, or null if it doesn't exist.</summary>
    public string? GetPendingImagePath(Guid batch, Guid imageId)
    {
        var path = Path.Combine(BatchDir(batch), PendingFolder, $"{imageId:N}.jpg");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Deletes the working folders of batches loaded while this app was running. Called at shutdown.</summary>
    public void DeleteCreatedBatches()
    {
        foreach (var id in _createdBatches)
            TryDelete(BatchDir(id));
    }

    private string BatchDir(Guid id) => Path.Combine(_root, id.ToString("N"));

    private void CleanupOldBatches()
    {
        foreach (var dir in Directory.GetDirectories(_root))
        {
            if (DateTime.UtcNow - Directory.GetCreationTimeUtc(dir) > MaxAge)
                TryDelete(dir);
        }
    }

    private void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Could not delete batch folder {Dir}", dir);
        }
    }
}
