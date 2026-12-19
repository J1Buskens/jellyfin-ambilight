// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Jellyfin Ambilight Contributors
// This file is part of Jellyfin Ambilight Plugin.
// Jellyfin Ambilight Plugin is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System.Collections.Generic;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.Ambilight
{
    public class PluginConfiguration : BasePluginConfiguration
    {
        public string JellyfinBaseUrl { get; set; } = string.Empty;
        public string JellyfinApiKey { get; set; } = string.Empty;
        
        // Extraction
        public string ExtractionPriority { get; set; } = "newest_first";
        public bool ExtractNewlyAddedItems { get; set; } = true;
        public int MaxConcurrentExtractions { get; set; } = 1;
        public string HardwareAcceleration { get; set; } = "auto"; // "auto", "none", "vaapi", "qsv", "cuda", "videotoolbox"
        
        // WLED Device Mappings
        public string DeviceMatchField { get; set; } = "DeviceName";
        public List<DeviceMapping> DeviceMappings { get; set; } = new();
        
        // Ambilight Extraction Settings (for creating binary files)
        public int AmbilightTopLedCount { get; set; } = 89;
        public int AmbilightBottomLedCount { get; set; } = 89;
        public int AmbilightLeftLedCount { get; set; } = 49;
        public int AmbilightRightLedCount { get; set; } = 49;

        /// <summary>
        /// Which per-zone extraction logic to use when creating binary files.
        /// "edge_weighted" (default) biases each zone toward high-contrast pixels with Sobel edge
        /// detection and rescales by relative luminance; "linear_light_average" takes a plain mean of
        /// every pixel in linear light. Changing this requires re-extracting existing items.
        /// </summary>
        public string AmbilightExtractionMethod { get; set; } = "edge_weighted";

        /// <summary>
        /// When enabled, extraction detects black bars (letterbox/pillarbox) per frame and maps the
        /// LED zones onto the visible picture area instead of the full raster, so top/bottom LEDs
        /// follow 2.39:1 films instead of sampling the baked-in black bars. Full-frame content is
        /// unaffected (no bars detected → zones unchanged). Requires re-extracting existing items.
        /// </summary>
        public bool AmbilightLetterboxCrop { get; set; } = true;
        // Ambilight Visual Settings (global preferences)
        public double AmbilightSyncLeadSeconds { get; set; } = 0.2;
        /// <summary>
        /// Smoothing window in seconds for temporal blending between frames.
        /// Set to 0 to disable smoothing entirely.
        /// Higher values = smoother but more lag; lower values = more responsive but can flicker.
        /// </summary>
        public double AmbilightSmoothSeconds { get; set; } = 0.06;
        public double AmbilightGamma { get; set; } = 2.2;
        public double AmbilightSaturation { get; set; } = 1.0;
        
        public double AmbilightGammaRed { get; set; } = 1.0;
        public double AmbilightGammaGreen { get; set; } = 1.0;
        public double AmbilightGammaBlue { get; set; } = 1.0;

        /// <summary>
        /// Libraries (by Id) that should be excluded from extraction.
        /// </summary>
        public List<string> ExcludedLibraryIds { get; set; } = new();

        /// <summary>
        /// Default folder where ambilight binary files are stored. Filenames are {ItemId}.bin.
        /// It lives under Jellyfin's own data directory, which is writable and persistently
        /// mounted in every container flavour; creating a folder at the container root
        /// (the old /data/ambilight default) is denied on read-only root filesystems and
        /// non-root containers such as the TrueNAS app.
        /// </summary>
        public const string DefaultDataFolder = "/config/data/ambilight";

        /// <summary>
        /// Folder where ambilight binary files are stored. Filenames are {ItemId}.bin.
        /// </summary>
        public string AmbilightDataFolder { get; set; } = DefaultDataFolder;

        // AMb3 extraction settings
        /// <summary>
        /// Number of frames per AMb3 chapter (~2s at 24fps with default 48).
        /// </summary>
        public int Amb3ChapterSizeFrames { get; set; } = 48;

        /// <summary>
        /// Per-LED RGB difference threshold to consider an LED "changed" for delta encoding.
        /// </summary>
        public int Amb3DeltaThreshold { get; set; } = 10;

        /// <summary>
        /// When true, delta chunks fall back to keyframe if average LED change exceeds 50%.
        /// </summary>
        public bool Amb3DeltaFallbackToKeyframe { get; set; } = true;

        /// <summary>
        /// Percentage of LEDs that must change between consecutive frames to trigger a scene change (forces keyframe).
        /// Default 40 means 40% of LEDs must change significantly. Set to 0 to disable scene change detection.
        /// </summary>
        public int Amb3SceneChangeThreshold { get; set; } = 40;

        /// <summary>
        /// When true, enables verbose logging for play/pause/seek, binary load, WLED connection and broadcast.
        /// </summary>
        public bool Debug { get; set; } = false;

        public string? RustExtractorPath { get; set; }
    }
    
    public class DeviceMapping
    {
        public string DeviceIdentifier { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;

        // LED Layout Configuration (per WLED instance)
        public int TopLedCount { get; set; } = 89;
        public int BottomLedCount { get; set; } = 89;
        public int LeftLedCount { get; set; } = 49;
        public int RightLedCount { get; set; } = 49;
        public int InputPosition { get; set; } = 0;
        public int GapLength { get; set; } = 0;
        public int GapPosition { get; set; } = 0;

        /// <summary>
        /// Physical LEDs that only bend around the top-left corner of the screen. They are added
        /// on top of the edge counts above and take no part in the color mapping: they stay black.
        /// See <see cref="Services.LedLayout"/> for how the strip is walked.
        /// </summary>
        public int TopLeftCornerLeds { get; set; } = 0;

        /// <summary>
        /// Physical LEDs that only bend around the top-right corner. Black, not mapped.
        /// </summary>
        public int TopRightCornerLeds { get; set; } = 0;

        /// <summary>
        /// Physical LEDs that only bend around the bottom-right corner. Black, not mapped.
        /// </summary>
        public int BottomRightCornerLeds { get; set; } = 0;

        /// <summary>
        /// Physical LEDs that only bend around the bottom-left corner. Black, not mapped.
        /// </summary>
        public int BottomLeftCornerLeds { get; set; } = 0;

        /// <summary>
        /// Optional LEDs at the end of the physical strip (after the left edge, where the chain
        /// ends) that are always black: they are appended to every payload as zeros, never mapped,
        /// never rotated or reversed, and never lit by the loading effect or failure flash.
        /// The payload length (edges + corners + tail) must match the LED count configured in WLED.
        /// </summary>
        public int TailLeds { get; set; } = 0;

        /// <summary>
        /// Signed fine-tuning offset, in milliseconds, for the ambilight data sent to this WLED device.
        /// Positive values delay the data (LEDs react later); negative values advance it (LEDs react earlier).
        /// Applied on top of the global sync lead to correct per-device sync issues.
        /// </summary>
        public int SignalDelayMs { get; set; } = 0;

        public bool Reversed { get; set; } = false;
    }
}
