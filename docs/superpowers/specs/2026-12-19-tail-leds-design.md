# Tail LEDs: always-black LEDs at the end of the strip

Date: 2026-12-19
Status: implemented — approved 2026-12-19 ("go"); LedLayout unit-tested against the live mapping (8/8 pass)
Repo: `J1Buskens/jellyfin-ambilight`, branch `master`

## Intent and the why

The user's WLED is configured for **300 LEDs**; the screen layout (83+84+45+46 edges + 6 corner
LEDs) produces a **264-LED payload**. The last 36 WLED indices (264–299) — the physical tail of
the strip, where the chain ends after the left edge — are therefore **never written by the
plugin**: they keep whatever state WLED had, and the loading effect / failure flash would light
them if the payload ever covered them. The user is testing strip lengths and wants those tail
LEDs to **always stay black**.

Why not the existing knobs:

- **Top-left corner LEDs** sit at the *start* of the walk (the top-edge side of the data input,
  payload positions 0..N-1). The tail is at the *end* (the left-edge side, the last payload
  positions). Same physical corner region, opposite sides of the data input — and with
  `InputPosition: 0` the payload maps 1:1 onto WLED indices, so counting the tail as TL corner
  would black out the first 36 top-edge LEDs, shift every color by 36, and leave the real tail
  showing left-edge colors.
- **Gap** blanks positions *within* the payload; the tail is not in the payload at all. The gap
  would wrap around and blank the top edge instead.

## Goals

- Optional per-mapping `TailLeds` count: the last N payload positions are always black.
- Strictly black — playback frames, the loading effect, and the failure flash all leave the tail
  dark.
- Pinned to the end: rotation (`InputPosition`) and reversal (`Reversed`) never move the tail.
- Zero behavior change when `TailLeds = 0` (the default): existing configurations are untouched.

## Non-goals

- No change to extraction, the AMb3 format, or edge/corner semantics.
- No per-mapping "tail on one side only" variants (a second tail at the *start* of the strip is
  already expressible as TL corner LEDs).
- No userscript change (standalone asset, unrelated to the plugin build).

## Approaches considered

- **A. Corner-style:** tail joins `BuildSourceIndexMap` as `-1` entries at the end of the walk.
  Smallest diff, but the tail then rotates with `InputPosition` and the loading/failure effects
  light it like corners — "always black" fails during effects. Rejected by the requester.
- **B. Pinned tail (chosen):** the tail lives outside the source-index map entirely. Every
  payload gets N zero LEDs appended *after* reversal/rotation/gap, and the effects animate/flash
  only the mapped region.

## The how

1. **`PluginConfiguration.DeviceMapping`**: new `TailLeds` (int, default 0) with a doc comment,
   placed with the other physical-layout fields.
2. **`Services/LedLayout.cs`**:
   - `PhysicalLedCount` = edges + corners + `Math.Max(0, TailLeds)` — the payload length; this is
     what the config page tells the user to set in WLED.
   - New `MappedLedCount` = edges + corners — the colored region the effects may animate.
   - `BuildSourceIndexMap` is untouched: the tail is not a mapped LED.
3. **`Services/AmbilightInProcessPlayer.cs`** (main loop, after the gap-blanking step):
   - `tailLeds = Math.Max(0, mapping.TailLeds)`; if > 0, append `tailLeds * 3` zero bytes after
     reversal/rotation/gap have produced `frameToSend`. The tail is never rotated, reversed, or
     smoothed — it is appended to the finished mapped frame.
   - Exit blank covers `totalTgt + tailLeds` LEDs (all zeros anyway).
   - Debug line reports the tail count alongside corners.
   - `SendLoadingEffectAsync(host, port, totalLeds, mappedLeds, ...)`: the rotating ochre segment
     cycles `rotation % mappedLeds` and its size derives from `mappedLeds`; the buffer spans
     `totalLeds` so the tail region stays zero.
   - `SendFailureFlashAsync(host, port, totalLeds, mappedLeds, ...)`: the red frame covers only
     the first `mappedLeds` LEDs; the rest of the buffer stays black.
4. **`Services/AmbilightPlaybackService.cs`**: the three effect call sites pass
   `PhysicalLedCount` (payload) plus the new `MappedLedCount` (animation range). The debug log on
   player start mentions the tail count.
5. **`Configuration/configPage.html`**: "Tail LEDs" number input in the mapping row's main grid
   (`.mapping-tail`); value load, `collectDeviceMappings` (`TailLeds`), and the live total now
   sums it and reads "(edges + corners + tail)".
6. **Docs**: README device-mapping list (a Tail bullet next to the corner bullet), AGENTS.md LED
   ordering note, CHANGELOG `[Unreleased]`.

### My calls, not yours

- Tail appended **after** gap blanking: gap positions are screen-edge coordinates and must keep
  meaning the same thing with a tail present.
- Effects keep their signature shape but take `(totalLeds, mappedLeds)`; degenerate
  `mappedLeds <= 0` falls back to animating the whole payload (only reachable with an empty
  layout, where there is nothing to protect anyway).
- `TailLeds` is clamped non-negative everywhere it is read; no upper bound (WLED's own limit is
  the real ceiling).

## Verification

- Repo gate: `dotnet build --configuration Release` → 0 warnings, 0 errors. No test suite.
- Regression by construction: `TailLeds = 0` → `PhysicalLedCount` unchanged, no append, effects
  get `mappedLeds == totalLeds` → identical payloads to today.
- Live, after shipping: set the user's mapping `TailLeds = 36` (WLED 300 − payload 264), restart
  playback — the last 36 LEDs stay black through the loading effect and the movie; the mapped
  region is unchanged; the config page total reads 300.
