// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Jellyfin Ambilight Contributors
// This file is part of Jellyfin Ambilight Plugin.
// Jellyfin Ambilight Plugin is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.IO;

namespace Jellyfin.Plugin.Ambilight.Services;

/// <summary>
/// Resolves the ambilight data folder and verifies it is usable.
///
/// A folder that cannot be created or written makes extraction impossible, and the failure is
/// otherwise invisible: <see cref="AmbilightStorageService.SaveOrUpdateItem"/> swallows the write
/// exception, so no metadata ever reaches disk and the extraction manager renders the item as
/// Pending forever. Callers that start work therefore verify the folder first and fail with the
/// real reason.
/// </summary>
public static class AmbilightDataFolder
{
    /// <summary>
    /// The configured data folder, or <see cref="PluginConfiguration.DefaultDataFolder"/> when
    /// nothing is configured. Read live from the plugin configuration: it is hot-reloaded.
    /// </summary>
    public static string Resolve()
    {
        var folder = Plugin.Instance?.Configuration?.AmbilightDataFolder?.Trim();
        return string.IsNullOrEmpty(folder) ? PluginConfiguration.DefaultDataFolder : folder!;
    }

    /// <summary>
    /// Creates the data folder if needed and writes then deletes a probe file inside it.
    /// Returns <c>null</c> when the folder is usable, or the reason it is not.
    /// </summary>
    public static string? VerifyWritable()
    {
        var folder = Resolve();
        var probePath = string.Empty;
        try
        {
            Directory.CreateDirectory(folder);
            probePath = Path.Combine(folder, ".ambilight-write-probe-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(probePath, "ambilight");
            return null;
        }
        catch (Exception ex)
        {
            return $"{ex.Message} (data folder: {folder})";
        }
        finally
        {
            if (probePath.Length > 0)
            {
                try { File.Delete(probePath); } catch { /* the probe is harmless if it cannot be removed */ }
            }
        }
    }
}
