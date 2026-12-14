# Installation Guide

## Docker Data Volume (Do This First For Docker)

If running Jellyfin in Docker, add a persistent volume for ambilight data before installing the plugin:

```yaml
services:
  jellyfin:
    image: jellyfin/jellyfin
    volumes:
      - /path/to/config:/config
      - /path/to/ambilight-data:/config/data/ambilight  # Add this line
```

Or with docker run:
```bash
docker run -v /path/to/ambilight-data:/config/data/ambilight jellyfin/jellyfin
```

## Preferred: Plugin Repository Install

1. Go to **Jellyfin Dashboard** -> **Administration** -> **Plugins** -> **Repositories**
2. Click **Add Repository**
3. Enter:
   - **Repository Name**: `Ambilight`
   - **Repository URL**: `https://raw.githubusercontent.com/gabrielprat/jellyfin-ambilight/refs/heads/master/manifest.json`
4. Save, open **Catalog**, find **Ambilight**, and click **Install**
5. Restart Jellyfin

Use the `manifest.json` of the repository that publishes the release you want — the manifest URL and the
package `sourceUrl` inside it belong to the same repository. Releases from v2.6.0 on are packaged flat;
anything older needs the repair described in
[Fixing a Broken Install](#fixing-a-broken-install-disableuninstall-fails).

## Manual Install (Fallback)

Use this only if you cannot add a plugin repository.

1. Download the latest `jellyfin-plugin-ambilight_x.x.x.zip` from [Releases](https://github.com/gabrielprat/jellyfin-ambilight/releases)
2. **Stop Jellyfin**
3. Create a folder named `Ambilight_<version>` inside the Jellyfin plugins directory — Jellyfin's
   own convention is `<Name>_<Version>`, and a plain `Ambilight/` folder creates an install the
   Dashboard cannot disable or uninstall:
   - Linux: `/var/lib/jellyfin/plugins/Ambilight_<version>/`
   - Windows: `C:\ProgramData\Jellyfin\Server\plugins\Ambilight_<version>\`
   - Docker: `/config/plugins/Ambilight_<version>/`
4. Extract the zip **into that folder**. The archive is flat, so the files land directly inside
   `Ambilight_<version>/`:

   ```text
   plugins/Ambilight_<version>/Jellyfin.Plugin.Ambilight.dll
   plugins/Ambilight_<version>/meta.json
   plugins/Ambilight_<version>/thumb.png
   ```

   If your unzip tool created a nested `Jellyfin.Plugin.Ambilight/` folder, move the files up one
   level and remove that folder — the plugin loads either way, but Jellyfin can only manage a
   version folder that contains the assembly directly
5. Start Jellyfin

## Fixing a Broken Install (Disable/Uninstall Fails)

Releases up to and including v2.5.0 wrapped the payload in a `Jellyfin.Plugin.Ambilight/` directory,
so a repository install left the assembly one level below `plugins/Ambilight_<version>/`. Jellyfin's
`meta.json` in the version folder then records `"assemblies": []`: the plugin plays, but Disable and
Uninstall fail. With Jellyfin **stopped**, flatten the version folder (Docker paths shown):

```sh
cd /config/plugins/Ambilight_2.5.0
mv Jellyfin.Plugin.Ambilight/*.dll Jellyfin.Plugin.Ambilight/*.pdb .
rm -f Jellyfin.Plugin.Ambilight/meta.json Jellyfin.Plugin.Ambilight/thumb.png
rmdir Jellyfin.Plugin.Ambilight
```

Leave the `meta.json` and `thumb.png` at the **root** of `Ambilight_<version>/` untouched — Jellyfin
wrote those files itself and Disable/Uninstall depend on them. Start Jellyfin again.

If the plugin was extracted into a folder named just `Ambilight/` (no version suffix), rename it to
`Ambilight_<version>/` with the server stopped, then apply the same flattening.

To remove the plugin when **Uninstall** does nothing: stop Jellyfin, delete the whole
`Ambilight_<version>/` folder (plus any leftover `Ambilight/` folder), and start Jellyfin again.
Deleting plugin files while the server is running leaves the entry in the Dashboard until a restart.

After updating to a fixed release, check `plugins/` for the old broken folder (for example
`Ambilight_2.5.0/`) and delete it with the server stopped. Jellyfin does not always clean it up, and
its assembly would still be loaded next to the new one — two copies of the same plugin.

## Verification

After installation:
1. Go to **Dashboard** → **Plugins**
2. You should see **Ambilight** in the list
3. Click **Settings** to configure
4. **Disable** and then **Enable** the plugin — both must work without an error. If they do not, the
   version folder layout is wrong; see [Fixing a Broken Install](#fixing-a-broken-install-disableuninstall-fails)

## Next Steps

See the [README](README.md) for configuration instructions.
