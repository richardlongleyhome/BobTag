using System.Net;
using System.Text.Json;

namespace BobTag.Services;

/// <summary>One selectable match: a release, or one disc of a multi-disc release.</summary>
public record ReleaseChoice(
    string ReleaseId,
    int? Disc,
    int DiscCount,
    string Title,
    string Artist,
    string? Date,
    string? Country,
    string? Label,
    string? CatalogNumber,
    string? Barcode,
    string? Format,
    int TrackCount,
    string? Status,
    string? Script);

public record ReleaseTrack(int Number, string Title, string Artist, int? LengthMs);

public record ReleaseDetails(
    string ReleaseId,
    string Title,
    string Artist,
    int? Disc,
    bool HasFrontCover,
    IReadOnlyList<ReleaseTrack> Tracks);

public class MusicBrainzException(string message) : Exception(message);

/// <summary>
/// Looks up releases on MusicBrainz (https://musicbrainz.org/doc/MusicBrainz_API) and cover art on the
/// Cover Art Archive. MusicBrainz allows one request per second, so requests are serialised app-wide.
/// </summary>
public class MusicBrainzClient(HttpClient http)
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly TimeSpan MinInterval = TimeSpan.FromMilliseconds(1100);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private static DateTime _lastRequestUtc = DateTime.MinValue;

    /// <summary>
    /// Finds releases by catalogue number, or by barcode if <paramref name="code"/> is all digits.
    /// Multi-disc releases are returned as one choice per disc.
    /// </summary>
    public async Task<IReadOnlyList<ReleaseChoice>> SearchAsync(string code, CancellationToken ct)
    {
        var isBarcode = code.All(char.IsAsciiDigit);
        var query = $"{(isBarcode ? "barcode" : "catno")}:\"{code.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";
        using var doc = await GetJsonAsync($"release/?query={Uri.EscapeDataString(query)}&fmt=json&limit=25", ct);

        var releases = doc.RootElement.TryGetProperty("releases", out var r) ? r.EnumerateArray().ToList() : [];

        // The search is fuzzy, so keep releases whose catalogue number/barcode really matches.
        // If nothing matches exactly (e.g. odd formatting on MusicBrainz), fall back to the top-scoring results.
        var wanted = Normalise(code);
        var matches = releases.Where(rel => isBarcode
                ? Normalise(Str(rel, "barcode")).TrimStart('0') == wanted.TrimStart('0')
                : LabelInfos(rel).Any(li => Normalise(li.CatalogNumber) == wanted))
            .ToList();
        if (matches.Count == 0)
            matches = releases.Where(rel => rel.TryGetProperty("score", out var s) && s.GetInt32() >= 95).ToList();

        var choices = new List<ReleaseChoice>();
        foreach (var rel in matches)
        {
            var labels = LabelInfos(rel).ToList();
            var label = labels.FirstOrDefault(li => Normalise(li.CatalogNumber) == wanted);
            if (label == default)
                label = labels.FirstOrDefault();

            var media = rel.TryGetProperty("media", out var m) ? m.EnumerateArray().ToList() : [];
            var script = rel.TryGetProperty("text-representation", out var tr) ? Str(tr, "script") : null;

            ReleaseChoice Choice(int? disc, JsonElement? medium) => new(
                ReleaseId: Str(rel, "id")!,
                Disc: disc,
                DiscCount: Math.Max(media.Count, 1),
                Title: Str(rel, "title") ?? "",
                Artist: ArtistCredit(rel),
                Date: Str(rel, "date"),
                Country: Str(rel, "country"),
                Label: label.Name,
                CatalogNumber: label.CatalogNumber,
                Barcode: Str(rel, "barcode"),
                Format: medium is { } md ? Str(md, "format") : null,
                TrackCount: medium is { } mt ? Int(mt, "track-count") ?? 0 : Int(rel, "track-count") ?? 0,
                Status: Str(rel, "status"),
                Script: script);

            if (media.Count <= 1)
                choices.Add(Choice(null, media.Count == 1 ? media[0] : null));
            else
                for (var i = 0; i < media.Count; i++)
                    choices.Add(Choice(Int(media[i], "position") ?? i + 1, media[i]));
        }

        return choices;
    }

    /// <summary>Gets the track list of a release (or of one disc, for multi-disc releases).</summary>
    public async Task<ReleaseDetails> GetReleaseAsync(Guid releaseId, int? disc, CancellationToken ct)
    {
        using var doc = await GetJsonAsync($"release/{releaseId}?inc=recordings+artist-credits&fmt=json", ct);
        var rel = doc.RootElement;

        var media = rel.TryGetProperty("media", out var m) ? m.EnumerateArray().ToList() : [];
        var medium = disc is null
            ? media.FirstOrDefault()
            : media.FirstOrDefault(md => Int(md, "position") == disc);

        var tracks = new List<ReleaseTrack>();
        if (medium.ValueKind == JsonValueKind.Object && medium.TryGetProperty("tracks", out var t))
        {
            var i = 0;
            foreach (var track in t.EnumerateArray())
            {
                i++;
                tracks.Add(new ReleaseTrack(
                    Number: Int(track, "position") ?? i,
                    Title: Str(track, "title") ?? "",
                    Artist: ArtistCredit(track) is { Length: > 0 } a ? a : ArtistCredit(rel),
                    LengthMs: Int(track, "length")));
            }
        }

        var hasFront = rel.TryGetProperty("cover-art-archive", out var caa)
                       && caa.TryGetProperty("front", out var front) && front.ValueKind == JsonValueKind.True;

        return new ReleaseDetails(releaseId.ToString(), Str(rel, "title") ?? "", ArtistCredit(rel), disc, hasFront, tracks);
    }

    /// <summary>Downloads the front cover (up to 1200px) from the Cover Art Archive, or null if there is none.</summary>
    public async Task<(byte[] Data, string ContentType)?> GetFrontCoverAsync(Guid releaseId, CancellationToken ct)
    {
        using var response = await http.GetAsync($"https://coverartarchive.org/release/{releaseId}/front-1200", ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;
        if (!response.IsSuccessStatusCode)
            throw new MusicBrainzException($"The Cover Art Archive returned an error ({(int)response.StatusCode}).");

        var data = await response.Content.ReadAsByteArrayAsync(ct);
        return (data, response.Content.Headers.ContentType?.MediaType ?? "image/jpeg");
    }

    private async Task<JsonDocument> GetJsonAsync(string relativeUrl, CancellationToken ct)
    {
        await Gate.WaitAsync(ct);
        try
        {
            // MusicBrainz sometimes answers 503 when busy, even within the rate limit, so retry once after a pause.
            HttpResponseMessage response;
            var attempt = 0;
            while (true)
            {
                var wait = _lastRequestUtc + (attempt == 0 ? MinInterval : RetryDelay) - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct);

                response = await http.GetAsync(relativeUrl, ct);
                _lastRequestUtc = DateTime.UtcNow;

                if (response.StatusCode != HttpStatusCode.ServiceUnavailable || ++attempt > 1)
                    break;
                response.Dispose();
            }

            using var _ = response;

            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new MusicBrainzException("MusicBrainz could not find that release.");
            if (response.StatusCode == HttpStatusCode.ServiceUnavailable)
                throw new MusicBrainzException("MusicBrainz is busy. Please try again in a few seconds.");
            if (!response.IsSuccessStatusCode)
                throw new MusicBrainzException($"MusicBrainz returned an error ({(int)response.StatusCode}).");

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static IEnumerable<(string? Name, string? CatalogNumber)> LabelInfos(JsonElement release)
    {
        if (!release.TryGetProperty("label-info", out var infos) || infos.ValueKind != JsonValueKind.Array)
            yield break;

        foreach (var li in infos.EnumerateArray())
        {
            var name = li.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.Object ? Str(l, "name") : null;
            yield return (name, Str(li, "catalog-number"));
        }
    }

    /// <summary>Joins an artist credit, e.g. "Artist A feat. Artist B".</summary>
    private static string ArtistCredit(JsonElement e) =>
        e.TryGetProperty("artist-credit", out var credits) && credits.ValueKind == JsonValueKind.Array
            ? string.Concat(credits.EnumerateArray().Select(c => Str(c, "name") + Str(c, "joinphrase")))
            : "";

    /// <summary>Upper-case letters and digits only, so "tnkr 1005" matches "TNKR-1005".</summary>
    private static string Normalise(string? s) =>
        new((s ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
}
