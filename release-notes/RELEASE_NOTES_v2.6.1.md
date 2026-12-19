# Release Notes - v2.6.1

## Fixed: An Unwritable Data Folder No Longer Fails Silently

When the configured data folder cannot be created or written, every metadata write failed with
`UnauthorizedAccessException` — and nothing told you. The exception was swallowed by the storage
service, no status ever reached disk, and the extraction manager showed the item as **Pending**
forever while `POST /Ambilight/Extract` still answered `202 Extraction started in background`. The
only trace was an error line in the server log.

This bites any install where the folder cannot be created at the path you gave it: a read-only root
filesystem, a non-root container, or the old default `/data/ambilight` on the TrueNAS Jellyfin app,
where `/data` does not exist and cannot be created at the container root.

Now:

- **Extract fails with the reason.** `POST /Ambilight/Extract/{itemId}` and
  `POST /Ambilight/ExtractAllPending` verify the data folder is writable before starting anything
  and answer **HTTP 500 with the real message** (including which path was refused) instead of
  accepting the request. The manager's toast shows that message.
- **A dead extraction can never render as Pending.** The storage service records metadata writes
  that never reached disk, and both status endpoints report them as `failed` with the reason. The
  manager's Failed row shows the reason — truncated inline, full text as a tooltip.
- **The server log warns at startup** when the data folder is not writable, instead of only on the
  first extract click.

## Changed: Default Data Folder

The default is now **`/config/data/ambilight`** instead of `/data/ambilight`. That is Jellyfin's own
data directory: writable and persistently mounted in every container flavour, and it is what the
Docker instructions in README and INSTALLATION already told you to mount. `PluginConfiguration.DefaultDataFolder`
is now the single source of truth, so the code, the config page and the docs can no longer disagree.

Configurations with an explicit folder keep it — nothing is migrated and no existing data moves.

## Upgrade Note

If you pointed the data folder at a path your server cannot write, extraction still will not work
until you change it: open the plugin's configuration page and pick a writable folder with **Browse**.
The error now names the refused path, so you do not have to guess. If you were extracting into
`/data/ambilight` on an install where that worked, your settings are untouched and your binaries
stay where they are.
