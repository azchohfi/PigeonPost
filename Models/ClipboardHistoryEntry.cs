// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;

namespace PigeonPost.Models;

/// <summary>
/// An immutable record of a clipboard item received from a remote peer.
/// Displayed in the clipboard history panel in <c>MainWindow</c>.
/// </summary>
public sealed class ClipboardHistoryEntry
{
    /// <summary>Wall-clock time the item was received.</summary>
    public DateTimeOffset At { get; }

    /// <summary>Truncated preview of the received text (max 80 characters).</summary>
    public string Preview { get; }

    /// <summary>Source IP of the sender, or <c>"local"</c> for local sends.</summary>
    public string SourceIp { get; }

    public ClipboardHistoryEntry(string text, string? sourceIp)
    {
        At       = DateTimeOffset.Now;
        Preview  = text.Length > 80 ? string.Concat(text.AsSpan(0, 80), "…") : text;
        SourceIp = sourceIp ?? "local";
    }

    /// <summary>Formatted timestamp for display.</summary>
    public string TimeText => At.LocalDateTime.ToString("HH:mm:ss");
}
