# BobTag – Requirements and Design Decisions

This is the **source of truth** for what BobTag does and why.

- New requirements are written in `BobTag.txt` (kept outside the repo, in the owner's Documents folder).
- Each requirement is then clarified, and the agreed interpretation and any design decisions are recorded here.
- Where this file and `BobTag.txt` differ, this file reflects what was agreed after clarification.
- Update this file whenever a requirement is added or a decision is made or changed.

---

## 1. Overview

BobTag takes a batch of MP3 files (typically one album), lets the metadata be edited, and saves it, either as edited
copies in a `BobTag` subfolder or by overwriting the original files. It runs as a Windows desktop app and is built in phases.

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

### Phase 1 – Loading and editing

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

### Phase 2 – Saving

| # | Requirement (agreed in conversation) | Status |
|---|---|---|
| 2.1 | Two save options as buttons under the CD lookup controls, aligned at the bottom of the album panel so they sit just above the track listing. | Done |
| 2.2 | **Save to Folder:** save edited copies of the tracks to a `BobTag` subfolder of the album's folder. *(Originally Save to Zip; the owner decided a zip wasn't needed.)* | Done |
| 2.3 | **Overwrite Files:** write the edits into the original files. If a filename has changed, the original file is updated *and renamed* (no duplicate is left behind), and the confirmation explains this. | Done |

### Cross-cutting (agreed in conversation, not in `BobTag.txt`)

| # | Requirement | Status |
|---|---|---|
| X.1 | Can be given to a few friends without paying for web hosting: a desktop app delivered as a single file. | Done |

---

## 3. Design decisions

### 3.1 Loading files

- **Windows dialogs, not the browser's picker.** *Choose files…* and *Choose folder…* ask the server to show a Windows
  open-file / folder dialog (`FileDialogService`), because the browser's picker hides where files are, and saving needs
  to know. In desktop mode the dialog belongs to the BobTag window; in browser mode (development on the same PC) it
  appears on top of everything. The dialogs remember the last folder used (starting in Music).
  *This replaced the original browser upload (agreed 2026-11-18). The browser's "Upload N files?" prompt is gone.*
