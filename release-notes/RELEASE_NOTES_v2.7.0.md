# Release Notes - v2.7.0

## Added: Letterbox-Aware LED Zones

On wide films — 2.39:1 blockbusters like *The Dark Knight Rises* — the picture is letterboxed:
black bars are baked into the top and bottom of the frame. Those bars sit exactly where the
top/bottom LED zone strips sample the picture, so on such films **the horizontal rows of your
strip stayed dark for the entire movie** (on one reported strip, 171 of 263 extracted LEDs —
65% — sampled pure black, forever).

Extraction now finds the visible picture area and maps the LED zones onto it, the approach
Hyperion calls blackbar detection:

- **Per-frame bar detection** on the decoded frame: a row/column only counts as a black bar when
  its brightest pixel is still under threshold, so a single bright pixel anywhere in a row
  disqualifies it. Leaving a bar row un-cropped is always preferred over clipping real picture.
- **Zones remap onto the picture** proportionally, so every LED keeps sampling the same fraction
  of what you see. Pillarbox (4:3 on a wide screen) works the same way.
- **Fade-to-black can't break it**: if a frame is so dark the detection would crop away more than
  60% of a dimension, the frame is ignored and the previous crop is kept.
- **No flicker**: the crop is the median of the last 15 detections with hysteresis, so it is
  stable within a film and adapts when the aspect ratio changes mid-movie.
- **Full-frame content is untouched**: no bars detected means the zones are passed through
  unchanged, bit-identical to previous releases.
- **Proof in the log**: every extraction ends with one line —
  `letterbox crop for "The Dark Knight Rises": top 23 / bottom 23 / left 0 / right 0 of 320x180`
  — or `no letterbox detected`.

## New Setting

**Crop letterbox bars** (Extraction section, default **on**) toggles the behaviour. Existing
items keep their old mapping until re-extracted — re-run extraction on a title to apply the fix
to it. Nothing else changes: no playback changes, no format changes, no configuration moves.
