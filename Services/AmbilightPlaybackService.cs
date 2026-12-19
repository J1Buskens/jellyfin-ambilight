// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Jellyfin Ambilight Contributors
// This file is part of Jellyfin Ambilight Plugin.
// Jellyfin Ambilight Plugin is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.Ambilight;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Session;
using MediaBrowser.Model.Session;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.Ambilight.Services;

/// <summary>
/// Playback/session integration that mirrors the Python player daemon:
/// - Watches Jellyfin sessions
/// - Chooses a WLED target for each session
/// - Starts/stops the Rust ambilight-player process
/// - Sends PAUSE/RESUME/SEEK/STOP commands over stdin.
/// </summary>
public class AmbilightPlaybackService
{
    private readonly ILogger<AmbilightPlaybackService> _logger;
    private readonly ISessionManager _sessionManager;
    private readonly ILibraryManager _libraryManager;
    private readonly AmbilightStorageService _storage;
    private readonly PluginConfiguration _config;

    // In-process C# players, keyed by session Id. Each session can have multiple players for multiple WLED instances.
    private readonly ConcurrentDictionary<string, List<AmbilightInProcessPlayer>> _sessionPlayers = new();
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _loadingEffectCancellations = new();

    // Global registry of every player that has been started and has not yet ACTUALLY exited, keyed by
    // player instance. _sessionPlayers can lose a reference under a start/stop race, but a live player is
    // always present here, so StopAllPlayers (plugin shutdown/reload) and the per-target safety net can
    // always reach it. This is what makes an orphaned "zombie" player impossible: a player is deregistered
    // only when its broadcast loop truly exits (see AmbilightInProcessPlayer.OnExited).
    private readonly ConcurrentDictionary<AmbilightInProcessPlayer, ActivePlayerInfo> _activePlayers = new();

    // Guards every mutation of _sessionPlayers and _activePlayers. Blocking player.Stop() calls are made
    // OUTSIDE this lock so a slow-exiting player can never stall lifecycle work for other sessions.
    private readonly object _lifecycleLock = new();

    private readonly record struct ActivePlayerInfo(string SessionId, string Target);

    public AmbilightPlaybackService(
        ILogger<AmbilightPlaybackService> logger,
        ISessionManager sessionManager,
        ILibraryManager libraryManager,
        AmbilightStorageService storage,
        PluginConfiguration config)
    {
        _logger = logger;
        _sessionManager = sessionManager;
        _libraryManager = libraryManager;
        _storage = storage;
            _config = config;
    }

    /// <summary>
    /// Always prefer the latest plugin configuration so changes (like device mappings)
    /// take effect without requiring a Jellyfin restart. Falls back to the constructor
    /// snapshot if Plugin.Instance is not yet available.
    /// </summary>
    private PluginConfiguration Config => Plugin.Instance?.Configuration ?? _config;

