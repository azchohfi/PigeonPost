// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using PigeonPost.Models;
using Windows.ApplicationModel.DataTransfer;

namespace PigeonPost.Services;

/// <summary>
/// Watches the Windows clipboard for content changes and silently pushes new text
/// to a designated demo peer when Demo/Presentation Mode is active.
///
/// <para>
/// The <see cref="Clipboard.ContentChanged"/> event fires on the UI thread; this
/// service must be started and stopped on (or marshalled to) the UI thread via the
/// <see cref="DispatcherQueue"/> supplied at construction.
/// </para>
///
/// <para>
/// Deduplication: consecutive identical texts are not re-pushed so that unrelated
/// clipboard operations (e.g. a copy inside another app after the presenter copied
/// the same text twice) do not spam the remote peer.
/// </para>
/// </summary>
public sealed class ClipboardWatcherService : IDisposable
{
    private readonly PeerSendService _sender;
    private readonly DispatcherQueue _ui;

    private PeerEntry? _demoPeer;
    private string     _lastSentText = "";
    private bool       _active;

    /// <param name="sender">Service used to push the clipboard text to the remote peer.</param>
    /// <param name="ui">UI dispatcher; needed to subscribe/unsubscribe <see cref="Clipboard.ContentChanged"/>.</param>
    public ClipboardWatcherService(PeerSendService sender, DispatcherQueue ui)
    {
        _sender = sender;
        _ui     = ui;
    }

    // ----------------------------------------------------------------- lifecycle

    /// <summary>
    /// Activates clipboard watching and starts pushing every new clipboard text to
    /// <paramref name="peer"/>. Idempotent — calling again replaces the active peer.
    /// </summary>
    public void Start(PeerEntry peer)
    {
        _demoPeer     = peer;
        _lastSentText = "";
        _active       = true;
        _ui.TryEnqueue(() => Clipboard.ContentChanged += OnContentChanged);
    }

    /// <summary>Stops clipboard watching. Safe to call multiple times.</summary>
    public void Stop()
    {
        _active   = false;
        _demoPeer = null;
        _ui.TryEnqueue(() => Clipboard.ContentChanged -= OnContentChanged);
    }

    // ----------------------------------------------------------------- clipboard handler

    private async void OnContentChanged(object? sender, object e)
    {
        if (!_active || _demoPeer is null) return;

        try
        {
            var view = Clipboard.GetContent();
            if (!view.Contains(StandardDataFormats.Text)) return;

            var text = await view.GetTextAsync();
            if (string.IsNullOrEmpty(text) || text == _lastSentText) return;

            _lastSentText = text;
            var peer = _demoPeer; // capture before await
            if (peer is not null)
                await _sender.SendDemoClipboardAsync(peer, text).ConfigureAwait(false);
        }
        catch { /* best-effort — must never crash from a clipboard event */ }
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();
}
