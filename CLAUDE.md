# CLAUDE.md

BobTag is an ASP.NET Core (.NET 10) **Razor Pages** app for batch-editing MP3 metadata, built in phases.
It runs as a **Windows desktop app** (the web app hosted in a WebView2 window) by default, or as a plain website
with `--browser`.

## Read first

**`REQUIREMENTS.md` is the source of truth** for requirements, design decisions, and notes for upcoming phases.
Read it before starting any work, and don't re-ask questions it already answers.

## Workflow

- The owner writes new requirements in `C:\Users\Richard\Documents\BobTag.txt` (outside the repo).
  When it changes, read it, compare it with `REQUIREMENTS.md`, and **ask clarifying questions before coding**.
- After a requirement is clarified or a decision is made or changed, **update `REQUIREMENTS.md`** (status table,
  design decisions, implementation map, save-phase notes) as part of the same change.
- Don't commit until the owner has tried the change and asked for a commit. Commit to `main` with a descriptive message.
- Say plainly what was and wasn't tested (for example, browser UI not exercised).

## Build and run

```powershell
dotnet build BobTag.slnx

# Browser mode (no window) - use this for testing with curl:
dotnet run --project BobTag\BobTag.csproj --no-launch-profile -- --browser --urls http://127.0.0.1:5199

# Desktop mode (opens a window on the owner's screen - only when actually needed):
dotnet run --project BobTag\BobTag.csproj --launch-profile Desktop

# Single self-contained exe -> publish\BobTag.exe
dotnet publish BobTag\BobTag.csproj -p:PublishProfile=Desktop
```

- Without `--browser`, the app opens a desktop window. Don't start desktop mode casually; if you must, start it with
  `Start-Process -PassThru` and close it with `CloseMainWindow()` / stop it by that process ID, never by name
  (the owner may have their own instance running).
- Release builds are GUI-subsystem exes: PowerShell's `&` doesn't wait for them. Use `Start-Process -PassThru`.
- There is no test project. Verify server behaviour with `curl.exe` against a running instance. Razor Pages POSTs need
  the antiforgery token: take it from a page's form, and for fetch-style posts send it as the `RequestVerificationToken`
  header.
- **To test page behaviour (JavaScript, layout, clicks)** use `tools\cdp.ps1`: it drives a headless Edge, reports
  script errors, can do real mouse clicks and save a screenshot (view it with the Read tool). Node.js is not
  installed, so this is also the way to catch JS errors. Use it before telling the owner a UI change works.
- **Loading uses Windows dialogs**, which can't be automated. For tests, run in Development
  (`$env:ASPNETCORE_ENVIRONMENT='Development'` before `Start-Process`) and load a folder with
  `POST /?handler=DevLoadFolder` (form field `folder`, antiforgery header from the load page); it returns `{ url }`.
  Work on **copies** of test MP3s in the scratchpad, never on the owner's music.
- To check what was saved, use `dotnet run tools\inspect-tags.cs inspect <folder|zip> <out.txt>` and read the
  UTF-8 output file.
- To test the published exe as friends would get it, copy `publish\BobTag.exe` **alone** to an empty folder and run it
  from there (e.g. with `--browser --urls ...` and check the CSS/JS URLs return non-empty content).

## Environment notes

- Shell is **Windows PowerShell 5.1**: no `&&`. Embedded quotes in native-command arguments get mangled, so pass
  multi-line or quoted git commit messages with `git commit -F <file>`.
- Console output can garble Japanese text; write output to a UTF-8 file and read that instead when checking non-Latin data.
- Git line-ending warnings (LF → CRLF) are expected and harmless.

## Code conventions

- Page code: `Pages/Index.cshtml(.cs)`, page script `wwwroot/js/tag-editor.js` (plain JS, no build step), Bootstrap 5.
- `*.cshtml.css` files are scoped CSS: they do **not** apply to elements created by JavaScript, nor to tag-helper
  elements (e.g. `<img src="~/...">`, `<a asp-page>`), so style those in `wwwroot/css/site.css`.
- Non-Latin text (Japanese, Korean) must work everywhere. Only strip characters Windows forbids in filenames.
- Desktop window code is in `Desktop/MainForm.cs`. WinForms/System.Drawing implicit usings are removed project-wide
  (they clash with web types), so desktop files import them explicitly.
- Single-file publishing relies on custom targets in `BobTag.csproj` that bundle wwwroot, appsettings and the
  static-asset endpoints manifest into the exe. If the exe serves empty CSS/JS, check those targets first.
- Saving is in `Services/SaveService.cs` (checks, save to BobTag subfolder, overwrite with temp-file swap and two-phase renames) and
  `Services/TagWriter.cs` (ID3v2.3 Unicode, ID3v1 removed, band name to Artist and Album Artist).
- MusicBrainz allows **1 request per second**. `MusicBrainzClient` enforces this app-wide, so keep all MusicBrainz
  calls going through it, and avoid hammering the live API when testing.
