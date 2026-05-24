// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using PigeonPost.Models;

namespace PigeonPost.Services;

/// <summary>
/// Manages a loaded demo script file: tracks the current line, sends it to the
/// target peer's clipboard, and pushes a preview of the next line so the peer's
/// <c>DemoReceiverWindow</c> can display what is coming up.
///
/// <para>
/// Navigation can be triggered locally (Next/Previous/Resend buttons in
/// <c>DemoSenderWindow</c>) or remotely (when the presenter's PC sends a
/// <c>demo-cmd</c> header back via <see cref="AppState.DemoCommandReceived"/>).
/// </para>
/// </summary>
public sealed class DemoSessionService
{
    private readonly PeerSendService _sender;
    private readonly AppState        _state;
    private readonly int             _senderPort;

    private List<string> _lines        = [];
    private int          _currentIndex = -1;

    // ----------------------------------------------------------------- properties

    public int    CurrentIndex => _currentIndex;
    public int    TotalLines   => _lines.Count;
    public bool   HasLines     => _lines.Count > 0;

    public string CurrentLine =>
        _currentIndex >= 0 && _currentIndex < _lines.Count ? _lines[_currentIndex] : "";

    public string PreviousLine =>
        _currentIndex > 0 ? _lines[_currentIndex - 1] : "";

    public string PreviewLine =>
        _currentIndex + 1 < _lines.Count ? _lines[_currentIndex + 1] : "(end of script)";

    /// <summary>The remote peer that receives the script lines.</summary>
    public PeerEntry? TargetPeer { get; set; }

    // ----------------------------------------------------------------- events

    /// <summary>Fires whenever the current position or content changes.</summary>
    public event EventHandler? PositionChanged;

    // ----------------------------------------------------------------- construction

    public DemoSessionService(PeerSendService sender, AppState state)
    {
        _sender     = sender;
        _state      = state;
        _senderPort = SettingsService.Current.Port;

        _state.DemoCommandReceived += OnDemoCommand;
    }

    // ----------------------------------------------------------------- file loading

    /// <summary>
    /// Loads the given lines as the script, filtering out blank lines.
    /// Resets the position to the first line.
    /// </summary>
    public void LoadLines(string[] lines)
    {
        _lines        = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        _currentIndex = _lines.Count > 0 ? 0 : -1;
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    // ----------------------------------------------------------------- navigation

    /// <summary>Advances to the next line, fires <see cref="PositionChanged"/> immediately, then sends.</summary>
    public async Task NextAsync()
    {
        if (_currentIndex >= _lines.Count - 1) return;
        _currentIndex++;
        PositionChanged?.Invoke(this, EventArgs.Empty);
        await SendCurrentAsync().ConfigureAwait(false);
    }

    /// <summary>Goes back one line, fires <see cref="PositionChanged"/> immediately, then sends.</summary>
    public async Task PreviousAsync()
    {
        if (_currentIndex <= 0) return;
        _currentIndex--;
        PositionChanged?.Invoke(this, EventArgs.Empty);
        await SendCurrentAsync().ConfigureAwait(false);
    }

    /// <summary>Resends the current line without moving the position.</summary>
    public async Task ResendAsync()
    {
        if (_currentIndex < 0) return;
        PositionChanged?.Invoke(this, EventArgs.Empty);
        await SendCurrentAsync().ConfigureAwait(false);
    }

    // ----------------------------------------------------------------- send helpers

    private async Task SendCurrentAsync()
    {
        if (TargetPeer is null || _currentIndex < 0) return;

        var current = CurrentLine;
        var preview = PreviewLine;

        // Push current line silently to the peer's clipboard.
        await _sender.SendDemoClipboardAsync(TargetPeer, current).ConfigureAwait(false);

        // Push live preview so the DemoReceiverWindow can update.
        await _sender.SendDemoPreviewAsync(TargetPeer, current, preview, _senderPort)
            .ConfigureAwait(false);
    }

    // ----------------------------------------------------------------- remote commands

    private async void OnDemoCommand(string cmd)
    {
        switch (cmd.ToLowerInvariant())
        {
            case "next":     await NextAsync().ConfigureAwait(false);     break;
            case "previous": await PreviousAsync().ConfigureAwait(false); break;
            case "resend":   await ResendAsync().ConfigureAwait(false);   break;
        }
    }

    // ----------------------------------------------------------------- cleanup

    /// <summary>Detaches from <see cref="AppState.DemoCommandReceived"/>. Call when closing the sender window.</summary>
    public void Detach()
        => _state.DemoCommandReceived -= OnDemoCommand;
}
