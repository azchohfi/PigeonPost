// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace PigeonPost.Services;

/// <summary>
/// Fires outbound webhook POST calls to a user-configured URL when files or clipboard
/// items are received. Always fire-and-forget — webhook failures never affect the primary
/// receive operation.
/// </summary>
public sealed class WebhookService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(10) };

    // ----------------------------------------------------------------- public API

    /// <summary>
    /// Fires a webhook for a clipboard receive event. Never throws.
    /// </summary>
    public void FireClipboardAsync(string? clipboardPreview, string? sourceIp)
    {
        if (!SettingsService.Current.WebhookEnabled) return;
        var url = SettingsService.Current.WebhookUrl;
        if (string.IsNullOrWhiteSpace(url)) return;

        var preview = SettingsService.Current.WebhookIncludeClipboardPreview
            ? (clipboardPreview?.Length > 200 ? clipboardPreview[..200] : clipboardPreview)
            : null;

        _ = PostAsync(url, new
        {
            type             = "clipboard",
            clipboardPreview = preview,
            sourceIp,
            timestamp        = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Fires a webhook for a file receive event. Never throws.
    /// </summary>
    public void FireFileAsync(string fileName, long sizeBytes, string? sourceIp)
    {
        if (!SettingsService.Current.WebhookEnabled) return;
        var url = SettingsService.Current.WebhookUrl;
        if (string.IsNullOrWhiteSpace(url)) return;

        _ = PostAsync(url, new
        {
            type      = "file",
            fileName,
            sizeBytes,
            sourceIp,
            timestamp = DateTimeOffset.UtcNow
        });
    }

    /// <summary>
    /// Fires a synthetic test payload to <paramref name="url"/> (or the configured URL if null).
    /// Returns <c>true</c> when the server responds with a success status code.
    /// </summary>
    public async Task<bool> TestAsync(string? url = null)
    {
        var target = url ?? SettingsService.Current.WebhookUrl;
        if (string.IsNullOrWhiteSpace(target)) return false;
        try
        {
            var json    = JsonSerializer.Serialize(new { type = "test", timestamp = DateTimeOffset.UtcNow });
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await _http.PostAsync(target, content).ConfigureAwait(false);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    public void Dispose() => _http.Dispose();

    // ----------------------------------------------------------------- private

    private async Task PostAsync(string url, object payload)
    {
        try
        {
            var json    = JsonSerializer.Serialize(payload);
            var content = new StringContent(json, Encoding.UTF8, "application/json");
            using var _ = await _http.PostAsync(url, content).ConfigureAwait(false);
        }
        catch { /* fire-and-forget — failures are silently swallowed */ }
    }
}
