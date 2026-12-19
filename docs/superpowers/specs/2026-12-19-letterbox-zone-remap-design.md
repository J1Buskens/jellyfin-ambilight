# Letterbox: map LED zones onto the visible picture, not the black bars

Date: 2026-12-19
Status: implemented — approved 2026-12-19 ("Go"); detector unit-tested against synthetic frames (8/8 pass); verified live on The Dark Knight Rises (v2.7.0): log line `letterbox crop ... top 23 / bottom 23 / left 0 / right 0 of 320x180`, user confirmed top/bottom LED rows light up
Repo: `J1Buskens/jellyfin-ambilight`, branch `master`

## Intent and the why

Reported live on 2026-12-19 while testing v2.6.1 with The Dark Knight Rises: the LEDs
respond, but the top and bottom rows stay dark for the whole movie. The film is ~2.40:1,
so on the 16:9 raster ~13% of the height on top and bottom is baked-in black — about 23
rows each at the 320×180 extraction size.

Extraction carves each edge's zone strips out of the *full raster*
(`AmbilightInProcessExtractor.ComputeLedZones`): the top strip is rows 0–12, the bottom
rows 168–180 — both sit **entirely inside the bars**. With the reporter's 269-LED strip
(T85 B86 L46 R46 + 6 corners; corners are excluded from extraction), that is **171 of 263
extracted LEDs (65%) sampling pure black forever**. Only the left/right strips span the
full height, which is why they look alive and the horizontals look dead.

The standard ambilight fix (Hyperion's blackbar detection): find the visible picture area
and map the zones onto that instead of the raster.

## Goals

- On letterboxed (and pillarboxed) content, every edge's LEDs reflect the visible picture.
- Full-frame content is untouched: no bars detected → zones bit-identical to today.
- The measured crop is proven in the server log, not just felt at the strip.

## Non-goals

- No AMb3 format change and no staleness UI. Binaries already extracted — including
  tonight's 68 MB Dark Knight Rises — keep the old mapping until re-extracted.
- No playback changes; the binary layout and UDP mapping are untouched.
- No per-movie or manual crop control.
- No change to corner LEDs (already excluded from extraction).

## Anti-goals

- Cropping into real picture to make dark scenes "work": an over-aggressive threshold
  that clips content is worse than one that leaves a bar row un-cropped.
- Anything the user has to configure per film.

## Approaches considered

- **A. Auto-detect per frame, remap zones onto the active picture area** (chosen by the
  requester). Adapts to aspect changes mid-film, covers letterbox and pillarbox, costs
  nothing on full-frame content.
- **B. Detect once per item, crop statically.** Simpler and cheaper, but breaks on films
  that switch aspect ratios and cannot adapt — weaker for little gain.
- **C. Manual crop setting.** Predictable, but the user would have to know each film's
  bar sizes — the opposite of what a library wants.

## Decided shape (by the requester)

Approach A: detect black bars per frame during extraction and remap the zone rectangles
onto the detected picture area.

## The how

1. **New `Services/Extraction/LetterboxDetector.cs`.** Per-frame detection on the
   320×180 RGB24 buffer:
   - A row counts as a bar row when its **max** luminance is under a threshold (start at
     16/255). Max, not average: one bright pixel disqualifies the row, so leaving a bar
     row un-cropped is always preferred over clipping picture.
   - Scan inward from each edge; a bar must be at least ~2% of that dimension (≈4 px of
     180) to count at all.
   - **Collapse guard:** if the detected picture area would be under 40% of the width or
     height — fade-to-black, a fully black frame — ignore this frame's detection and keep
     the previous crop.
   - **Temporal smoothing:** median of the last 15 detections plus 2 px hysteresis, so the
     crop cannot flicker frame-to-frame. State is per extraction run (fresh instance per
     item), never shared.
   - Columns get the same treatment, so pillarbox/4:3 content works too.
2. **Extractor frame loop** (`AmbilightInProcessExtractor.cs`, ~line 505, between reading
   `frameBuffer` and `ComputeFrameColors`): when the toggle is on, detect and remap the
   zone rectangles **proportionally** onto the active area — the picture becomes the
   virtual screen the strip maps to, so each LED keeps sampling the same *fraction* of
   what the viewer sees. When no bars are detected there is an explicit fast path that
   passes the static zones through unchanged: bit-identical output is a guarantee, not a
   rounding accident. The `IExtractionLogic` implementations stay untouched — zones are
   already just rectangles.
3. **Logging (the proof).** One INFO line at the end of each extraction with the median
   crop: `[Ambilight] Extractor: letterbox crop for "X": top 23 / bottom 23 / left 0 /
   right 0 of 320x180`, or `no letterbox detected`. This is how verification happens
   without touching the strip.
4. **Config.** `AmbilightLetterboxCrop` (bool, default **on**) in the extraction settings
   section; a checkbox in the config page's extraction section wired into load/save like
   the existing `emby-checkbox` settings, with a description that says existing items need
   re-extracting.
5. **Docs.** README settings list, AGENTS.md architecture note, CHANGELOG.

### My calls, not yours

- Proportional remap over "keep strip heights absolute": it keeps each LED's picture
  coverage constant instead of making strips relatively fatter on cropped content.
- Median+hysteresis smoothing over raw per-frame values: bars are constant within a film,
  so the only real signal is noise; smoothing kills it without measurable lag (15 frames
  ≈ 0.5 s).
- Thresholds start where they do (max-lum 16, min bar 4 px, collapse 40%, window 15,
  hysteresis 2 px) and are tuning knobs, not gospel — the live re-extraction is the test.

## What's left to the builder

- Ring-buffer details for the median window; whether to log an extra line when the crop
  changes mid-film (default: the single median line; add change lines only if cheap).
- Exact integer rounding in the remap (must be the identity when active == full raster,
  which the fast path guarantees anyway).

## Verification

- Repo gate: `dotnet build --configuration Release` → 0 warnings, 0 errors. No test suite.
- Regression by construction: full-frame content takes the no-bars fast path → identical
  zones → identical output.
- Live, after the change ships: re-extract The Dark Knight Rises → the log line shows a
  top/bottom crop of ~23 px → watching it lights the top and bottom rows. Then re-extract
  a full-frame title → log says `no letterbox detected` and behaviour is unchanged.
