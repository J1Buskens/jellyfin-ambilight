# Corner LED skips (per device mapping)

Date: 2026-12-14
Status: approved, implemented
Repo: fork of `gabrielprat/jellyfin-ambilight` (`J1Buskens/jellyfin-ambilight`), branch `master`

## Intent and the why

LED strips mounted around a TV commonly use a few LEDs at each corner that only
bend around the corner: they are physically there, but they do not face any screen
edge. Today the plugin's only per-device layout numbers are Top/Right/Bottom/Left,
so those corner LEDs have to be counted inside an edge. The proportional
resampling then spreads edge colors over them and shifts every LED after them out
of place. Add a per-corner LED count to each WLED device mapping so corner LEDs are
excluded from the color mapping.

## Goals

- Per-corner LED counts on each device mapping: top-left, top-right, bottom-right,
  bottom-left.
- Corner LEDs take no part in the color mapping and output black.
- Edge counts keep meaning exactly "LEDs facing this edge", so a user can count
  their strip edge by edge.
- Corner counts of `0` (the default) keep current behaviour byte-for-byte, so every
  existing config keeps working unchanged.

## Non-goals

- No extraction-side changes: extracted binaries keep describing a corner-free
  chain of screen edges. No re-extraction needed.
- No per-corner brightness or blending.
- No change to how `Reversed`, `Input Position` or `Gap` work, other than them now
  counting the full physical LED total.

## Anti-goals

- A fix that only blacks out corner positions while still letting them consume
  mapping slots: colors would stay stretched and shifted.

## Decided shape (by the requester)

- Corner LEDs are **extra** LEDs, added on top of the edge counts. The frame sent to
  WLED is `top + right + bottom + left + all four corners` long, which must match
  the LED count configured in WLED.
- Corner LEDs are **black**, like gap LEDs.

## Approaches considered

1. **Precomputed LED index map (chosen).** A small helper builds, once per playback
   session, an array of `physical LED index -> source LED index`, with `-1` for
   corner slots. The player's per-frame loop reads that array instead of computing
   `(t * totalSrc) / totalTgt` inline, and the same helper gives the one true
   physical LED count used by the loading effect, failure flash and blank frames.
   Tradeoff: one new file plus an array allocation per playback session; in return
   the mapping rule lives in a single place and the loop gets simpler.
2. **Post-process blackout, like the existing gap.** Build the frame with today's
   proportional map over all LEDs, then zero the corner positions. Much less code,
   but it keeps the corners inside the mapping domain, so the stretch-and-shift
   problem is not fixed. Rules itself out via the anti-goal above.
3. **Resample each edge independently** against its own source edge. More precise
   when source and device layouts differ a lot, but it changes output for every
   existing setup, since today's single proportional pass intentionally blends
   across corner boundaries. Out of scope here.

## The how

### Chain order

The logical chain is walked clockwise from the top-left, in the same coordinate
system `Input Position` and `Gap Position` already use. Each corner run sits
immediately before the edge it leads into:

```
[TL corner] [Top] [TR corner] [Right] [BR corner] [Bottom] [BL corner] [Left]
```

With all corner counts `0` this is exactly the order used today.

`Input Position` keeps meaning "chain index of physical LED 0". If the data cable
enters at the first LED of the top edge and the top-left corner LEDs physically sit
at the end of the left run, `Input Position` is set to the top-left corner count.

### Mapping math

- `mappedLeds = Top + Right + Bottom + Left` (edge LEDs only, the mapping domain)
- `physicalLeds = mappedLeds + TL + TR + BR + BL` (UDP payload length)
- For mapped slot `k` in chain order: `srcIdx = (k * totalSrc) / mappedLeds` —
  the same proportional rule as today, but over edge LEDs only.
- Corner slots: `-1` → written as black.

### Data model

`DeviceMapping` gains four `int` properties, default `0`, clamped to `>= 0` when
read: `TopLeftCornerLeds`, `TopRightCornerLeds`, `BottomRightCornerLeds`,
`BottomLeftCornerLeds`.

### Code touched

- `PluginConfiguration.cs` — the four new `DeviceMapping` properties.
- `Services/LedLayout.cs` (new) — `PhysicalLedCount(mapping)` and
  `BuildSourceIndexMap(mapping, totalSrc)` returning the `int[]` described above.
  Keeps the corner rule in one place instead of repeating the sum, as the four
  current call sites in `AmbilightPlaybackService` do today.
- `Services/AmbilightInProcessPlayer.cs` — `totalTgt` becomes the physical count;
  the map is built once next to the existing target-count resolution; the per-frame
  loop and the EMA seeding read the map. Reverse, rotate, gap and blank-on-exit
  keep working on the physical total unchanged.
- `Services/AmbilightPlaybackService.cs` — the four `Top+Bottom+Left+Right` sums
  become `LedLayout.PhysicalLedCount(mapping)`.
- `Configuration/configPage.html` — a collapsible "Corners" section per mapping
  row, shaped like the existing "Gap" section: four number inputs (Top-left,
  Top-right, Bottom-right, Bottom-left), each `min="0"`, with helper text saying
  these LEDs are added on top of the edge counts and stay black. Wired into the
  row defaults and `collectDeviceMappings()`.
- `README.md` — device mapping list gains the four corner settings and the
  "WLED LED count must be edges + corners" note.
- `CHANGELOG.md` — entry under `Unreleased` / `Added`.

### My calls, not the requester's

- The chain order convention and the `Input Position` note above, chosen so a
  config with zero corners is unchanged.
- Putting the math in a new `Services/LedLayout.cs` helper rather than in
  `DeviceMapping`, so nothing computed is written to the plugin config JSON.
- Corners get their own collapsible UI section instead of four more boxes in the
  already crowded top row.
- No new unit tests: the repo has no test suite; the gate is a clean Release build
  (`dotnet restore && dotnet build --no-restore --configuration Release`, 0 warnings,
  0 errors).

## Verification

- Clean Release build with 0 warnings / 0 errors.
- Manual check on the requester's strip: corner counts > 0 line each edge up with
  the physical edge, corner LEDs stay black, existing configs (corner counts 0)
  look exactly as before.
