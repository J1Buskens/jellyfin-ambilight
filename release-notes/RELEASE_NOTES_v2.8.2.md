# Release Notes - v2.8.2

## Fixed: The Wrong-Colours Flash Around the Strip at Camera Changes

If your ambilight ever flashed out-of-place colours — often bright, around the whole
strip — every time the camera moved or the scene on screen changed, and then settled
back to the right colours a moment later, this release fixes it.

### What was happening

AMb3 files store most chapters as *deltas*: instead of full LED frames, each chapter
after a keyframe records only the LEDs that changed, plus their new colours. The
extractor encodes every delta frame against a fixed reference — the last frame of the
most recent keyframe chapter — exactly as the format specifies.

The player, however, never rebuilt those frames correctly:

- It handed the decoder the delta payload **without its 2-byte changed-count header**,
  so the decoder misread the first LED index as the count and gave up immediately.
  The result: **every delta frame came out as the bare reference frame** — the strip
  showed colours frozen at whatever was on screen when the last keyframe was written.
  With bigger deltas the shifted parsing could even paint stray garbage colours on
  random LEDs.
- It also chained each decoded frame onto the next one as the new base, while the
  encoder used the fixed keyframe reference. Even once the first bug is fixed, that
  chaining leaves stale colours at chapter boundaries and during motion.

Static scenes (dialogue) hid the bug — the frozen reference looked roughly right when
nothing moved. The moment the camera moved or the scene changed within a shot, the
frozen/stale colours became visible wrong colours around the whole strip, snapping
back to correct only when the next keyframe chapter arrived (a cut, or a scene change
large enough to force one). That is exactly the "flash at every camera change, then
settles" symptom.

### What changed in v2.8.2

- The player now passes the **full delta payload** (count + entries) to the decoder,
  so changed LEDs are actually applied.
- Delta frames are decoded against the **last keyframe** — the fixed reference the
  extractor used — with **no chaining**, per the AMb3 spec.
- Verified with a round-trip simulation of the real encode/decode code: before the
  fix, moving content decoded up to ~220/255 off per channel with dozens of LEDs
  stale at once; after the fix, every frame stays within the ±10 threshold the format
  is designed around.

### Upgrade Note

**No configuration changes and no re-extraction.** Every AMb3 file already on your
server was encoded correctly — only the decoding was broken, so all existing items
start working immediately. Update from **Dashboard → Plugins → Catalog**, then
restart Jellyfin.
