namespace BobTag.Models;

/// <summary>
/// Metadata read from one MP3 file in an uploaded batch.
/// </summary>
public class TrackInfo
{
    /// <summary>Name of the file as stored in the batch folder.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Track number for display/editing; empty when the tag has none.</summary>
    public string TrackNumber { get; set; } = "";

    public string Title { get; set; } = "";

    /// <summary>Band name. Read from Artist, falling back to Album Artist if Artist is empty.</summary>
    public string Artist { get; set; } = "";

    public string Album { get; set; } = "";

    /// <summary>Playing time in milliseconds, used to sanity-check online lookups.</summary>
    public int DurationMs { get; set; }

    public bool HasPicture { get; set; }

    /// <summary>Hash of the embedded picture bytes, used to find the most common album art.</summary>
    public string? PictureHash { get; set; }

    /// <summary>Set when the file could not be read as an MP3.</summary>
    public string? Error { get; set; }

    /// <summary>Numeric track number used for sorting; 0 means none.</summary>
    public uint TrackSort { get; set; }
}
