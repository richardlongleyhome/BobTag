namespace BobTag.Models;

/// <summary>The editor's form, as posted when saving. Field names match the inputs on the page.</summary>
public class SaveRequest
{
    public List<TrackEdit> Tracks { get; set; } = [];
}

public class TrackEdit
{
    /// <summary>The file's name when it was loaded (identifies the file).</summary>
    public string? OriginalFileName { get; set; }

    public string? TrackNumber { get; set; }
    public string? FileName { get; set; }
    public string? Title { get; set; }
    public string? Artist { get; set; }
    public string? Album { get; set; }

    /// <summary>"" = unchanged, "pending:{id}" = uploaded replacement, "track:{file}" = that track's embedded art.</summary>
    public string? ImageRef { get; set; }
}

public enum SaveMode
{
    Folder,
    Overwrite,
}

/// <summary>What to do when the BobTag save folder already exists.</summary>
public enum FolderChoice
{
    New,
    Replace,
    Numbered,
}
