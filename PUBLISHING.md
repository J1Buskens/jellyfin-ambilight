# Publishing Guide

This guide explains how to publish new releases of the Jellyfin Ambilight Plugin.

## Prerequisites

- Push access to the GitHub repository
- Git configured locally
- .NET 8 SDK installed

## Release Process

### 1. Update Changelog

The version comes from the git tag — nothing version-related is hard-coded in the repo:

1. **CHANGELOG.md**
   - Add a new section for the version
   - List all changes since last release
2. **release-notes/RELEASE_NOTES_vX.Y.Z.md** (optional but recommended)
   - Used as the GitHub release body and as the `changelog` field in manifest.json

Do **not** set `<AssemblyVersion>`/`<FileVersion>` in the csproj. The release workflow injects the
tag value with `-p:Version/-p:AssemblyVersion/-p:FileVersion`; Jellyfin compares the version in
manifest.json with the assembly version, so a hard-coded number drifts and leaves the Dashboard
showing a permanent "update available" (or none at all).

### 2. Commit Changes

```bash
git add .
git commit -m "Release vX.Y.Z"
git push origin master
```

### 3. Create and Push Tag

```bash
git tag vX.Y.Z
git push origin vX.Y.Z
```

Use `vX.Y.Z` or `vX.Y.Z.W`; the workflow rejects anything else. The leading `v` is stripped, so the
assembly version, the zip name, the release asset name and manifest.json all carry the same plain
`X.Y.Z`.

This will automatically trigger the GitHub Actions workflow that:
- Builds the plugin with the tag version
- Creates a release package (zip file)
- Verifies the package layout (see below) and fails the run if it is wrong
- Calculates the MD5 checksum
- Creates a GitHub release

### 4. Manifest.json is Updated Automatically

The manifest.json file is **automatically updated** as part of the release workflow. When you push a tag, the workflow will:

1. Build the plugin
2. Create the release with the zip file
3. Calculate the MD5 checksum
4. **Prepend** the new version to the `versions` array in manifest.json (with changelog from `release-notes/RELEASE_NOTES_vX.Y.Z.md`), keeping all previous versions
5. Commit and push the changes

**No manual action required!** Do not manually add a new version to manifest.json before releasing—the workflow adds it and deduplicates by version so the same version is never listed twice.

## Package Layout (Read Before Touching The Packaging Steps)

Jellyfin's `InstallationManager` unzips the release asset into `plugins/<Name>_<Version>/` — a folder
**it** computes from the assembly version. Therefore the archive root must be exactly the contents of
that folder: no wrapper directory, no directory entries at all.

```text
jellyfin-plugin-ambilight_X.Y.Z.zip
├── Jellyfin.Plugin.Ambilight.dll
├── Jellyfin.Plugin.Ambilight.pdb
├── meta.json
└── thumb.png
```

Rules the workflow enforces (the `Verify package layout` step fails the build otherwise):

- Zip the files **by name from inside the staging directory**; never `zip -r foo.zip Jellyfin.Plugin.Ambilight`
  or `zip -r foo.zip ..`. A wrapper directory still loads (Jellyfin searches subfolders for DLLs) but the
  version folder's `meta.json` records `"assemblies": []`, and Disable/Uninstall then break — this was
  issues #17 and #33.
- Never name the folder yourself (e.g. `Ambilight_2.5.1/`): Jellyfin appends `_<Version>` itself and a
  hard-coded name goes stale on the next release.
- Ship only the four files above. `Jellyfin.Plugin.Ambilight.runtimeconfig.json` and
  `*.deps.json` are produced by the build (`GenerateRuntimeConfigurationFiles=true`) but must **not** be
  packaged — Jellyfin hosts the plugin in its own process with its own runtime config.
- `meta.json` in the zip is only read for manual installs. On a repository install Jellyfin writes its
  own `meta.json`/`thumb.png` at the version-folder root; those two files belong to Jellyfin.
- `targetAbi` is a **floor, not a ceiling**: Jellyfin hides a catalogue entry when the server version is
  below it, and ignores it for newer servers. Keep `10.10.0.0` (oldest ABI this plugin builds against,
  oldest tested server); bump it only when the build target changes. Everything is currently reported
  against Jellyfin 12.x on the `net8.0` target.

## Repository URL

Users can add your plugin repository to Jellyfin:

**Repository URL:** `https://raw.githubusercontent.com/gabrielprat/jellyfin-ambilight/master/manifest.json`

## Verification

After publishing, verify:
1. Release appears on GitHub releases page
2. Zip file is attached to release
3. Manifest.json is accessible at the raw GitHub URL
4. Plugin can be installed from the repository in Jellyfin
