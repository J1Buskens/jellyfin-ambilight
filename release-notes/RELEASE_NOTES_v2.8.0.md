# Release Notes - v2.8.0

## Added: Tail LEDs — Always-Black LEDs at the End of the Strip

When your WLED strip is longer than your screen layout, the LEDs at the end of the chain —
after the left edge, where the strip terminates — sit beyond the payload the plugin sends.
They are never written, so they keep whatever state WLED happened to have, and any effect
that does cover them lights them up.

Each WLED device mapping now has an optional **Tail LEDs** count for exactly those LEDs:

- **Always black.** The tail is appended to every payload as zeros, so the payload covers
  the whole strip and the tail can never show leftover color.
- **Never mapped.** Tail LEDs take no part in the color mapping — the picture stays exactly
  where it was. No shifting: the tail is simply more LEDs after the last one.
- **Pinned to the end.** `Input Position` and `Reversed` never move the tail; it stays at
  the physical end of the strip.
- **Never lit by effects.** The loading spinner and the failure flash animate only the mapped
  region (edges + corners); the tail stays black through them too.
- **The config page total tells you what to set in WLED.** The per-mapping summary now reads
  *edges + corners + tail* — e.g. `83 + 84 + 45 + 46 + 6 corners + 36 tail = 300 LEDs`.

## Upgrade Note

**Tail LEDs** defaults to **0** — existing configurations are byte-identical and nothing
changes until you enter a count. To use it: open the plugin's configuration page, set
**Tail LEDs** on your device mapping to `WLED LED count − (edges + corners)`, and save.
No re-extraction needed; the change is playback-side only.
