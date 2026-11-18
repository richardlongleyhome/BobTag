using System.Security.Cryptography;
using BobTag.Models;
using TagLib;

namespace BobTag.Services;

/// <summary>
/// Reads MP3 metadata and embedded pictures using TagLib#.
/// </summary>
public static class TagReader
{
    public static TrackInfo Read(string path)
    {
        var info = new TrackInfo { FileName = Path.GetFileName(path) };

        try
        {
            using var file = TagLib.File.Create(path);
            var tag = file.Tag;

            info.TrackSort = tag.Track;
            info.TrackNumber = tag.Track > 0 ? tag.Track.ToString() : "";
            info.Title = tag.Title ?? "";
            info.Artist = FirstNonEmpty(tag.JoinedPerformers, tag.JoinedAlbumArtists);
            info.Album = tag.Album ?? "";
            info.DurationMs = (int)file.Properties.Duration.TotalMilliseconds;

            var picture = SelectPicture(tag.Pictures);
            if (picture is not null)
            {
                info.HasPicture = true;
                info.PictureHash = Convert.ToHexString(SHA256.HashData(picture.Data.Data));
            }
        }
        catch (Exception ex) when (ex is CorruptFileException or UnsupportedFormatException or IOException)
        {
            info.Error = $"Could not read tags: {ex.Message}";
        }

        return info;
    }

    /// <summary>Returns the embedded picture's bytes and MIME type, or null if there is none.</summary>
    public static (byte[] Data, string MimeType)? ReadPicture(string path)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            var picture = SelectPicture(file.Tag.Pictures);
            if (picture is null)
                return null;

            var mime = string.IsNullOrWhiteSpace(picture.MimeType) ? "image/jpeg" : picture.MimeType;
            return (picture.Data.Data, mime);
        }
        catch (Exception ex) when (ex is CorruptFileException or UnsupportedFormatException or IOException)
        {
            return null;
        }
    }

    /// <summary>Prefers the front cover; otherwise the first picture.</summary>
    private static IPicture? SelectPicture(IPicture[] pictures) =>
        pictures.FirstOrDefault(p => p.Type == PictureType.FrontCover) ?? pictures.FirstOrDefault();

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
