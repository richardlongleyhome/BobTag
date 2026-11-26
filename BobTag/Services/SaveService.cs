using BobTag.Models;

namespace BobTag.Services;

public record SavePlanItem(string OriginalName, string NewName, bool Renamed, bool TagsChanged);

/// <summary>What a save would do, shown to the user before saving.</summary>
public record SavePlan(
    string Folder,
    IReadOnlyList<SavePlanItem> Items,
    IReadOnlyList<string> Errors,
    string SaveFolderName,
    bool SaveFolderExists,
    string NumberedFolderName);

/// <param name="Reload">True when files on disk were changed, so the page should reload from disk.</param>
public record SaveResult(bool Success, string Message, IReadOnlyList<string> Failures, bool Reload = false);

/// <summary>
/// Saves edited tags, either as edited copies in a "BobTag" subfolder of the album's folder, or by overwriting
/// (and renaming) the original files.
/// </summary>
public class SaveService(BatchStore store, ILogger<SaveService> logger)
{
    public const string SaveFolderBaseName = "BobTag";

    private record PreparedTrack(string OriginalPath, string OriginalName, string NewName, DesiredTags Tags, bool TagsChanged)
    {
        public bool Renamed => !string.Equals(OriginalName, NewName, StringComparison.Ordinal);
    }

    public SavePlan Plan(Guid batch, SaveRequest request, SaveMode mode)
    {
        var (folder, tracks, errors) = Prepare(batch, request, mode);

        var items = tracks
            .Where(t => mode == SaveMode.Folder || t.Renamed || t.TagsChanged)
            .Select(t => new SavePlanItem(t.OriginalName, t.NewName, t.Renamed, t.TagsChanged))
            .ToList();

        var saveFolder = Path.Combine(folder, SaveFolderBaseName);
        return new SavePlan(folder, items, errors, SaveFolderBaseName, Exists(saveFolder),
            Path.GetFileName(NextNumberedFolderPath(folder)));
    }

    public SaveResult Save(Guid batch, SaveRequest request, SaveMode mode, FolderChoice folderChoice)
    {
        var (folder, tracks, errors) = Prepare(batch, request, mode);
        if (errors.Count > 0)
            return new SaveResult(false, "Nothing was saved.", errors);

        return mode == SaveMode.Folder
            ? SaveToFolder(batch, folder, tracks, folderChoice)
            : Overwrite(batch, folder, tracks);
    }

    // ---- Save to folder --------------------------------------------------------------------------------

