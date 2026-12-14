# Release Notes - v2.6.0

## Per-Corner LED Counts

Each WLED device mapping now has **Top-left**, **Top-right**, **Bottom-right** and **Bottom-left**
corner settings. Use them when your strip has LEDs that only bend around a corner instead of running
along an edge:

- Corner LEDs are counted **on top of** the four edge counts, stay black, and are excluded from the
  colour mapping, so the remaining LEDs line up with the screen edges instead of being stretched and
  shifted along the picture.
- The LED count in WLED must be the four edge counts **plus** the four corner counts; the config page
  shows that total for every mapping.
- Corner counts default to `0`, so existing configurations keep behaving exactly as before.

## Reversed LED Direction

A mapping can be marked **Reversed** when the strip is wired counterclockwise (starting from the
bottom-left and travelling up the left edge, for example). The frame is mirrored before it is sent to
WLED, so the colours land on the correct side without re-wiring or re-ordering the strip.

## Fixed: Plugin Could Not Be Disabled or Uninstalled (issues #17 and #33)

Release packages up to and including v2.5.0 wrapped their payload in a
`Jellyfin.Plugin.Ambilight/` folder. Jellyfin unpacks a plugin package into the
`plugins/Ambilight_<Version>/` folder it creates itself, so the assembly ended up one level below the
folder Jellyfin manages: the plugin loaded and played fine, but Disable and Uninstall in the
Dashboard did nothing.

v2.6.0 packages the assembly, `meta.json` and `thumb.png` at the archive root, and CI now rejects a
package that contains a wrapper folder, a missing assembly, or files that must not ship.

**If you installed v2.5.0 or earlier from the repository**, update to this release and then remove the
old, still-nested version folder while Jellyfin is stopped — otherwise its assembly stays loaded next
to the new one:

```sh
# Docker paths; stop Jellyfin first
rm -rf /config/plugins/Ambilight_2.5.0
```

Alternatively, keep the old version and flatten it instead — see [INSTALLATION.md](INSTALLATION.md).
