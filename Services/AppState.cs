// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Threading;
using PigeonPost.Models;

namespace PigeonPost.Services;

/// <summary>
/// Process-wide mutable state shared between the HTTP listener (background threads)
/// and the ViewModel (UI thread).
///
/// Counter fields use <see cref="Interlocked"/> operations so background threads can
/// increment them without a lock. The <see cref="Paused"/> flag is declared volatile
/// so reads on background threads always see the latest value written by the UI thread.
/// </summary>
public sealed class AppState
{
    // Backing fields for counters — incremented atomically from any thread.
    private int _filesReceived;
    private int _clipboardSends;
    private int _clipboardReceives;
    private int _clipboardClears;

    // volatile ensures the background HTTP handler always sees the current pause state
    // without needing a lock (bool reads/writes are atomic on x64, but volatile adds
    // the required memory-ordering guarantee).
    private volatile bool _paused;

    // Demo/Presentation Mode state — written on the UI thread, read from any thread.
    private volatile bool _demoMode;

    /// <summary>
    /// When <see langword="true"/> the HTTP handler returns <c>503</c> to every request.
    /// Written on the UI thread; read on background HTTP handler threads.
    /// </summary>
    public bool Paused
    {
        get => _paused;
        set => _paused = value;
    }

    /// <summary>
    /// When <see langword="true"/> Demo/Presentation Mode is active.
    /// Notifications are suppressed on this PC while demo mode is on.
    /// Written on the UI thread; read on background HTTP handler threads.
    /// </summary>
    public bool DemoMode
    {
        get => _demoMode;
        set => _demoMode = value;
    }

    /// <summary>The peer currently targeted by Demo Mode. Set on the UI thread.</summary>
    public PeerEntry? DemoPeer { get; set; }

    /// <summary>Moment the application was launched; used to calculate uptime.</summary>
    public DateTimeOffset StartedAt { get; } = DateTimeOffset.Now;

    // ---- Read-only counter snapshots (safe to read from any thread) ----

    public int FilesReceived    => _filesReceived;
    public int ClipboardSends   => _clipboardSends;
    public int ClipboardReceives=> _clipboardReceives;
    public int ClipboardClears  => _clipboardClears;

    // ---- Events raised after each state change (subscribed by the ViewModel) ----

    /// <summary>Raises <see cref="LogEntryAdded"/>.</summary>
    public event Action<LogEntry>? LogEntryAdded;

    /// <summary>Raised (from any thread) whenever a counter changes.</summary>
    public event Action? CountersChanged;

    /// <summary>Raised (from any thread) when a clipboard text item is received from a remote peer.</summary>
    public event Action<string, string?>? ClipboardTextReceived;

    /// <summary>Fires <see cref="ClipboardTextReceived"/> with the received text and source IP.</summary>
    public void EmitClipboardReceived(string text, string? sourceIp)
        => ClipboardTextReceived?.Invoke(text, sourceIp);

    /// <summary>Raised (from any thread) when a file is received from a remote peer.</summary>
    public event Action<FileTransferEntry>? FileReceived;

    /// <summary>Fires <see cref="FileReceived"/> with the completed transfer entry.</summary>
    public void EmitFileReceived(FileTransferEntry entry)
        => FileReceived?.Invoke(entry);

    /// <summary>
    /// Raised (from any thread) when a demo-preview update arrives on the HTTP listener.
    /// Parameters: currentText, previewText, senderAddress (IP:port), senderToken (bearer token for back-channel).
    /// </summary>
    public event Action<string, string, string?, string?>? DemoUpdateReceived;

    /// <summary>Fires <see cref="DemoUpdateReceived"/>. Safe to call from any thread.</summary>
    public void EmitDemoUpdate(string current, string preview, string? senderAddress, string? senderToken = null)
        => DemoUpdateReceived?.Invoke(current, preview, senderAddress, senderToken);

    /// <summary>
    /// Raised (from any thread) when a demo-cmd header arrives (e.g. "resend", "previous").
    /// </summary>
    public event Action<string>? DemoCommandReceived;

    /// <summary>Fires <see cref="DemoCommandReceived"/>. Safe to call from any thread.</summary>
    public void EmitDemoCommand(string cmd)
        => DemoCommandReceived?.Invoke(cmd);

    /// <summary>
    /// Atomically sets Demo Mode state and the target peer.
    /// Use this instead of setting <see cref="DemoMode"/> and <see cref="DemoPeer"/> separately.
    /// </summary>
    public void SetDemoMode(bool active, PeerEntry? peer)
    {
        _demoMode = active;
        DemoPeer  = peer;
    }

    // ---- Counter increment helpers ----

    public void IncrementFilesReceived()    { Interlocked.Increment(ref _filesReceived);    CountersChanged?.Invoke(); }
    public void IncrementClipboardSends()   { Interlocked.Increment(ref _clipboardSends);   CountersChanged?.Invoke(); }
    public void IncrementClipboardReceives(){ Interlocked.Increment(ref _clipboardReceives); CountersChanged?.Invoke(); }
    public void IncrementClipboardClears()  { Interlocked.Increment(ref _clipboardClears);  CountersChanged?.Invoke(); }

    /// <summary>
    /// Creates a <see cref="LogEntry"/> and fires <see cref="LogEntryAdded"/>.
    /// Safe to call from any thread.
    /// </summary>
    public void Emit(LogLevel level, string message, string? sourceIp = null)
        => LogEntryAdded?.Invoke(new LogEntry(level, message, sourceIp));
}