    private SaveResult SaveToFolder(Guid batch, string folder, List<PreparedTrack> tracks, FolderChoice folderChoice)
    {
        var target = Path.Combine(folder, SaveFolderBaseName);
        if (folderChoice == FolderChoice.Numbered || (folderChoice == FolderChoice.New && Exists(target)))
            target = NextNumberedFolderPath(folder);

        var work = store.CreateWorkFolder(batch);
        try
        {
            // Make all the edited copies first, so a failure part-way leaves the save folder untouched.
            var copies = new List<(string Copy, string Name)>();
            foreach (var track in tracks)
            {
                var copy = Path.Combine(work, track.NewName);
                File.Copy(track.OriginalPath, copy);
                TagWriter.Apply(copy, track.Tags);
                copies.Add((copy, track.NewName));
            }

            // Replacing: remove the MP3s from the previous save (anything else in the folder is left alone).
            Directory.CreateDirectory(target);
            if (folderChoice == FolderChoice.Replace)
            {
                foreach (var old in Directory.EnumerateFiles(target, "*.mp3"))
                    RetryWhileLocked(() => File.Delete(old));
            }

            foreach (var (copy, name) in copies)
                File.Move(copy, Path.Combine(target, name), overwrite: true);

            var manifest = store.GetManifest(batch)!;
            manifest.LastSavedPath = target;
            store.SaveManifest(batch, manifest);

            return new SaveResult(true, $"Saved {tracks.Count} track{(tracks.Count == 1 ? "" : "s")} to the {Path.GetFileName(target)} folder in {folder}.", []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
        {
            logger.LogWarning(ex, "Save to folder failed");
            var reason = ex is IOException io && IsLocked(io)
                ? "Another program had one of the files open (for example a music player or Explorer's preview). Please try again."
                : ex.Message;
            return new SaveResult(false, $"The tracks could not be saved to the {Path.GetFileName(target)} folder.", [reason]);
        }
        finally
        {
            store.DeleteWorkFolder(work);
        }
    }

    private static bool Exists(string path) => Directory.Exists(path) || File.Exists(path);

    private static string NextNumberedFolderPath(string folder)
    {
        for (var n = 2; ; n++)
        {
            var path = Path.Combine(folder, $"{SaveFolderBaseName}({n})");
            if (!Exists(path))
                return path;
        }
    }

    // ---- Overwrite -------------------------------------------------------------------------------------

    private SaveResult Overwrite(Guid batch, string folder, List<PreparedTrack> tracks)
    {
        var failures = new List<string>();
        var failed = new HashSet<PreparedTrack>();
        var updated = 0;

        // 1. Rewrite tags. Each file is edited as a temporary copy, then swapped in, so a failure part-way
        //    through can never leave a half-written original.
        foreach (var track in tracks.Where(t => t.TagsChanged))
        {
            var temp = Path.Combine(folder, $".bobtag-{Guid.NewGuid():N}.mp3");
            try
            {
                File.Copy(track.OriginalPath, temp);
                TagWriter.Apply(temp, track.Tags);
                RetryWhileLocked(() => File.Replace(temp, track.OriginalPath, destinationBackupFileName: null));
                updated++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TagLib.CorruptFileException or TagLib.UnsupportedFormatException)
            {
                TryDeleteFile(temp);
                failures.Add(LeftUnchanged(track.OriginalName, ex));
                failed.Add(track);
            }
        }

        // 2. Rename, via temporary names first, so swaps (a→b, b→a) and case-only changes work.
        var renames = new List<(PreparedTrack Track, string TempPath)>();
        foreach (var track in tracks.Where(t => t.Renamed && !failed.Contains(t)))
        {
            var temp = Path.Combine(folder, $".bobtag-{Guid.NewGuid():N}.mp3");
            try
            {
                RetryWhileLocked(() => File.Move(track.OriginalPath, temp));
                renames.Add((track, temp));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failures.Add(NotRenamed(track.OriginalName, track.NewName, track.TagsChanged, ex));
            }
        }

        var manifest = store.GetManifest(batch)!;
        var renamed = 0;
        foreach (var (track, temp) in renames)
        {
            var finalPath = Path.Combine(folder, track.NewName);
            try
            {
                RetryWhileLocked(() => File.Move(temp, finalPath));
                renamed++;
                var entry = manifest.Files.First(f => f.Path == track.OriginalPath);
                entry.Name = track.NewName;
                entry.Path = finalPath;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Put it back under its old name.
                try { RetryWhileLocked(() => File.Move(temp, track.OriginalPath)); } catch (Exception) { /* reported below */ }
                failures.Add(NotRenamed(track.OriginalName, track.NewName, track.TagsChanged, ex));
            }
        }
        store.SaveManifest(batch, manifest);

        var parts = new List<string>();
        if (updated > 0) parts.Add($"updated {updated} file{(updated == 1 ? "" : "s")}");
        if (renamed > 0) parts.Add($"renamed {renamed}");
        var message = parts.Count == 0 ? "No files were changed." : "Saved: " + string.Join(", ", parts) + ".";
        return new SaveResult(failures.Count == 0, message, failures, Reload: true);
    }

    // ---- Preparation and checks ------------------------------------------------------------------------

    private (string Folder, List<PreparedTrack> Tracks, List<string> Errors) Prepare(Guid batch, SaveRequest request, SaveMode mode)
    {
        var errors = new List<string>();
        var manifest = store.GetManifest(batch);
        if (manifest is null)
            return ("", [], ["These tracks are no longer loaded. Please load them again."]);

        var tracks = new List<PreparedTrack>();
        foreach (var edit in request.Tracks)
        {
            var originalName = edit.OriginalFileName ?? "";
            var path = store.GetFilePath(batch, originalName);
            if (path is null)
            {
                errors.Add($"{originalName} can no longer be found in {manifest.Folder}.");
                continue;
            }

            var newName = NormaliseFileName(edit.FileName, out var nameError);
            if (nameError is not null)
            {
                errors.Add($"{originalName}: {nameError}");
                continue;
            }

            var numberText = (edit.TrackNumber ?? "").Trim();
            uint number = 0;
            if (numberText.Length > 0 && !uint.TryParse(numberText, out number))
            {
                errors.Add($"{originalName}: the track number \"{numberText}\" isn't a number.");
                continue;
            }

            var tags = new DesiredTags(
                (edit.Title ?? "").Trim(),
                (edit.Artist ?? "").Trim(),
                (edit.Album ?? "").Trim(),
                number,
                ResolvePicture(batch, edit.ImageRef, originalName));

            bool changed;
            try
            {
                changed = TagWriter.Differs(path, tags);
            }
            catch (Exception ex) when (ex is TagLib.CorruptFileException or TagLib.UnsupportedFormatException or IOException)
            {
                errors.Add($"{originalName} could not be read: {ex.Message}");
                continue;
            }

            tracks.Add(new PreparedTrack(path, Path.GetFileName(path), newName, tags, changed));
        }

        foreach (var group in tracks.GroupBy(t => t.NewName, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            errors.Add($"More than one track would be called \"{group.Key}\".");

        if (mode == SaveMode.Overwrite)
        {
            // Don't rename over a file in the folder that isn't one of this album's tracks.
            var albumFiles = new HashSet<string>(manifest.Files.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var track in tracks.Where(t => t.Renamed && !albumFiles.Contains(t.NewName)))
            {
                if (File.Exists(Path.Combine(manifest.Folder, track.NewName)))
                    errors.Add($"{track.OriginalName} can't be renamed to \"{track.NewName}\": a different file with that name is already in the folder.");
            }
        }

        return (manifest.Folder, tracks, errors);
    }

    /// <summary>Checks a filename typed by the user; adds ".mp3" if it has no extension.</summary>
    private static string NormaliseFileName(string? fileName, out string? error)
    {
        error = null;
        var name = (fileName ?? "").Trim();
        if (name.Length == 0)
        {
            error = "the filename is empty.";
            return name;
        }

        var bad = name.Where(c => Path.GetInvalidFileNameChars().Contains(c)).Distinct().ToArray();
        if (bad.Length > 0)
        {
            error = $"the filename \"{name}\" contains characters Windows doesn't allow ({string.Join(" ", bad)}).";
            return name;
        }

        if (!name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase))
            name += ".mp3";
        if (name.TrimEnd('.', ' ') != name || name.StartsWith('.'))
            error = $"the filename \"{name}\" isn't valid.";
        return name;
    }

    private PictureData? ResolvePicture(Guid batch, string? imageRef, string ownFileName)
    {
        if (string.IsNullOrEmpty(imageRef))
            return null;

        if (imageRef.StartsWith("pending:", StringComparison.Ordinal)
            && Guid.TryParseExact(imageRef["pending:".Length..], "N", out var id)
            && store.GetPendingImagePath(batch, id) is { } pendingPath)
        {
            return new PictureData(File.ReadAllBytes(pendingPath), "image/jpeg");
        }

        if (imageRef.StartsWith("track:", StringComparison.Ordinal))
        {
            var source = imageRef["track:".Length..];
            if (string.Equals(source, ownFileName, StringComparison.OrdinalIgnoreCase))
                return null; // its own picture: unchanged
            if (store.GetFilePath(batch, source) is { } sourcePath && TagReader.ReadPicture(sourcePath) is { } picture)
                return new PictureData(picture.Data, picture.MimeType);
        }

        return null;
    }

    // ---- Locked files ----------------------------------------------------------------------------------

    // Waits between attempts when a file is briefly locked (typically antivirus or Windows Search scanning a file
    // that was just read). About 3 seconds in total before giving up.
    private static readonly int[] LockRetryDelaysMs = [200, 400, 600, 800, 1000];

    /// <summary>Runs a file operation, retrying for a few seconds if the file is locked by another program.</summary>
    private static void RetryWhileLocked(Action operation)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                operation();
                return;
            }
            catch (IOException ex) when (attempt < LockRetryDelaysMs.Length && IsLocked(ex))
            {
                Thread.Sleep(LockRetryDelaysMs[attempt]);
            }
        }
    }

