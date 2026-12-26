# Release Notes - v2.8.3

## Fixed: The Bright Flash on the Wall at Every Scene Change

If your ambilight flashed brighter on the wall — a quick pulse that faded back over
about a fifth of a second — every time the scene on screen changed (a cut, a camera
move, an explosion), this release fixes it. The flash was most visible in dark
scenes and during fast motion, even when the picture on the TV stayed clean.

### What was happening

The player smooths colours with an exponential moving average (EMA) so the strip
glides instead of jumping. To keep cuts snappy, a *scene-change reset* makes the
player skip the blending for one frame and snap straight to the new scene.

The reset had a scale mismatch: it re-seeded the smoothing accumulator with the
**raw source bytes**, while the frame it blends toward is the **gamma-processed**
value (your gamma, saturation, and the linear-light handling). With gamma above 1 —
the default, and the path linear-light extractions use — processing darkens
midtones heavily (a channel value of 130 comes out around 58). So on every scene
change the strip jumped to roughly *halfway between the raw and the processed
colour* — much brighter than the scene it had just cut to — and then settled back
over the next two or three frames as the accumulator converged. That one-frame
overshoot, decaying over ~0.12 s, is the flash.

The same mismatch explains the other symptoms:

- **Dark scenes flashed hardest in relative terms.** Gamma darkens dark values the
  most (30 → ~2), so a cut in a dark scene more than doubled the strip's brightness
  for a frame — very visible on a dark wall.
- **Fast motion looked washed out.** During a long camera move nearly every frame
  counts as a "scene change", so the reset fired frame after frame and the strip
  never settled to the processed colours — it ran brighter than intended.
- **Playback start popped** instead of beginning cleanly at the processed level.

The extracted data was never at fault: the `.bin` files are clean, and this is
purely a player-side smoothing bug. It is also a different code path from the
v2.8.2 delta-decoding fix, which is why the colours were already correct while the
flash still happened.

### What changed in v2.8.3

- On a scene-change reset — and on seek and at playback start — the player now
  snaps the accumulator to the **processed** value of the current frame, the same
  scale it blends toward. The cut is still instant (the original intent of the
  reset), but there is no overshoot: the strip shows exactly the new scene's
  colours, with no flash and no decay tail.
- Diagnosed from a live capture of the plugin's UDP output during playback: every
  bright spike on the wire landed exactly on a scene-cut frame of the extracted
  data (14 of 14 in a 60-second window), each with the same one-frame rise and
  ~3-frame decay — the signature of the reset overshoot, not of the picture.

### Upgrade Note

**No configuration changes and no re-extraction.** This is a player-side fix only —
all existing items start working immediately. Update from **Dashboard → Plugins →
Catalog**, then restart Jellyfin.
