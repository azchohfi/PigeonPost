// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;

namespace PigeonPost.Models;

/// <summary>
/// An immutable record of a file received from a remote peer.
/// Displayed in the file transfer history panel in <c>MainWindow</c>.
/// </summary>
public sealed class FileTransferEntry
{
    /// <summary>Wall-clock time the file was received.</summary>
    public DateTimeOffset At { get; }

    /// <summary>Original filename as sent by the peer.</summary>
    public string FileName { get; }

    /// <summary>Full path where the file was saved locally.</summary>
    public string SavedPath { get; }

    /// <summary>File size in bytes.</summary>
    public long SizeBytes { get; }

    /// <summary>Source IP of the sender.</summary>
    public string SourceIp { get; }

    public FileTransferEntry(string fileName, string savedPath, long sizeBytes, string? sourceIp)
    {
        At        = DateTimeOffset.Now;
        FileName  = fileName;
        SavedPath = savedPath;
        SizeBytes = sizeBytes;
        SourceIp  = sourceIp ?? "unknown";
    }

    /// <summary>Formatted timestamp for display.</summary>
    public string TimeText => At.LocalDateTime.ToString("HH:mm:ss");

    /// <summary>Human-readable file size (e.g. "1.4 MB").</summary>
    public string SizeText => SizeBytes switch
    {
        < 1024            => $"{SizeBytes} B",
        < 1024 * 1024     => $"{SizeBytes / 1024.0:F1} KB",
        _                 => $"{SizeBytes / 1024.0 / 1024.0:F1} MB"
    };
}
