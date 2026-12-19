// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Jellyfin Ambilight Contributors
// This file is part of Jellyfin Ambilight Plugin.
// Jellyfin Ambilight Plugin is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;

namespace Jellyfin.Plugin.Ambilight.Services;

/// <summary>
/// Turns a device mapping's physical LED layout into the LED order sent to WLED.
///
/// The strip is walked clockwise from the top-left, in the same coordinate system
/// <see cref="DeviceMapping.InputPosition"/> and <see cref="DeviceMapping.GapPosition"/>
/// use. Each corner run sits directly before the edge it leads into:
///
/// <code>[top-left corner] Top [top-right corner] Right [bottom-right corner] Bottom [bottom-left corner] Left</code>
///
/// The four edge counts are the mapping domain: colors from the extracted binary are spread
/// over the edge LEDs only. Corner LEDs are physical LEDs that only bend around a corner, so
/// they are carried in the frame (the payload has to match WLED's LED count) but never mapped,
/// and stay black. With every corner count at 0 this is exactly the layout used before corner
/// support existed, so existing configurations are unaffected.
/// </summary>
public static class LedLayout
{
    /// <summary>
    /// Total corner LEDs of a mapping, clamped to non-negative. These LEDs are sent to WLED
    /// but carry no color.
    /// </summary>
    public static int CornerLedCount(DeviceMapping mapping)
    {
        return Math.Max(0, mapping.TopLeftCornerLeds)
             + Math.Max(0, mapping.TopRightCornerLeds)
             + Math.Max(0, mapping.BottomRightCornerLeds)
             + Math.Max(0, mapping.BottomLeftCornerLeds);
    }

    /// <summary>
    /// Number of LEDs to send to this WLED instance: the four screen edges, the corner LEDs and
    /// the optional tail LEDs. Must match the LED count configured in WLED.
    /// </summary>
    public static int PhysicalLedCount(DeviceMapping mapping)
    {
        return mapping.TopLedCount + mapping.RightLedCount + mapping.BottomLedCount + mapping.LeftLedCount
             + CornerLedCount(mapping)
             + Math.Max(0, mapping.TailLeds);
    }

    /// <summary>
    /// Number of mapped (colored) LEDs of a mapping: the four screen edges plus the corner LEDs.
    /// This is the region effects such as the loading spinner may animate; the tail LEDs stay
    /// black and are excluded.
    /// </summary>
    public static int MappedLedCount(DeviceMapping mapping)
    {
        return mapping.TopLedCount + mapping.RightLedCount + mapping.BottomLedCount + mapping.LeftLedCount
             + CornerLedCount(mapping);
    }

    /// <summary>
    /// Build the lookup from physical LED index (WLED order, starting at the chain start) to the
    /// index of the source LED in an extracted frame whose color that LED should show.
    /// Entries are <c>-1</c> for corner LEDs, which stay black.
    ///
    /// The source colors are spread proportionally over the mapped LEDs only - the four edges -
    /// so corner LEDs no longer stretch the edges or shift everything after them.
    /// </summary>
    /// <param name="mapping">Device mapping providing the four corner counts.</param>
    /// <param name="top">Target LED count for the top edge.</param>
    /// <param name="right">Target LED count for the right edge.</param>
    /// <param name="bottom">Target LED count for the bottom edge.</param>
    /// <param name="left">Target LED count for the left edge.</param>
    /// <param name="totalSrc">LED count of one extracted source frame.</param>
    /// <returns>One entry per physical LED; length is the WLED LED count for this mapping.</returns>
    public static int[] BuildSourceIndexMap(DeviceMapping mapping, int top, int right, int bottom, int left, int totalSrc)
    {
        int topLeft = Math.Max(0, mapping.TopLeftCornerLeds);
        int topRight = Math.Max(0, mapping.TopRightCornerLeds);
        int bottomRight = Math.Max(0, mapping.BottomRightCornerLeds);
        int bottomLeft = Math.Max(0, mapping.BottomLeftCornerLeds);

        top = Math.Max(0, top);
        right = Math.Max(0, right);
        bottom = Math.Max(0, bottom);
        left = Math.Max(0, left);

        int mapped = top + right + bottom + left;
        var map = new int[mapped + topLeft + topRight + bottomRight + bottomLeft];

        int physical = 0;
        int mappedIndex = 0;

        AddCornerRun(map, ref physical, topLeft);
        AddEdge(map, ref physical, ref mappedIndex, top, mapped, totalSrc);
        AddCornerRun(map, ref physical, topRight);
        AddEdge(map, ref physical, ref mappedIndex, right, mapped, totalSrc);
        AddCornerRun(map, ref physical, bottomRight);
        AddEdge(map, ref physical, ref mappedIndex, bottom, mapped, totalSrc);
        AddCornerRun(map, ref physical, bottomLeft);
        AddEdge(map, ref physical, ref mappedIndex, left, mapped, totalSrc);

        return map;
    }

    private static void AddCornerRun(int[] map, ref int physical, int length)
    {
        for (int i = 0; i < length; i++)
        {
            // Corner LEDs map to no source LED and stay black.
            map[physical++] = -1;
        }
    }

    private static void AddEdge(int[] map, ref int physical, ref int mappedIndex, int length, int mappedTotal, int totalSrc)
    {
        for (int i = 0; i < length; i++)
        {
            // Same proportional rule as before corner support, but over the edge LEDs only.
            map[physical++] = mappedTotal > 0 ? (mappedIndex * totalSrc) / mappedTotal : 0;
            mappedIndex++;
        }
    }
}
