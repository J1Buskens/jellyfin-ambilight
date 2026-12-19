# Release Notes - v2.8.1

## Fixed: The Strip Kept Flickering From a "Ghost" Second Stream

If your ambilight ever flickered or color-shifted on its own — as if two things were driving the
same strip at once — and the server log showed frame numbers jumping backwards, that was an
**orphaned player**: a broadcast loop the plugin had started but later lost track of.

### What was happening

Stopping or reloading the plugin — including Jellyfin's in-process **Restart** and plugin
updates — cancelled background *extraction* work but never stopped the running **ambilight
players**. Each orphan kept streaming to your WLED strip indefinitely. On top of that, the
plugin also dropped its own reference to the orphan, so a subsequent "stop" could no longer
reach it. The only cure was restarting the entire Jellyfin container; the ghost survived every
in-process restart because it was a detached task the shutdown path never cancelled.

### What changed in v2.8.1

- **Nothing is forgotten.** Every player is now held in a global registry and removes itself
  only when its broadcast loop has *truly* ended.
- **Shutdown stops everything.** Stopping or reloading the plugin now cancels and waits for all
  players and loading effects to finish before tearing down — no orphans left behind.
- **One strip, one stream.** Before a player starts, any other live player already driving the
  same WLED `host:port` is stopped, so two streams can never interleave. A stray orphan
  self-heals on your next playback.
- **No more races.** Player start/stop is serialized, closing the window where a player could
  be dropped mid-transition.

### Upgrade Note

No configuration changes and no re-extraction. Update from **Dashboard → Plugins → Catalog**,
then restart Jellyfin. If a ghost stream from before the update is still running, this restart
clears it — and with v2.8.1 it can never come back.
