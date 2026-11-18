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
