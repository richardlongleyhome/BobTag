using TagLib;

namespace BobTag.Services;

public record PictureData(byte[] Data, string MimeType);

/// <summary>The tags to write to one file. A null <see cref="Picture"/> leaves the picture unchanged.</summary>
public record DesiredTags(string Title, string Artist, string Album, uint Track, PictureData? Picture);

/// <summary>
/// Writes tags with TagLib#: ID3v2.3 in Unicode (best compatibility with Windows and players, and handles
/// Japanese/Korean). The old ID3v1 tag, which can't store non-Latin text, is removed.
/// The band name goes into both Artist and Album Artist.
/// </summary>
public static class TagWriter
{
    static TagWriter()
    {
        TagLib.Id3v2.Tag.DefaultVersion = 3;
        TagLib.Id3v2.Tag.ForceDefaultVersion = true;
        TagLib.Id3v2.Tag.DefaultEncoding = StringType.UTF16;
    }

    /// <summary>True if writing <paramref name="desired"/> would change the file's tags.</summary>
    public static bool Differs(string path, DesiredTags desired)
    {
        using var file = TagLib.File.Create(path);
        var tag = file.Tag;

        if ((tag.Title ?? "") != desired.Title
            || (tag.JoinedPerformers ?? "") != desired.Artist
            || (tag.JoinedAlbumArtists ?? "") != desired.Artist
            || (tag.Album ?? "") != desired.Album
            || tag.Track != desired.Track)
            return true;

        if (desired.Picture is null)
            return false;

        var current = tag.Pictures.FirstOrDefault(p => p.Type == PictureType.FrontCover) ?? tag.Pictures.FirstOrDefault();
        return current is null || !current.Data.Data.AsSpan().SequenceEqual(desired.Picture.Data);
    }

    public static void Apply(string path, DesiredTags desired)
    {
        using var file = TagLib.File.Create(path);
        file.RemoveTags(TagTypes.Id3v1);

        var tag = (TagLib.Id3v2.Tag)file.GetTag(TagTypes.Id3v2, create: true);
        tag.Title = NullIfEmpty(desired.Title);
        tag.Performers = ToArray(desired.Artist);
        tag.AlbumArtists = ToArray(desired.Artist);
        tag.Album = NullIfEmpty(desired.Album);
        tag.Track = desired.Track;

        if (desired.Picture is not null)
        {
            tag.Pictures =
            [
                new Picture(new ByteVector(desired.Picture.Data))
                {
                    Type = PictureType.FrontCover,
                    MimeType = desired.Picture.MimeType,
                },
            ];
        }

        file.Save();
    }

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static string[] ToArray(string value) => value.Length == 0 ? [] : [value];
}
