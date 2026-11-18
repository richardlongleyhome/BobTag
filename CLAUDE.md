# CLAUDE.md

BobTag is an ASP.NET Core (.NET 10) **Razor Pages** web app for batch-editing MP3 metadata, built in phases.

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
dotnet run --project BobTag\BobTag.csproj --no-launch-profile --urls http://localhost:5199
```

There is no test project. Verify server behaviour with `curl.exe` against a running instance. Razor Pages POSTs need
the antiforgery token: take it from a page's form, and for fetch-style posts send it as the `RequestVerificationToken`
header.

## Environment notes

- Shell is **Windows PowerShell 5.1**: no `&&`. Embedded quotes in native-command arguments get mangled, so pass
  multi-line or quoted git commit messages with `git commit -F <file>`.
- Console output can garble Japanese text; write output to a UTF-8 file and read that instead when checking non-Latin data.
- Git line-ending warnings (LF → CRLF) are expected and harmless.

## Code conventions

- Page code: `Pages/Index.cshtml(.cs)`, page script `wwwroot/js/tag-editor.js` (plain JS, no build step), Bootstrap 5.
- `Index.cshtml.css` is scoped CSS: it does **not** apply to elements created by JavaScript, so style those in
  `wwwroot/css/site.css`.
- Non-Latin text (Japanese, Korean) must work everywhere. Only strip characters Windows forbids in filenames.
- MusicBrainz allows **1 request per second**. `MusicBrainzClient` enforces this app-wide, so keep all MusicBrainz
  calls going through it, and avoid hammering the live API when testing.
