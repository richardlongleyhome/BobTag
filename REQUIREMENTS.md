# BobTag – Requirements and Design Decisions

This is the **source of truth** for what BobTag does and why.

- New requirements are written in `BobTag.txt` (kept outside the repo, in the owner's Documents folder).
- Each requirement is then clarified, and the agreed interpretation and any design decisions are recorded here.
- Where this file and `BobTag.txt` differ, this file reflects what was agreed after clarification.
- Update this file whenever a requirement is added or a decision is made or changed.

---

## 1. Overview

BobTag is a web page that takes a batch of MP3 files (typically one album) and lets the metadata be edited and,
in a later phase, saved. It is built gradually, in phases.

### Technology

| Area | Choice | Notes |
|---|---|---|
| Framework | ASP.NET Core, .NET 10, **Razor Pages** | The original brief said "MVC"; the owner chose to keep the Razor Pages template the project was created with. Targets `net10.0-windows` (Windows only). |
| Desktop shell | WinForms window hosting **WebView2** | The same app, shown in a desktop window. See 3.6. |
| Tag reading/writing | TagLib# (`TagLibSharp` NuGet package) | |
| Online metadata | MusicBrainz web service + Cover Art Archive | Free; no API key. |
| Front end | Bootstrap 5 (from the template), plain JavaScript (`wwwroot/js/tag-editor.js`) | No front-end build step. |
| Source control | Git, branch `main` | |

---

## 2. Requirements by phase

### Phase 1 – Loading and editing (no save)

| # | Requirement (from `BobTag.txt`) | Status |
|---|---|---|
| 1.1 | A dialog lets the user load multiple MP3 files at the same time. | Done |
| 1.2 | Files can also be loaded by choosing a folder, loading all MP3s in it. | Done |
| 1.3 | Tracks are shown in track number order in a grid: track number, filename, track name, band name, album name. | Done |
| 1.4 | Each row starts with a small thumbnail of the track's image. | Done |
| 1.5 | Above the tracks, a panel shows a 200 × 200 album image (the album thumbnail if it exists, otherwise the first track's), with the band name and album name alongside. *Changed to 250 × 250 at the owner's request, to line up with the bottom of the album fields.* | Done |
| 1.6 | All text fields are editable textboxes. | Done |
| 1.7 | Clicking any image (album or track) opens a dialog to upload a new image. | Done |
| 1.8 | The user can enter a CD identification code (e.g. `TNKR-1005`) to find the metadata online. If several albums match, show enough information to choose the right one, with a "none" option to cancel. Once chosen, fill the grid, keeping the previous data so a button can revert to how it was before the lookup. | Done |
| 1.9 | No save functionality in Phase 1. | – |
| 1.10 | Below the track listing, under the Filename column, a **Match Filenames to Track Names** checkbox. When ticked, the filename textboxes are read-only and each filename is generated from the track, e.g. track 1 "Let's Go" → `01 - Let's Go`. | Done |

### Cross-cutting (agreed in conversation, not in `BobTag.txt`)

| # | Requirement | Status |
|---|---|---|
| X.1 | Can be given to a few friends without paying for web hosting: a desktop app delivered as a single file. | Done |

### Later phases

Not yet specified. Saving the edited metadata back to the files is expected next (see
[Notes for the save phase](#5-notes-for-the-save-phase)).

---

## 3. Design decisions

### 3.1 Loading files

- **Browser upload.** Files are chosen in the browser and uploaded to the server, which reads the tags.
  (Considered: reading a server-side folder path; reading tags in the browser only.)
- **Batch storage.** Each upload is stored in its own temp folder, `%TEMP%\BobTag\<batch id>\`. The page URL carries
  the batch id (`/?batch=<guid>`). Batch folders older than 24 hours are deleted on the next upload.
- **Upload limit** raised to 2 GB so a whole album fits.
- **Two load buttons:** *Choose files…* and *Choose folder…*. Choosing loads immediately (no separate Load button).
- **Folder loading takes only MP3s directly in the chosen folder.** Other files (cover images, `desktop.ini`, etc.) are
  filtered out in the browser and never uploaded. Subfolders are skipped (avoids mixing `CD1`/`CD2`); if MP3s exist only
  in subfolders, the user is told to choose the subfolder.
- The browser's own "Upload N files to this site?" prompt counts *all* files in the folder, including hidden ones and
  subfolders, so its number can be higher than the number of MP3s. This is browser behaviour and was accepted as-is
  (the newer File System Access API was considered and rejected).
- **Loading again:** the load buttons only appear when nothing is loaded. Once an album is loaded, a **New Album**
  button in the header returns to the empty load page. If any field or image has been changed, it first asks for
  confirmation that the changes will be lost.
- Duplicate filenames in one upload get ` (2)`, ` (3)`… appended. A file that can't be read as an MP3 is still listed,
  with an error under its filename.

### 3.2 Grid and album panel

- **Band name = the Artist tag** everywhere (grid and panel). The owner's albums are single-artist, so Artist and
  Album Artist are treated as one field. If Artist is empty, Album Artist is shown instead.
  *When saving, the value is to be written to both Artist and Album Artist.*
- **Sort order:** by track number; tracks with no track number go last, sorted by filename. `3/12`-style values sort by
  the first number.
- **Album panel values:** band and album name start as the most common non-empty value across the tracks.
- **Album image size:** 250 × 250 (instead of the original 200 × 200) so it lines up with the bottom of the album
  fields and the "Copies the band name…" note.
- **Album image:** the embedded picture used by the most tracks; ties (including "all different") go to the earliest
  track in grid order. Front cover is preferred when a file has several pictures.
- **Editable fields:** track number, filename, track name, band name, album name. The filename is editable now;
  renaming happens at save time.
- **Apply to all tracks:** a button in the album panel copies the panel's band name, album name **and album image** to
  every row. Panel edits do not affect rows until this is clicked.
- **Match Filenames to Track Names** (checkbox in the table footer, under the Filename column, off by default):
  - When ticked, every filename textbox becomes read-only (greyed) and is set to `NN - Title.mp3`. The `.mp3`
    extension is kept, matching the lookup's filenames. Numbers are zero-padded to at least two digits (more if
    there are 100+ tracks). Only Windows-invalid filename characters are removed (see 3.4).
  - A track with no track number gets just `Title.mp3`; a track with no title keeps its current filename.
  - Filenames update live as titles or track numbers are edited, and after a lookup or *Revert lookup*.
  - Unticking makes the filenames editable again and restores them to what they were before ticking.
  - The checkbox is posted as `MatchFilenames` for the save phase.
- **Layout:** album image | album fields | CD lookup, with a vertical separator before the lookup. Below ~992 px wide the
  lookup wraps underneath with a horizontal separator.

### 3.3 Replacing images

- Clicking the album image or any thumbnail (including the placeholder of a track with no art) opens a dialog showing
  the **current** and **new** image side by side, with drag-and-drop or *choose a file*, and *Use this image* / *Cancel*.
- **Resizing (done in the browser):** the image is shrunk so its longest side is at most **600 px** and centred on a
  **black square** (letterboxed), then saved as JPEG (quality 0.9). Example: 1200 × 1000 → image 600 × 500 with 50 px of
  black above and below. Images smaller than 600 px are **not enlarged**, only padded to square (400 × 300 → 400 × 400).
  No crop option is needed because padding always works.
- **Replace only:** there is no option to remove an image.
- A new **album** image only reaches the tracks via *Apply to all tracks*.
- Replacement images are stored in the batch's `pending` folder. Each slot has a hidden `ImageRef` field recording the
  choice: empty = unchanged, `pending:<id>` = an uploaded replacement, `track:<filename>` = that track's embedded art.

### 3.4 Online CD lookup

- **Source:** MusicBrainz. Catalogue numbers are searched by `catno`; an entry of only digits is treated as a
  **barcode**. Matching ignores spacing, hyphens and case (`tnkr 1005` finds `TNKR-1005`). (Discogs was considered as a
  fallback but needs a personal token; not implemented.)
- **User-Agent:** `BobTag/1.0`. An optional contact (email or URL) can be set in `appsettings.json` under
  `MusicBrainz:Contact`; the owner chose to leave it blank.
- **Rate limit:** at most one MusicBrainz request per second, app-wide, with one retry after 2 s if MusicBrainz replies
  "busy" (HTTP 503).
- **Picker:** always shown, even for a single match, so the user confirms. Each entry shows cover thumbnail, album,
  artist, date, country, label, catalogue number, format, barcode, track count, the script of the track names
  (e.g. Japanese, Latin), and notes translated/romanised (pseudo-)releases. A **"Matches your N files"** badge marks
  entries whose track count equals the number of loaded files. **None of these** cancels.
- **Multi-disc releases** appear as one choice per disc ("Disc 2 of 2").
- **What is filled:** panel band and album name; every row's track number, track name, band name, album name and
  filename; and the cover art.
- **Filenames:** `01 - Title.mp3` (zero-padded to at least two digits). Only characters Windows does not allow in
  filenames are removed (`\ / : * ? " < > |`, control characters, trailing dots/spaces). **Japanese, Korean and all other
  scripts are kept.**
- **Track matching:** by the track number currently in each row; rows without a match take the remaining album tracks in
  order. A row is highlighted with a note if no album track matches, or if the file's length differs from the album
  track's by more than **10 seconds**. The status line warns if the album and the batch have different track counts.
- **Cover art:** fetched from the Cover Art Archive (via the server, so the browser can resize it), resized exactly as in
  3.3, and applied to the album image **and every track**. **If there is no cover art, or it fails to load, existing
  artwork is kept, never removed.**
- **Revert lookup:** before filling, every field, image and row warning is saved. *Revert lookup* restores them all.
  Only the most recent lookup can be reverted; edits made after the lookup are lost when reverting.

### 3.5 Text and languages

- Japanese, Korean and other non-Latin text must work throughout: display, lookup, filenames and (later) saved tags.

### 3.6 Desktop app

- **Approach:** the existing web app hosted in a desktop window ("option 2"), rather than a native rewrite or a
  browser-tab-only exe. Agreed 2026-11-18.
- **Windows only**, using **WebView2** (the Edge engine built into Windows 10/11). Photino was considered for macOS
  support but none of the intended users need it.
- **One project, two modes:** started normally, BobTag opens as a desktop window; started with `--browser` it runs as an
  ordinary website (kept for development/debugging). Visual Studio launch profiles: *Desktop*, *Browser (http)*,
  *Browser (https)*.
- **Desktop mode** runs the web server on `127.0.0.1` on a random free port (not reachable from other machines), without
  HTTPS, and shows it in a WebView2 window (1280 × 860, minimum 800 × 600). The window title follows the page title.
  Links to other sites open in the user's normal browser. Dev tools are available in Debug builds only.
- WebView2's browser data is kept in `%LOCALAPPDATA%\BobTag\WebView2`, so nothing is created next to the exe.
- If the WebView2 runtime is missing, a message explains where to download it.
- **Uploaded batches are deleted when the app closes** (both modes); the 24-hour cleanup still catches leftovers.
- **Page chrome:** the template's navigation bar, footer and Privacy page were removed. Once an album is loaded, a
  header shows the Bob logo (`wwwroot/images/bob.png`, a cork with a smiley face, displayed 50 px high, stored at
  100 px for sharp high-DPI display) followed by the **New Album** button. The load page has no header.
- **Packaging:** a **single self-contained `BobTag.exe`** (~66 MB, no .NET install needed), built with the `Desktop`
  publish profile into `publish\`. Web content (wwwroot, appsettings, static-asset manifest) is bundled into the exe and
  extracted to `%TEMP%\.net\BobTag\` on first run.
- **Unsigned:** Windows SmartScreen shows "Windows protected your PC" the first time; users click **More info → Run
  anyway**. A code-signing certificate was judged not worth the cost for a few users.

---

## 4. Implementation map

| Area | Files |
|---|---|
| Page, handlers | `BobTag/Pages/Index.cshtml`, `Index.cshtml.cs`, `Index.cshtml.css` |
| Page behaviour | `BobTag/wwwroot/js/tag-editor.js` (loading, image dialog, apply to all, lookup, revert) |
| Release picker styles | `BobTag/wwwroot/css/site.css` (items are created by script, so not in scoped CSS) |
| Batch storage | `BobTag/Services/BatchStore.cs` |
| Tag reading | `BobTag/Services/TagReader.cs`, `BobTag/Models/TrackInfo.cs` |
| MusicBrainz | `BobTag/Services/MusicBrainzClient.cs` |
| Startup and modes | `BobTag/Program.cs` (desktop vs `--browser`, upload limits, services, content root) |
| Desktop window | `BobTag/Desktop/MainForm.cs` (WebView2 window, external links, runtime-missing message) |
| Layout | `BobTag/Pages/Shared/_Layout.cshtml(.css)` (header with logo and New Album button) |
| Configuration | `BobTag/appsettings.json`, `BobTag/Properties/launchSettings.json` |
| Packaging | `BobTag/Properties/PublishProfiles/Desktop.pubxml`; bundling targets in `BobTag/BobTag.csproj` |

### Page handlers (`/` = `Index`)

| Handler | Purpose |
|---|---|
| `GET /` | Load page, or the editor when `?batch=` is given |
| `POST ?handler=Upload` | Upload MP3s, redirect to `/?batch=<id>` |
| `GET ?handler=Image&batch&file` | A track's embedded picture |
| `POST ?handler=UploadImage&batch` | Store a replacement image (JPEG), returns `{ imageRef, url }` |
| `GET ?handler=PendingImage&batch&id` | A stored replacement image |
| `GET ?handler=Lookup&code` | Search MusicBrainz, returns `{ choices }` |
| `GET ?handler=Release&id&disc` | A release's track list |
| `GET ?handler=CoverArt&id` | Front cover from the Cover Art Archive (proxied) |

### Form field names (for the save phase)

The editor's inputs are already named for model binding: `AlbumArtist`, `AlbumName`, `AlbumImageRef`, and per row
`Tracks[i].OriginalFileName`, `Tracks[i].TrackNumber`, `Tracks[i].FileName`, `Tracks[i].Title`, `Tracks[i].Artist`,
`Tracks[i].Album`, `Tracks[i].ImageRef`.

---

## 5. Notes for the save phase

Agreed or anticipated points to carry into the save phase:

- **Original files are never modified or overwritten.** Saving always produces edited *copies* (with any new
  filenames), so the originals remain as a fallback if something goes wrong. Agreed 2026-11-18.
- In the web version, the copies are returned as a **zip download**. Zip entry names must be UTF-8 so
  Japanese/Korean filenames survive. (A desktop version could alternatively write the copies to a separate output
  folder — see section 6.)
- Write the band name to **both** Artist and Album Artist.
- Write tags as Unicode so non-Latin text is stored correctly.
- Apply each row's `ImageRef` (pending replacement, another track's art, or unchanged).
- Rename files according to the filename textbox; detect renames via `OriginalFileName`.
- Possible issue: older Japanese MP3s may have tags stored in Shift-JIS and appear garbled when loaded. Detection can be
  added if this is seen with real files.

---

## 6. Planned / deferred

- Discogs as a second lookup source (not planned unless needed).
- **Saving in the desktop app:** originals must never be modified (see section 5). Besides a zip, the desktop app
  could write the edited copies to an output folder. To be decided in the save phase.
- An app icon for the exe and window (currently the default).
