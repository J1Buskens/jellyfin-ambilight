// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Jellyfin Ambilight Contributors
// This file is part of Jellyfin Ambilight Plugin.
// Jellyfin Ambilight Plugin is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;

namespace Jellyfin.Plugin.Ambilight.Services.Extraction;

/// <summary>
/// Finds the visible picture area of each decoded frame and reports the black-bar crop
/// amounts, so the extractor can map LED zones onto the picture instead of the full raster
/// (letterbox/pillarbox handling, the approach Hyperion calls blackbar detection).
///
/// Safety properties:
/// - A row/column only counts as a bar row/column when its <b>max</b> pixel value across the
///   whole row is under <see cref="BarLuminanceThreshold"/>, so a single bright pixel anywhere
///   in the row disqualifies it. Leaving a bar row un-cropped is always preferred over
///   clipping real picture.
/// - Bars smaller than <see cref="MinBarPx"/> are noise, not letterbox, and are ignored.
/// - Collapse guard: if the detected picture area would be under 40% of a dimension
///   (fade-to-black, fully black frame), the frame's detection is discarded and the previous
///   crop is kept.
/// - Temporal smoothing: the crop is the median of the last <see cref="WindowSize"/> accepted
///   detections, gated by <see cref="HysteresisPx"/> so it cannot flicker frame-to-frame.
///
/// State is per extraction run: construct one instance per item, never share it.
/// </summary>
public sealed class LetterboxDetector
{
    /// <summary>A row/column counts as black bar when its brightest pixel is below this (0-255).</summary>
    private const int BarLuminanceThreshold = 16;

    /// <summary>Bars smaller than this (~2% of a 180px dimension) are noise, not letterbox.</summary>
    private const int MinBarPx = 4;

    /// <summary>If the detected picture area would shrink below this fraction of a dimension, the detection is discarded.</summary>
    private const double CollapseGuardRatio = 0.4;

    /// <summary>Median smoothing window, in accepted detections (~0.5s at 30fps).</summary>
    private const int WindowSize = 15;

    /// <summary>The smoothed crop only moves when the median differs from it by at least this many pixels.</summary>
    private const int HysteresisPx = 2;

    private readonly int _width;
    private readonly int _height;
    private readonly int[] _rowMax;
    private readonly int[] _colMax;

    // Circular buffer of the last WindowSize accepted detections, one array per edge.
    private readonly int[] _winTop = new int[WindowSize];
    private readonly int[] _winBottom = new int[WindowSize];
    private readonly int[] _winLeft = new int[WindowSize];
    private readonly int[] _winRight = new int[WindowSize];
    private readonly int[] _scratch = new int[WindowSize];
    private int _windowCount;
    private int _windowNext;

    private (int top, int bottom, int left, int right) _current;
    private bool _hasCurrent;
    private (int top, int bottom, int left, int right) _median;

    public LetterboxDetector(int width, int height)
    {
        _width = width;
        _height = height;
        _rowMax = new int[height];
        _colMax = new int[width];
    }

    /// <summary>The smoothed crop currently in effect, as black-bar amounts per edge.</summary>
    public (int top, int bottom, int left, int right) CurrentCrop => _current;

    /// <summary>Median crop over the smoothing window, for the end-of-extraction log line.</summary>
    public (int top, int bottom, int left, int right) MedianCrop => _median;

    /// <summary>
    /// Detect black bars in one RGB24 frame and return the crop to apply for this frame:
    /// the smoothed crop amount per edge. Frames rejected by the collapse guard keep the
    /// previous crop.
    /// </summary>
    public (int top, int bottom, int left, int right) Detect(byte[] rgb24)
    {
        ScanFrame(rgb24);
        var bars = DetectBars();

        // Collapse guard: fade-to-black or fully dark frames must not collapse the picture area.
        int activeWidth = _width - bars.left - bars.right;
        int activeHeight = _height - bars.top - bars.bottom;
        if (activeWidth < _width * CollapseGuardRatio || activeHeight < _height * CollapseGuardRatio)
        {
            return _current;
        }

        _winTop[_windowNext] = bars.top;
        _winBottom[_windowNext] = bars.bottom;
        _winLeft[_windowNext] = bars.left;
        _winRight[_windowNext] = bars.right;
        _windowNext = (_windowNext + 1) % WindowSize;
        if (_windowCount < WindowSize)
        {
            _windowCount++;
        }

        _median = (
            MedianOfEdge(_winTop),
            MedianOfEdge(_winBottom),
            MedianOfEdge(_winLeft),
            MedianOfEdge(_winRight));

        if (!_hasCurrent)
        {
            _current = _median;
            _hasCurrent = true;
        }
        else
        {
            // Hysteresis gate: only move the crop when the median has shifted by >= HysteresisPx.
            _current = (
                Math.Abs(_median.top - _current.top) >= HysteresisPx ? _median.top : _current.top,
                Math.Abs(_median.bottom - _current.bottom) >= HysteresisPx ? _median.bottom : _current.bottom,
                Math.Abs(_median.left - _current.left) >= HysteresisPx ? _median.left : _current.left,
                Math.Abs(_median.right - _current.right) >= HysteresisPx ? _median.right : _current.right);
        }

        return _current;
    }

    /// <summary>Per-row and per-column maximum pixel value (max of the R/G/B channels).</summary>
    private void ScanFrame(byte[] rgb24)
    {
        Array.Clear(_rowMax, 0, _height);
        Array.Clear(_colMax, 0, _width);

        int idx = 0;
        for (int y = 0; y < _height; y++)
        {
            for (int x = 0; x < _width; x++)
            {
                int r = rgb24[idx];
                int g = rgb24[idx + 1];
                int b = rgb24[idx + 2];
                idx += 3;
                int m = r > g ? r : g;
                if (b > m)
                {
                    m = b;
                }

                if (m > _rowMax[y])
                {
                    _rowMax[y] = m;
                }

                if (m > _colMax[x])
                {
                    _colMax[x] = m;
                }
            }
        }
    }

    /// <summary>Scan inward from each edge while the edge row/column is black; discard sub-noise bars.</summary>
    private (int top, int bottom, int left, int right) DetectBars()
    {
        int top = 0;
        while (top < _height && _rowMax[top] < BarLuminanceThreshold)
        {
            top++;
        }

        int bottom = 0;
        while (bottom < _height && _rowMax[_height - 1 - bottom] < BarLuminanceThreshold)
        {
            bottom++;
        }

        int left = 0;
        while (left < _width && _colMax[left] < BarLuminanceThreshold)
        {
            left++;
        }

        int right = 0;
        while (right < _width && _colMax[_width - 1 - right] < BarLuminanceThreshold)
        {
            right++;
        }

        if (top < MinBarPx)
        {
            top = 0;
        }

        if (bottom < MinBarPx)
        {
            bottom = 0;
        }

        if (left < MinBarPx)
        {
            left = 0;
        }

        if (right < MinBarPx)
        {
            right = 0;
        }

        return (top, bottom, left, right);
    }

    private int MedianOfEdge(int[] ring)
    {
        Array.Copy(ring, _scratch, _windowCount);
        Array.Sort(_scratch, 0, _windowCount);
        return _windowCount % 2 == 1
            ? _scratch[_windowCount / 2]
            : (_scratch[_windowCount / 2 - 1] + _scratch[_windowCount / 2]) / 2;
    }
}
