namespace BobTag.Services;

/// <summary>
/// Stores each uploaded batch of MP3s in its own temp folder, identified by a GUID.
/// Later phases write edited tags back to these files before returning them to the user.
/// </summary>
public class BatchStore
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    private readonly string _root;
    private readonly ILogger<BatchStore> _logger;
    private readonly System.Collections.Concurrent.ConcurrentBag<Guid> _createdBatches = [];

    public BatchStore(ILogger<BatchStore> logger)
    {
        _logger = logger;
        _root = Path.Combine(Path.GetTempPath(), "BobTag");
        Directory.CreateDirectory(_root);
    }

    /// <summary>
    /// Saves the MP3s among <paramref name="files"/> into a new batch folder.
    /// Returns the batch id, or null if no MP3 files were supplied.
    /// </summary>
    public async Task<Guid?> SaveAsync(IEnumerable<IFormFile> files, CancellationToken ct)
    {
        CleanupOldBatches();

        var id = Guid.NewGuid();
        var dir = BatchDir(id);
        Directory.CreateDirectory(dir);

        var saved = 0;
        foreach (var file in files)
        {
            var name = SanitiseFileName(file.FileName);
            if (file.Length == 0 || !name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
                continue;

            await using var stream = File.Create(UniquePath(dir, name));
            await file.CopyToAsync(stream, ct);
            saved++;
        }

        if (saved == 0)
        {
            Directory.Delete(dir, recursive: true);
            return null;
        }

        _createdBatches.Add(id);
        return id;
    }

    /// <summary>Full paths of the MP3s in a batch, or null if the batch doesn't exist.</summary>
    public IReadOnlyList<string>? GetMp3Paths(Guid id)
    {
        var dir = BatchDir(id);
        return Directory.Exists(dir) ? Directory.GetFiles(dir, "*.mp3") : null;
    }

    /// <summary>
    /// Full path of a single file in a batch, or null if it doesn't exist.
    /// Rejects anything that isn't a plain file name, so callers can't escape the batch folder.
    /// </summary>
    public string? GetFilePath(Guid id, string fileName)
    {
        if (string.IsNullOrEmpty(fileName) || Path.GetFileName(fileName) != fileName)
            return null;

        var path = Path.Combine(BatchDir(id), fileName);
        return File.Exists(path) ? path : null;
    }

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

    /// <summary>Deletes the batches uploaded while this app was running. Called when the app shuts down.</summary>
    public void DeleteCreatedBatches()
    {
        foreach (var id in _createdBatches)
            TryDelete(BatchDir(id));
    }

    private const string PendingFolder = "pending";

    private string BatchDir(Guid id) => Path.Combine(_root, id.ToString("N"));

    private static string SanitiseFileName(string fileName)
    {
        var name = Path.GetFileName(fileName);
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name;
    }

    private static string UniquePath(string dir, string name)
    {
        var path = Path.Combine(dir, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var n = 2; File.Exists(path); n++)
            path = Path.Combine(dir, $"{stem} ({n}){ext}");
        return path;
    }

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