- **Files stay where they are.** Nothing is copied on load; tags and pictures are read from the original files.
- **Batch:** each loaded album gets an id (`/?batch=<guid>`) and a working folder `%TEMP%\BobTag\<id>\` holding a
  manifest of the files' locations, replacement images (`pending\`) and temporary files used while saving. Working
  folders are deleted when the app closes, and any older than 24 hours on the next load.
- **One folder per album:** all files come from one folder (the dialogs only allow that); saves go to that folder,
  shown under the save buttons.
- **Folder loading takes only MP3s directly in the chosen folder.** Subfolders are skipped (avoids mixing
  `CD1`/`CD2`); if MP3s exist only in subfolders, the user is told to choose the subfolder. Hidden/system files and
  macOS `._` files are ignored.
- **Loading again:** the load buttons only appear when nothing is loaded. Once an album is loaded, a **New Album**
  button in the header returns to the empty load page. If any field or image has been changed, it first asks for
  confirmation that the changes will be lost.
- A file that can't be read as an MP3 is still listed, with an error under its filename.

### 3.2 Grid and album panel

- **Band name = the Artist tag** everywhere (grid and panel). The owner's albums are single-artist, so Artist and
  Album Artist are treated as one field. If Artist is empty, Album Artist is shown instead. When saving, the value is
  written to **both** Artist and Album Artist.
- **Sort order:** by track number; tracks with no track number go last, sorted by filename. `3/12`-style values sort by
  the first number.
- **Album panel values:** band and album name start as the most common non-empty value across the tracks. The panel is
  an editing aid: only the per-track values are saved.
- **Album image size:** 250 × 250 (instead of the original 200 × 200) so it lines up with the bottom of the album
  fields and the "Copies the band name…" note.
- **Album image:** the embedded picture used by the most tracks; ties (including "all different") go to the earliest
  track in grid order. Front cover is preferred when a file has several pictures.
- **Editable fields:** track number, filename, track name, band name, album name.
- **Apply to all tracks:** a button in the album panel copies the panel's band name, album name **and album image** to
  every row. Panel edits do not affect rows until this is clicked.
- **Match Filenames to Track Names** (checkbox in the table footer, under the Filename column, off by default):
  - When ticked, every filename textbox becomes read-only (greyed) and is set to `NN - Title.mp3`. The `.mp3`
    extension is kept, matching the lookup's filenames. Numbers are zero-padded to at least two digits (more if
    there are 100+ tracks). Only Windows-invalid filename characters are removed (see 3.4).
  - A track with no track number gets just `Title.mp3`; a track with no title keeps its current filename.
  - Filenames update live as titles or track numbers are edited, and after a lookup or *Revert lookup*.
  - Unticking makes the filenames editable again and restores them to what they were before ticking.
  - If titles are already `????` in the files (lost by an older tagging tool), the `?` characters are removed from the
    filename; looking the CD up online restores proper titles. Accepted as expected behaviour.
- **Layout:** album image | album fields | CD lookup + save buttons, with a vertical separator before the lookup column.
  Below ~992 px wide the lookup column wraps underneath with a horizontal separator.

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
  scripts are kept.** (Replacing them with full-width equivalents, e.g. `?` → `？`, was offered and is available if wanted.)
- **Track matching:** by the track number currently in each row; rows without a match take the remaining album tracks in
  order. A row is highlighted with a note if no album track matches, or if the file's length differs from the album
  track's by more than **10 seconds**. The status line warns if the album and the batch have different track counts.
- **Cover art:** fetched from the Cover Art Archive (via the server, so the browser can resize it), resized exactly as in
  3.3, and applied to the album image **and every track**. **If there is no cover art, or it fails to load, existing
  artwork is kept, never removed.**
- **Revert lookup:** before filling, every field, image and row warning is saved. *Revert lookup* restores them all.
  Only the most recent lookup can be reverted; edits made after the lookup are lost when reverting.

### 3.5 Text and languages

- Japanese, Korean and other non-Latin text must work throughout: display, lookup, filenames (including saved
  copies) and saved tags. (Verified: Windows Explorer shows saved Japanese titles correctly.)
- Possible issue: older Japanese MP3s may have tags stored in Shift-JIS and appear garbled when loaded. Detection can be
  added if this is seen with real files.

### 3.6 Desktop app

- **Approach:** the existing web app hosted in a desktop window ("option 2"), rather than a native rewrite or a
  browser-tab-only exe. Agreed 2026-11-18.
- **Windows only**, using **WebView2** (the Edge engine built into Windows 10/11). Photino was considered for macOS
  support but none of the intended users need it.
- **One project, two modes:** started normally, BobTag opens as a desktop window; started with `--browser` it runs as an
  ordinary website (kept for development/debugging, on the same PC). Visual Studio launch profiles: *Desktop*,
  *Browser (http)*, *Browser (https)*.
- **Desktop mode** runs the web server on `127.0.0.1` on a random free port (not reachable from other machines), without
  HTTPS, and shows it in a WebView2 window (1280 × 860, minimum 800 × 600). The window title follows the page title.
  Links to other sites open in the user's normal browser. Dev tools are available in Debug builds only.
- WebView2's browser data is kept in `%LOCALAPPDATA%\BobTag\WebView2`, so nothing is created next to the exe.
- If the WebView2 runtime is missing, a message explains where to download it.
- **Page chrome:** the template's navigation bar, footer and Privacy page were removed. Once an album is loaded, a
  header shows the Bob logo (`wwwroot/images/bob.png`, a cork with a smiley face, displayed 50 px high, stored at
  100 px for sharp high-DPI display) followed by the **New Album** button. The load page has no header.
- **App icon:** Bob the cork (`BobTag/bob.ico`, made from the owner's `bob2.png` with `tools/make-icon.cs`: white
  background removed, centred on a transparent square, sizes 16–256 px). Used for the exe, the window and taskbar
  (the window takes the exe's icon), and as the favicon in browser mode.
- **Packaging:** a **single self-contained `BobTag.exe`** (~66 MB, no .NET install needed), built with the `Desktop`
  publish profile into `publish\`. Web content (wwwroot, appsettings, static-asset manifest) is bundled into the exe and
  extracted to `%TEMP%\.net\BobTag\` on first run.
- **Unsigned:** Windows SmartScreen shows "Windows protected your PC" the first time; users click **More info → Run
  anyway**. A code-signing certificate was judged not worth the cost for a few users.

### 3.7 Saving

- **Two buttons**, at the bottom of the lookup column (just above the track listing): **Save to Folder** (primary) and
  **Overwrite Files** (red outline). The album folder is shown underneath.
- *Supersedes the earlier note "original files are never modified": the owner chose to offer overwriting as an
  explicit option, with a confirmation. Save to Folder remains the way to keep originals untouched.*
- *Save to Folder replaced Save to Zip (2026-11-26): the owner felt there was no need for a zip.*
- **Checks first (nothing is changed if any fail):** empty or invalid filenames (Windows-forbidden characters),
  non-numeric track numbers, two tracks with the same new name, a rename onto a different file already in the folder
  (overwrite only), and files that have disappeared since loading. Problems are listed in a dialog.
- **Unapplied panel edits:** if the band name, album name or album image in the panel was changed but differs from some
  tracks, the confirmation warns that it hasn't been applied to all tracks (the user can still save).
- **What is written:** title, band name (to **both** Artist and Album Artist), album, track number (empty = removed),
  and the picture if changed (as the single front cover; other embedded pictures are replaced). Tags are **ID3v2.3 in
  Unicode** (UTF-16), for the best compatibility with Windows and players. The old **ID3v1 tag is removed** (it can't
  hold non-Latin text, which is how `????` titles happen). Filenames typed without an extension get `.mp3` added.
- **Save to Folder:**
  - Edited copies of **all** tracks, with their new filenames, in a `BobTag` subfolder of the album's folder (no
    dialog). The originals are not touched. All copies are made and tagged in BobTag's temp work folder first, so a
    failure part-way leaves the save folder as it was.
  - If `BobTag` already exists, a dialog offers **Replace it**, **Save to BobTag(2)** (the next free number: `(3)`, …)
    or **Cancel**. *Replace* deletes the MP3s directly in the folder (from an earlier save) and saves the new copies;
    any other files the user put there are left alone.
  - Afterwards, the status shows where it was saved and a **Show in folder** button opens that folder in Explorer.
  - Loading the album folder again ignores the subfolder (only MP3s directly in the chosen folder are loaded).
- **Overwrite Files:**
  - A confirmation lists each file that will change ("c.mp3 → 01 - First Song.mp3 (tags updated and renamed)",
    "a.mp3 (tags updated)"), warns that it **can't be undone**, explains that renamed files get the new name and the old
    names will no longer exist, and points to Save to Folder for keeping originals. *Overwrite Files* / *Cancel*.
  - **Renaming:** the original file is updated and renamed; no duplicate is left (owner's choice).
  - Only files that actually change are rewritten; if nothing changed, it says so.
  - **Safe writing:** each file is edited as a temporary copy in the same folder and then swapped in
    (`File.Replace`), so a crash or a locked file can't leave a half-written MP3. Renames go via temporary names, so
    swapping two filenames or changing only letter case works.
  - **Locked files:** if Windows reports a file as in use (often antivirus or Windows Search briefly scanning a file
    BobTag has just read; this happened with a large "secret track" file), the replace/rename is retried for about
    3 seconds before giving up. A file that still fails is reported as **left unchanged**, with the likely cause and
    "Click Overwrite Files again to retry"; the other files are still saved.
  - Afterwards the page reloads from disk (new names and tags) and shows the result at the top.

---

## 4. Implementation map

| Area | Files |
|---|---|
| Page, handlers | `BobTag/Pages/Index.cshtml`, `Index.cshtml.cs`, `Index.cshtml.css` |
| Page behaviour | `BobTag/wwwroot/js/tag-editor.js` (loading, image dialog, apply to all, lookup, revert, match filenames, saving) |
| Script-created element styles | `BobTag/wwwroot/css/site.css` (release picker, save dialog lists, header logo) |
| Batches | `BobTag/Services/BatchStore.cs` (manifest of file locations, pending images, work folders) |
| Windows dialogs | `BobTag/Desktop/FileDialogService.cs` |
| Tag reading / writing | `BobTag/Services/TagReader.cs`, `BobTag/Services/TagWriter.cs`, `BobTag/Models/TrackInfo.cs` |
| Saving | `BobTag/Services/SaveService.cs`, `BobTag/Models/SaveRequest.cs` |
| MusicBrainz | `BobTag/Services/MusicBrainzClient.cs` |
| Startup and modes | `BobTag/Program.cs` (desktop vs `--browser`, services, content root) |
| Desktop window | `BobTag/Desktop/MainForm.cs` (WebView2 window, external links, runtime-missing message) |
| Layout | `BobTag/Pages/Shared/_Layout.cshtml(.css)` (header with logo and New Album button) |
| Configuration | `BobTag/appsettings.json`, `BobTag/Properties/launchSettings.json` |
| Packaging | `BobTag/Properties/PublishProfiles/Desktop.pubxml`; bundling targets in `BobTag/BobTag.csproj` |
| Testing tools | `tools/cdp.ps1` (headless Edge driver), `tools/inspect-tags.cs` (dump tags of a folder or zip) |
| App icon | `BobTag/bob.ico` (also `wwwroot/favicon.ico`); regenerate with `dotnet run tools\make-icon.cs <png> BobTag\bob.ico` |

### Page handlers (`/` = `Index`)

| Handler | Purpose |
|---|---|
| `GET /` | Load page, or the editor when `?batch=` is given |
| `POST ?handler=ChooseFiles` / `ChooseFolder` | Show a Windows dialog, create a batch, return `{ url }` (or `{ cancelled }` / `{ error }`) |
| `POST ?handler=DevLoadFolder&folder` | **Development only:** load a folder by path without a dialog (for automated testing) |
| `GET ?handler=Image&batch&file` | A track's embedded picture |
| `POST ?handler=UploadImage&batch` | Store a replacement image (JPEG), returns `{ imageRef, url }` |
| `GET ?handler=PendingImage&batch&id` | A stored replacement image |
| `GET ?handler=Lookup&code` | Search MusicBrainz, returns `{ choices }` |
| `GET ?handler=Release&id&disc` | A release's track list |
| `GET ?handler=CoverArt&id` | Front cover from the Cover Art Archive (proxied) |
| `POST ?handler=PlanSave&batch&mode` | Check a save and describe it (errors, changed files, save folder name/exists) without changing anything |
| `POST ?handler=Save&batch&mode&folderChoice` | Save (`mode` = `Folder`/`Overwrite`; `folderChoice` = `New`/`Replace`/`Numbered`) |
| `POST ?handler=ShowInFolder&batch` | Open Explorer on the folder last saved to |

### Form field names

Posted when saving (bound to `SaveRequest`): per row `Tracks[i].OriginalFileName`, `Tracks[i].TrackNumber`,
`Tracks[i].FileName`, `Tracks[i].Title`, `Tracks[i].Artist`, `Tracks[i].Album`, `Tracks[i].ImageRef`. The panel's
`AlbumArtist`, `AlbumName`, `AlbumImageRef` and `MatchFilenames` are posted too but not saved directly.

---

## 5. Planned / deferred

- Discogs as a second lookup source (not planned unless needed).
- Full-width replacement of Windows-forbidden filename characters (e.g. `?` → `？`), if wanted.
