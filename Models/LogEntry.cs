// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;

namespace PigeonPost.Models;

/// <summary>
/// Immutable record of a single activity-log event.
/// Instances are created on background threads and data-bound directly in the ListView.
/// All computed properties are pure (no UI-thread dependencies) so they are safe to
/// evaluate on any thread.
/// </summary>
public sealed class LogEntry
{
    /// <summary>Wall-clock time at which the event was captured.</summary>
    public DateTimeOffset At { get; }

    /// <summary>Severity / category of the event.</summary>
    public LogLevel Level { get; }

    /// <summary>Human-readable description of what happened.</summary>
    public string Message { get; }

    /// <summary>IPv4 or IPv6 address of the remote peer, or <see langword="null"/> for local events.</summary>
    public string? SourceIp { get; }

    public LogEntry(LogLevel level, string message, string? sourceIp = null)
    {
        At       = DateTimeOffset.Now;
        Level    = level;
        Message  = message;
        SourceIp = sourceIp;
    }

    /// <summary>Non-null display string for use in data-bindings; returns empty string when no IP is captured.</summary>
    public string SourceIpText => SourceIp ?? string.Empty;

    // ---- Computed binding helpers (evaluated on the UI thread by the ListView) ----

    /// <summary>Formatted timestamp shown in the first column of each log row.</summary>
    public string TimeText => At.LocalDateTime.ToString("HH:mm:ss");

    /// <summary>Fixed-width label shown in the second column.</summary>
    public string LevelLabel => Level switch
    {
        LogLevel.File      => "FILE",
        LogLevel.Clipboard => "CLIPBOARD",
        LogLevel.Info      => "INFO",
        LogLevel.Warn      => "WARN",
        LogLevel.Error     => "ERROR",
        LogLevel.Success   => "OK",
        _                  => "INFO",
    };

    /// <summary>
    /// Returns the WinUI 3 semantic system brush key for the level label foreground.
    /// <c>HexColorConverter</c> resolves the key against <c>Application.Current.Resources</c>
    /// at binding time, returning the correct brush for the active Light / Dark theme.
    /// </summary>
    public string LevelColor => Level switch
    {
        LogLevel.File      => "AccentTextFillColorPrimaryBrush",
        LogLevel.Clipboard => "AccentTextFillColorPrimaryBrush",
        LogLevel.Warn      => "SystemFillColorCautionBrush",
        LogLevel.Error     => "SystemFillColorCriticalBrush",
        LogLevel.Success   => "SystemFillColorSuccessBrush",
        _                  => "TextFillColorSecondaryBrush",
    };
}