    public void OnPlaybackStart(SessionInfo session, PlaybackProgressInfo info)
    {
        try
        {
            var debug = Config.Debug;

            if (debug)
            {
                var rawDeviceId = session.DeviceId ?? string.Empty;
                var normalizedDeviceId = StripDeviceIdTimestamp(rawDeviceId);
                
                _logger.LogInformation(
                    "[Ambilight] Play detected for session {SessionId}, item {ItemId}, device {DeviceName}, deviceId(raw)={RawDeviceId}, deviceId(normalized)={NormalizedDeviceId}", 
                    session.Id,
                    info.ItemId,
                    session.DeviceName ?? rawDeviceId,
                    rawDeviceId,
                    normalizedDeviceId);

                if (Config.DeviceMappings?.Count > 0)
                {
                    var mappingSummaries = Config.DeviceMappings
                        .Select(m =>
                        {
                            var mappingId = m.DeviceIdentifier ?? string.Empty;
                            var normalizedMappingId = StripDeviceIdTimestamp(mappingId);
                            return $"\"{mappingId}\" (normalized=\"{normalizedMappingId}\") → {m.Host}:{AmbilightInProcessPlayer.WledUdpPort}";
                        })
                        .ToList();

                    _logger.LogInformation(
                        "[Ambilight] Current device mappings ({Count}): {Mappings}",
                        mappingSummaries.Count,
                        string.Join("; ", mappingSummaries));
                }
                else
                {
                    _logger.LogInformation("[Ambilight] No device mappings configured in plugin settings.");
                }
            }

            var item = _libraryManager.GetItemById(info.ItemId);
            if (item == null || item.Path is null)
            {
                if (debug)
                {
                    _logger.LogInformation("[Ambilight] Skip: item not found or has no path (ItemId={ItemId}).", info.ItemId);
                }
                return;
            }

            var itemIdStr = item.Id.ToString("N");
            var binPath = _storage.GetBinaryPath(itemIdStr);
            if (debug)
            {
                _logger.LogInformation("[Ambilight] Looking for binary at {BinPath} for item {ItemId}", binPath, itemIdStr);
            }
            
            var targets = ResolveWledTargets(session);
            if (targets.Count == 0)
            {
                if (debug)
                {
                    _logger.LogInformation("[Ambilight] Skip: no WLED mapping configured for device {DeviceName} (ID: {DeviceId}). Add a device mapping in plugin settings.",
                        session.DeviceName ?? "(unknown)",
                        session.DeviceId);
                }
                return;
            }

            if (debug)
            {
                var wledList = string.Join(", ", targets.Select(t => $"{t.Host}:{AmbilightInProcessPlayer.WledUdpPort}"));
                _logger.LogInformation("[Ambilight] Device {DeviceName} → {Count} WLED target(s): {Targets}", 
                    session.DeviceName ?? session.DeviceId, targets.Count, wledList);
            }
            
            if (!File.Exists(binPath))
            {
                if (debug)
                {
                    _logger.LogInformation("[Ambilight] Skip: binary file not found at {BinPath}", binPath);
                }
                
                // Show failure flash on all WLED instances
                foreach (var mapping in targets)
                {
                    int ledCount = LedLayout.PhysicalLedCount(mapping);
                    _ = AmbilightInProcessPlayer.SendFailureFlashAsync(mapping.Host, AmbilightInProcessPlayer.WledUdpPort, ledCount, LedLayout.MappedLedCount(mapping), _logger);
                }
                return;
            }
            
            // Start loading effect on all targets before starting player
            var loadingCts = new CancellationTokenSource();
            _loadingEffectCancellations[session.Id] = loadingCts;
            
            foreach (var mapping in targets)
            {
                int ledCount = LedLayout.PhysicalLedCount(mapping);
                
                if (debug)
                {
                    _logger.LogInformation("[Ambilight] Starting loading effect on WLED {Host}:{Port} ({Leds} LEDs)", 
                        mapping.Host, AmbilightInProcessPlayer.WledUdpPort, ledCount);
                }
                
                _ = AmbilightInProcessPlayer.SendLoadingEffectAsync(mapping.Host, AmbilightInProcessPlayer.WledUdpPort, ledCount, LedLayout.MappedLedCount(mapping), _logger, loadingCts.Token);
            }
            
            if (debug)
            {
                _logger.LogInformation("[Ambilight] Binary found at {BinPath}, connecting to {Count} WLED instance(s)", binPath, targets.Count);
            }

            var startSeconds = (info.PositionTicks ?? 0) / 10_000_000.0;
            
            // Try to start players for all targets (this is async, returns immediately)
            // Pass the loading effect cancellation token so the player can stop it when ready
            bool success = StartPlayersForSession(session.Id, binPath, targets, startSeconds, loadingCts);
            
            // Don't stop loading effect here - let the player stop it when it actually starts broadcasting
            // The loading effect will be stopped by the player in RunAsync or on playback stop
            
            // Show failure flash if player didn't start at all (immediate failure)
            if (!success)
            {
                StopLoadingEffect(session.Id);
                foreach (var mapping in targets)
                {
                    int totalLeds = LedLayout.PhysicalLedCount(mapping);
                    _ = AmbilightInProcessPlayer.SendFailureFlashAsync(mapping.Host, AmbilightInProcessPlayer.WledUdpPort, totalLeds, LedLayout.MappedLedCount(mapping), _logger);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Ambilight] Error handling PlaybackStart");
        }
    }

    public void OnPlaybackStopped(SessionInfo session, PlaybackStopInfo info)
    {
        if (Config.Debug)
        {
            _logger.LogInformation("[Ambilight] Stop detected for session {SessionId}", session.Id);
        }
        
        // Stop loading effect if still running
        StopLoadingEffect(session.Id);
        
        // Stop players
        StopPlayersForSession(session.Id);
    }

    public void OnPlaybackProgress(SessionInfo session, PlaybackProgressInfo info)
    {
        if (!_sessionPlayers.TryGetValue(session.Id, out var players) || players.Count == 0)
        {
            return;
        }

        foreach (var inProc in players)
        {
            var positionTicks = info.PositionTicks ?? 0;
            var currSeconds = positionTicks / 10_000_000.0;
            var paused = info.IsPaused is true;

            inProc.SetPaused(paused);

            // Compare the client's reported position against where the player actually is, not
            // against the previous report. Consecutive reports differ by the reporting interval,
            // so comparing them treats every report during normal playback as a seek — which then
            // resets the smoothing accumulator and makes the LEDs flicker once per report.
            // The player's own position only diverges from the client's on a genuine seek.
            var playerSeconds = inProc.CurrentPositionSeconds;
            if (double.IsNaN(playerSeconds))
            {
                // Player has not sent its first frame yet; nothing meaningful to compare against.
                continue;
            }

            // Tolerance covers decode/scheduling drift and clients that round position to whole
            // seconds. Any real skip moves the position far further than this.
            if (Math.Abs(currSeconds - playerSeconds) > 1.5)
            {
                if (Config.Debug)
                {
                    _logger.LogInformation(
                        "[Ambilight] Seek detected for session {SessionId} to {Seconds:F1}s (player was at {PlayerSeconds:F1}s)",
                        session.Id,
                        currSeconds,
                        playerSeconds);
                }
                inProc.Seek(currSeconds);
            }
        }
    }

    // Device access is now controlled entirely by device mappings
    // Any device with at least one WLED mapping will have ambilight enabled

        private List<DeviceMapping> ResolveWledTargets(SessionInfo session)
    {
        var targets = new List<DeviceMapping>();
        var seenTargets = new HashSet<string>();
        
        // Get session identifiers
        var deviceId = session.DeviceId ?? string.Empty;
        var deviceName = session.DeviceName ?? string.Empty;
        
        // Normalize deviceId by stripping timestamp (Jellyfin web clients use base64(UserAgent|timestamp))
        var normalizedDeviceId = StripDeviceIdTimestamp(deviceId);

        // Find all matching device mappings from the latest configuration
        var config = Config;
        foreach (var mapping in config.DeviceMappings)
        {
            if (string.IsNullOrWhiteSpace(mapping.DeviceIdentifier) || string.IsNullOrWhiteSpace(mapping.Host))
            {
                continue;
            }

            var isMatch = false;
            
            // Try exact DeviceId match first
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                var normalizedMappingId = StripDeviceIdTimestamp(mapping.DeviceIdentifier);
                isMatch = string.Equals(normalizedMappingId, normalizedDeviceId, StringComparison.OrdinalIgnoreCase);
            }
            
            // Fallback to DeviceName matching
            if (!isMatch && !string.IsNullOrWhiteSpace(deviceName))
            {
                isMatch = string.Equals(mapping.DeviceIdentifier, deviceName, StringComparison.OrdinalIgnoreCase) ||
                         Normalize(deviceName).Contains(Normalize(mapping.DeviceIdentifier));
            }

            if (isMatch)
            {
                var targetKey = mapping.Host;
                // Avoid duplicate WLED instances (but preserve the full mapping with LED config)
                if (!seenTargets.Contains(targetKey))
                {
                    targets.Add(mapping);
                    seenTargets.Add(targetKey);
                }
            }
        }

        return targets;
    }
    