    /// <summary>True for "in use by another process" style errors, which may clear on their own.</summary>
    private static bool IsLocked(IOException ex) =>
        (ex.HResult & 0xFFFF) is 32 /* sharing violation */ or 33 /* lock violation */ or 1175 /* unable to remove replaced file */
                                 or 1176 /* unable to move replacement */ or 1177 /* unable to move replacement (2) */;

    private static string LeftUnchanged(string name, Exception ex) => ex switch
    {
        IOException io when IsLocked(io) =>
            $"{name} was left unchanged: another program had it open (for example a music player, Explorer's preview, " +
            "or antivirus checking it). Click Overwrite Files again to retry.",
        UnauthorizedAccessException =>
            $"{name} was left unchanged: Windows denied access to it (it may be read-only).",
        _ => $"{name} was left unchanged: {ex.Message}",
    };

    private static string NotRenamed(string name, string newName, bool tagsUpdated, Exception ex)
    {
        var start = tagsUpdated ? $"{name} was updated but not renamed to \"{newName}\"" : $"{name} was not renamed to \"{newName}\"";
        return ex switch
        {
            IOException io when IsLocked(io) =>
                $"{start}: another program had it open. Click Overwrite Files again to retry.",
            UnauthorizedAccessException => $"{start}: Windows denied access to it.",
            _ => $"{start}: {ex.Message}",
        };
    }

    private static void TryDeleteFile(string path)
    {
        try { File.Delete(path); } catch (Exception) { /* best effort */ }
    }
}
