using BobTag.Models;
using BobTag.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace BobTag.Pages;

public class IndexModel(BatchStore store) : PageModel
{
    public Guid? BatchId { get; private set; }

    /// <summary>Tracks in display order: by track number, then those without one by filename.</summary>
    public List<TrackInfo> Tracks { get; private set; } = [];

    public string AlbumArtist { get; private set; } = "";
    public string AlbumName { get; private set; } = "";

    /// <summary>The track whose picture is shown as the large album image, if any track has one.</summary>
    public TrackInfo? CoverTrack { get; private set; }

    [TempData]
    public string? ErrorMessage { get; set; }

    public IActionResult OnGet(Guid? batch)
    {
        if (batch is null)
            return Page();

        var paths = store.GetMp3Paths(batch.Value);
        if (paths is null)
        {
            ErrorMessage = "Those tracks are no longer available. Please load them again.";
            return RedirectToPage();
        }

        BatchId = batch;
        Tracks = paths
            .Select(TagReader.Read)
            .OrderBy(t => t.TrackSort == 0)
            .ThenBy(t => t.TrackSort)
            .ThenBy(t => t.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        AlbumArtist = MostCommon(Tracks.Select(t => t.Artist));
        AlbumName = MostCommon(Tracks.Select(t => t.Album));
        CoverTrack = Tracks
            .Where(t => t.HasPicture)
            .GroupBy(t => t.PictureHash)
            .OrderByDescending(g => g.Count()) // stable sort: ties keep track order, so the first track wins
            .Select(g => g.First())
            .FirstOrDefault();

        return Page();
    }

    public async Task<IActionResult> OnPostUploadAsync(List<IFormFile> files, CancellationToken ct)
    {
        var batch = await store.SaveAsync(files, ct);
        if (batch is null)
        {
            ErrorMessage = "No MP3 files were selected.";
            return RedirectToPage();
        }

        // Redirect so a page refresh doesn't re-upload the files.
        return RedirectToPage(new { batch });
    }

    public IActionResult OnGetImage(Guid batch, string file)
    {
        var path = store.GetFilePath(batch, file);
        if (path is null)
            return NotFound();

        var picture = TagReader.ReadPicture(path);
        if (picture is null)
            return NotFound();

        return File(picture.Value.Data, picture.Value.MimeType);
    }

    /// <summary>Largest replacement image accepted. The browser resizes to 600x600 JPEG first, so this is generous.</summary>
    private const long MaxImageBytes = 5 * 1024 * 1024;

    /// <summary>
    /// Receives a replacement image for the album or a track. Nothing is written to the MP3s yet:
    /// the page records the returned reference in a hidden field for the save phase.
    /// </summary>
    public async Task<IActionResult> OnPostUploadImageAsync(Guid batch, IFormFile? image, CancellationToken ct)
    {
        if (image is null || image.Length == 0)
            return BadRequest("No image was received.");
        if (image.Length > MaxImageBytes)
            return BadRequest("That image is too large.");

        var id = await store.SavePendingImageAsync(batch, image, ct);
        if (id is null)
            return BadRequest("The image could not be saved. The tracks may have expired - try loading them again.");

        return new JsonResult(new
        {
            imageRef = $"pending:{id:N}",
            url = Url.Page("/Index", "PendingImage", new { batch, id }),
        });
    }

    public IActionResult OnGetPendingImage(Guid batch, Guid id)
    {
        var path = store.GetPendingImagePath(batch, id);
        return path is null ? NotFound() : PhysicalFile(path, "image/jpeg");
    }

    // ---- Online lookup (MusicBrainz) ----

    public async Task<IActionResult> OnGetLookupAsync(string? code, [FromServices] MusicBrainzClient musicBrainz, CancellationToken ct)
    {
        code = code?.Trim();
        if (string.IsNullOrEmpty(code) || code.Length > 50)
            return BadRequest("Enter a catalogue number or barcode.");

        return await CallMusicBrainz(async () => new JsonResult(new { choices = await musicBrainz.SearchAsync(code, ct) }));
    }

    public Task<IActionResult> OnGetReleaseAsync(Guid id, int? disc, [FromServices] MusicBrainzClient musicBrainz, CancellationToken ct) =>
        CallMusicBrainz(async () => new JsonResult(await musicBrainz.GetReleaseAsync(id, disc, ct)));

    /// <summary>Proxies the cover art so the browser can resize it on a canvas (same-origin).</summary>
    public Task<IActionResult> OnGetCoverArtAsync(Guid id, [FromServices] MusicBrainzClient musicBrainz, CancellationToken ct) =>
        CallMusicBrainz(async () =>
        {
            var cover = await musicBrainz.GetFrontCoverAsync(id, ct);
            return cover is null ? NotFound() : File(cover.Value.Data, cover.Value.ContentType);
        });

    private async Task<IActionResult> CallMusicBrainz(Func<Task<IActionResult>> call)
    {
        try
        {
            return await call();
        }
        catch (MusicBrainzException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !HttpContext.RequestAborted.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status502BadGateway, "Could not reach MusicBrainz. Check your internet connection and try again.");
        }
    }

    public string ImageUrl(TrackInfo track) =>
        Url.Page("/Index", "Image", new { batch = BatchId, file = track.FileName })!;

    /// <summary>Most frequent non-empty value; ties go to the earliest track.</summary>
    private static string MostCommon(IEnumerable<string> values) =>
        values
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .GroupBy(v => v)
            .OrderByDescending(g => g.Count())
            .Select(g => g.Key)
            .FirstOrDefault() ?? "";
}