    private static string StripDeviceIdTimestamp(string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            return deviceId;
        }

        // Jellyfin Web client DeviceIds are base64(UserAgent|timestamp)
        // We need to strip the timestamp for consistent matching across sessions
        try
        {
            var decoded = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(deviceId));
            var pipeIndex = decoded.LastIndexOf('|');
            
            // If we find a pipe and the part after it looks like a timestamp (10-20 chars, typically)
            if (pipeIndex > 0 && decoded.Length - pipeIndex <= 20)
            {
                var withoutTimestamp = decoded.Substring(0, pipeIndex);
                return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(withoutTimestamp));
            }
        }
        catch
        {
            // Not base64 or decode failed, return as-is
        }

        return deviceId;
    }

    private static string Normalize(string value)
    {
        var lower = value.ToLowerInvariant();
        var chars = lower.Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static string? GetSessionField(SessionInfo session, string fieldName)
    {
        // Simple reflection-based lookup so we can support arbitrary fields like DeviceName, Client, etc.
        var prop = typeof(SessionInfo).GetProperty(fieldName);
        return prop?.GetValue(session)?.ToString();
    }

    private bool StartPlayersForSession(string sessionId, string binPath, List<DeviceMapping> targets, double startSeconds, CancellationTokenSource? loadingEffectCts = null)
    {
        try
        {
            // Stop this session's previous players first (atomic removal from the session dict).
            StopPlayersForSession(sessionId);

            var players = new List<AmbilightInProcessPlayer>();

            foreach (var mapping in targets)
            {
                var target = mapping.Host + ":" + AmbilightInProcessPlayer.WledUdpPort;

                // Safety net: one WLED strip must never have two live broadcast streams. Stop any other
                // player already targeting this host:port (e.g. an orphan from a previous session or a
                // start/stop race) before adding ours. Because every live player is in the global registry,
                // this always finds it — two-players-on-one-strip becomes impossible.
                StopPlayersForTarget(target);

                var player = new AmbilightInProcessPlayer(_logger, Config);
                player.OnExited = OnPlayerExited;

                // Register BEFORE starting, so a player that exits immediately (e.g. the binary vanishes
                // mid-flight) is still deregistered cleanly by OnExited instead of leaking in the registry.
                lock (_lifecycleLock)
                {
                    _activePlayers[player] = new ActivePlayerInfo(sessionId, target);
                }

                player.Start(sessionId, binPath, mapping, startSeconds, loadingEffectCts);
                players.Add(player);

                if (Config.Debug)
                {
                    int totalLeds = LedLayout.PhysicalLedCount(mapping);
                    _logger.LogInformation("[Ambilight] Started player for session {SessionId} → {Host}:{Port} ({Leds} LEDs: T{Top} B{Bottom} L{Left} R{Right} corners {Corners} tail {Tail})",
                        sessionId, mapping.Host, AmbilightInProcessPlayer.WledUdpPort, totalLeds,
                        mapping.TopLedCount, mapping.BottomLedCount, mapping.LeftLedCount, mapping.RightLedCount,
                        LedLayout.CornerLedCount(mapping), Math.Max(0, mapping.TailLeds));
                }
            }

            lock (_lifecycleLock)
            {
                _sessionPlayers[sessionId] = players;
            }
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[Ambilight] Failed to start players for session {SessionId}", sessionId);
            return false;
        }
    }

    private void StopLoadingEffect(string sessionId)
    {
        if (_loadingEffectCancellations.TryRemove(sessionId, out var cts))
        {
            try
            {
                cts.Cancel();
                cts.Dispose();
            }
            catch
            {
                // Ignore cancellation errors
            }
        }
    }

    private void StopPlayersForSession(string sessionId)
    {
        List<AmbilightInProcessPlayer>? removed;
        lock (_lifecycleLock)
        {
            _sessionPlayers.TryRemove(sessionId, out removed);
        }

        if (removed == null || removed.Count == 0)
        {
            return;
        }

        // Stop OUTSIDE the lifecycle lock: player.Stop() can block up to its timeout waiting for the
        // broadcast loop to observe cancellation. Each player deregisters itself from _activePlayers via
        // OnExited as it actually finishes, so the global registry never goes stale and other sessions
        // are never stalled by a slow exit.
        foreach (var player in removed)
        {
            try
            {
                player.Stop();
                player.Dispose();
            }
            catch
            {
                // ignore — best-effort shutdown of an individual player
            }
        }

        if (Config.Debug)
        {
            _logger.LogInformation("[Ambilight] Stopped {Count} in-process player(s) for session {SessionId}", removed.Count, sessionId);
        }
    }

    /// <summary>
    /// Deregisters a player from the global registry once its broadcast loop has actually exited.
    /// Idempotent (ConcurrentDictionary.TryRemove) and never throws, so it is safe to invoke from the
    /// player's finally block on any exit path.
    /// </summary>
    private void OnPlayerExited(AmbilightInProcessPlayer player)
    {
        _activePlayers.TryRemove(player, out _);
    }

    /// <summary>
    /// Safety net: stop every live player already broadcasting to the given WLED host:port. Guarantees a
    /// single strip is never driven by two interleaved streams (the flicker bug) and self-heals an orphan
    /// left behind by a start/stop race. Iterates a snapshot of the global registry, so it is safe to call
    /// while the registry is mutated elsewhere. Blocking stops happen without holding the lifecycle lock.
    /// </summary>
    private void StopPlayersForTarget(string target)
    {
        foreach (var kvp in _activePlayers.ToArray())
        {
            if (kvp.Value.Target != target)
            {
                continue;
            }

            try
            {
                if (Config.Debug)
                {
                    _logger.LogInformation("[Ambilight] Safety net: stopping existing player on {Target} before starting a new one", target);
                }
                kvp.Key.Stop();
                kvp.Key.Dispose();
            }
            catch
            {
                // ignore — best-effort
            }
        }
    }

    /// <summary>
    /// Stops every live player and loading effect across all sessions. Called from the plugin's StopAsync
    /// so a plugin stop/reload/update can never orphan a running broadcast loop (the zombie flicker).
    /// Each player is cancelled and given a bounded wait to actually exit; players deregister themselves
    /// via OnExited. Safe to call when nothing is running.
    /// </summary>
    public void StopAllPlayers()
    {
        // Cancel any in-flight loading effects first so the strip does not stay in the spinner.
        foreach (var sessionId in _loadingEffectCancellations.Keys.ToArray())
        {
            StopLoadingEffect(sessionId);
        }

        var live = _activePlayers.ToArray();
        if (live.Length == 0)
        {
            lock (_lifecycleLock)
            {
                _sessionPlayers.Clear();
            }
            return;
        }

        foreach (var kvp in live)
        {
            try
            {
                kvp.Key.Stop();
                kvp.Key.Dispose();
            }
            catch
            {
                // ignore — best-effort shutdown
            }
        }

        lock (_lifecycleLock)
        {
            _activePlayers.Clear();
            _sessionPlayers.Clear();
        }

        _logger.LogInformation("[Ambilight] Stopped all {Count} in-process player(s) during shutdown", live.Length);
    }
}
