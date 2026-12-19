# Data folder: fail loudly, and a writable default

Date: 2026-12-19
Status: approved, implemented (build clean; live-server verification pending a v2.6.1 release)
Repo: `J1Buskens/jellyfin-ambilight`, branch `master`

## Intent and the why

On 2026-12-19 a user on TrueNAS (Jellyfin 12.4 app, Docker) clicked **Extract** in the
extraction manager. The row jumped Queued → Pending and stayed there; nothing was ever
extracted. The server log showed every attempt dying on the same exception:

```
[ERR] AmbilightStorageService: Failed to write ambilight metadata for item "…"
System.UnauthorizedAccessException: Access to the path '/data' is denied.
 ---> System.IO.IOException: Permission denied
   at System.IO.Directory.CreateDirectory(String path)
   at AmbilightStorageService.SaveOrUpdateItem(…) line 123
[ERR] AmbilightExtractorService: [Ambilight] Extraction exception for "…"
   at RunExtractorForItemAsync(…) line 298
```

The default data folder is `/data/ambilight` (`PluginConfiguration.cs:65`). In that
container `/data` cannot be created at the root, so:

- `SaveOrUpdateItem` catches the exception and only logs it — the metadata file is never written;
- `POST /Ambilight/Extract/{itemId}` still returns **202 "Extraction started in background"**;
- the manager paints "Queued" optimistically on click, then 500 ms later polls
  `/Ambilight/Status/{id}`, gets **no `ExtractionStatus` at all** (no file to read), and its
  renderer's default for "no status" is **Pending** — that is the instant Queued→Pending jump;
- the extractor's own `failed` status cannot be persisted either, for the same reason;
- the only trace of any of this is an error line in the server log.

The user cannot learn from the UI that their data folder is unwritable.

## Goals

- An extract click on an unwritable data folder fails immediately, with the real reason,
  in the API response and in the manager.
- A metadata write that fails is never invisible: the item shows **Failed** with the reason
  instead of Pending forever.
- The out-of-the-box default is writable and persistent in a standard Jellyfin container.

## Non-goals

- No automatic migration or silent rewriting of an existing config that points at an
  unwritable folder. The settings page already has a folder browser; moving someone's data
  path behind their back is worse than telling them.
- No change to queued/extracting/completed semantics, concurrency, or the AMb2/AMb3 formats.
- No new settings page section.

## Anti-goals

- Letting `SaveOrUpdateItem` throw into background callers (the extractor's `finally` block,
  the scheduled task): that trades a silent failure for a crashed worker.
- A UI-only health banner: the API would still return 202 for an extraction that is dead on
  arrival.

## Approaches considered

- **A. Pre-flight writability check in the API + in-memory failure cache in storage**
  (chosen). The endpoints that start work verify the folder first and fail with the real
  message; storage records writes that did not reach disk so the status API can report
  Failed instead of silence.
- **B. Propagate the write exception from `SaveOrUpdateItem`.** Rejected: every background
  caller (extractor `finally`, scheduled task, auto-extract on item add) would have to
  handle it, and one unhandled throw kills a worker loop.
- **C. UI-only: a "storage not writable" banner.** Rejected as the primary fix — it leaves
  the silent 202 in place, which is what made this bug hard to diagnose.

## Decided shape (by the requester)

- "Fail loudly at the source": the extract endpoints check the folder before returning 202.
- The default data folder becomes `/config/data/ambilight`.

## The how

1. **One source of truth for the default.** Add `PluginConfiguration.DefaultDataFolder`
   (const, `/config/data/ambilight`) and use it in `PluginConfiguration.cs:65`,
   `AmbilightStorageService.GetDataFolder()` (line 41) and the three controller fallbacks
   (lines 105, 227, 487). Replace the `/data/ambilight` literals in the config page
   (lines 128, 137, 316, 352, 430, 441, 490) and the docs that state the default
   (`AGENTS.md:20`, `README.md:145`, `specs/constitution/tech-stack.md:66`).
   `/config` is Jellyfin's own data dir in every container flavour and is already mounted
   persistently; the README/INSTALLATION Docker instructions already tell users to mount
   `/config/data/ambilight`, so the default and the docs finally agree.
2. **Writability probe.** A private controller helper creates the folder, then writes and
   deletes a uniquely-named probe file, returning the exception message on failure.
   `POST /Ambilight/Extract/{itemId}` calls it before firing the background task and returns
   **500 `{ error, detail }`** instead of 202 when it fails.
3. **Visible failures.** `AmbilightStorageService` keeps a
   `ConcurrentDictionary<string, string>` of write failures keyed by item id: `SaveOrUpdateItem`
   records the message in its catch and removes the entry after a successful write. A new
   `TryGetWriteFailure(itemId, out message)` is consulted by both status endpoints when the
   disk item is missing or carries no status, which then report `ExtractionStatus="failed"`
   plus `ExtractionError=message`.
4. **Manager shows the reason.** In `createVideoRow`, the failed branch appends
   `ExtractionError` (escaped, truncated inline, full text in a `title` tooltip) instead of a
   bare "Failed". The `extractAllPending` handler surfaces the 500's message in its toast
   instead of a generic "started".

### My calls, not yours

- `ExtractAllPending` gets the same pre-flight check. It has the identical silent failure
  (the scheduled task would die the same way) and the same button sits one row above.
- A one-time **startup warning**: `AmbilightEntryPoint.StartAsync` runs the probe once and
  `LogWarning`s the reason when the folder is not writable, so the cause is in the log at
  boot rather than only on the first extract click.
- Known limitation of the in-memory cache: it is per-process, so after a restart an item
  whose write failed before it goes back to showing Pending. The pre-flight check means a
  new extract cannot silently enter that state, and the startup warning covers the boot case.
- The probe costs one tiny file write per extract click; on a slow network mount that is
  still negligible next to spawning ffmpeg.

## Builder calls (settled during implementation)

- Probe file name: `.ambilight-write-probe-{guid:N}.tmp` inside the data folder, deleted in a
  `finally` so it does not survive a failure. It cannot collide with `{itemId}.bin` or
  `{itemId}.ambilight.json`.
- Response shape: the anonymous `{ error }` the other failure paths in the controller already
  use, with the folder path appended to the message so the user can see *which* path failed.
- The probe lives in one place, `Services/AmbilightDataFolder.cs` (`Resolve()` + `VerifyWritable()`),
  so the controller and the startup check cannot drift.
- Inline truncation: 80 characters, full text in the `title` tooltip.
- `ClearWriteFailure` was dropped: a successful write already removes the recorded failure, so
  the method had no caller.

## Verification

- Repo gate: `dotnet clean --configuration Release && dotnet restore && dotnet build --no-restore --configuration Release`
  → **0 warnings, 0 errors** (done 2026-12-19). There is no test suite.
- Still to do, after a v2.6.1 release on the reporting user's server: point the setting at an
  unwritable path, click Extract, confirm a 500 carrying the reason and a Failed row that shows
  it; point it back at `/config/data/ambilight` and confirm an extraction completes.
  The 2026-12-19 incident itself is the reproduction: `/data/ambilight` on the TrueNAS app.
