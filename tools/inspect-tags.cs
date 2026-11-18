#:package TagLibSharp@2.3.0
// Test helper for checking what BobTag saved, independently of BobTag. Run with:
//   dotnet run tools\inspect-tags.cs inspect <folder|file.zip> <out.txt>
//       Writes (as UTF-8, so Japanese/Korean survive) each mp3's ID3v2 version, whether an ID3v1 tag is present,
//       title (and its text encoding), artist, album artist, album, track and picture size/type.
//   dotnet run tools\inspect-tags.cs addv1 <file.mp3>
//       Adds an ID3v1 tag, to test that saving removes it.
// Read <out.txt> with a UTF-8 aware tool; the console can garble non-Latin text.
using System.IO.Compression;
using System.Text;

if (args[0] == "addv1")
{
    using var f = TagLib.File.Create(args[1]);
    var v1 = f.GetTag(TagLib.TagTypes.Id3v1, true);
    v1.Title = "Old v1 title";
    f.Save();
    Console.WriteLine("added v1");
    return;
}

var sb = new StringBuilder();
var target = args[1];
string dir;
if (target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
{
    dir = Path.Combine(Path.GetTempPath(), "inspect-" + Guid.NewGuid().ToString("N"));
    using (var zip = ZipFile.OpenRead(target))
    {
        sb.AppendLine("zip entries: " + string.Join(" | ", zip.Entries.Select(e => e.FullName)));
    }
    ZipFile.ExtractToDirectory(target, dir, Encoding.UTF8);
}
else dir = target;

foreach (var path in Directory.GetFiles(dir, "*.mp3").Order())
{
    using var f = TagLib.File.Create(path);
    var v2 = (TagLib.Id3v2.Tag?)f.GetTag(TagLib.TagTypes.Id3v2, false);
    var hasV1 = f.TagTypesOnDisk.HasFlag(TagLib.TagTypes.Id3v1);
    var titleFrame = v2?.GetFrames<TagLib.Id3v2.TextInformationFrame>("TIT2").FirstOrDefault();
    sb.AppendLine($"{Path.GetFileName(path)}: v2.{v2?.Version} v1={hasV1} title='{f.Tag.Title}' (enc {titleFrame?.TextEncoding}) artist='{f.Tag.JoinedPerformers}' albumartist='{f.Tag.JoinedAlbumArtists}' album='{f.Tag.Album}' track={f.Tag.Track} pics={f.Tag.Pictures.Length}{(f.Tag.Pictures.Length > 0 ? $" ({f.Tag.Pictures[0].Data.Count} bytes, {f.Tag.Pictures[0].MimeType})" : "")}");
}
File.WriteAllText(args[2], sb.ToString(), Encoding.UTF8);
Console.WriteLine("ok");
