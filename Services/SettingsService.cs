// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PigeonPost.Models;

namespace PigeonPost.Services;

/// <summary>
/// Persisted user preferences, serialised to <c>%LOCALAPPDATA%\PigeonPost\settings.json</c>.
/// </summary>
public class AppSettings
{
    /// <summary>Absolute path to the folder where received files are saved.</summary>
    public string DownloadsFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>
    /// TCP port the embedded HTTP listener binds to. Valid range: 1024–65535.
    /// Defaults to 2560. Changes take effect after a listener restart (Settings → Save).
    /// </summary>
    public int Port { get; set; } = 2560;

    /// <summary>
    /// Maximum accepted file size in megabytes. <c>0</c> means unlimited.
    /// Requests exceeding this limit are rejected with HTTP 413 before buffering.
    /// Defaults to <c>0</c> (unlimited) so existing behaviour is unchanged.
    /// </summary>
    public int MaxFileSizeMb { get; set; } = 0;

    /// <summary>
    /// UI theme preference: <c>"Light"</c>, <c>"Dark"</c>, or <c>"System"</c> (follow Windows).
    /// Defaults to <c>"System"</c> so first-run users see no behaviour change.
    /// </summary>
    public string Theme { get; set; } = "System";

    /// <summary>
    /// When <c>true</c> the HTTP server requires every request to carry a valid
    /// <c>Authorization: Bearer &lt;token&gt;</c> header. Defaults to <c>false</c>.
    /// </summary>
    public bool AuthEnabled { get; set; } = false;

    /// <summary>
    /// The bearer token clients must send when <see cref="AuthEnabled"/> is <c>true</c>.
    /// Auto-generated on first load; can be regenerated from the Settings dialog.
    /// </summary>
    public string AuthToken { get; set; } = string.Empty;

    /// <summary>
    /// When <c>true</c> virtual network adapters created by hypervisors (Hyper-V, VMware,
    /// VirtualBox) are excluded from the listen-address selection and the HTTP listener
    /// binding, so those adapters' IPs are never shown or used.
    /// Defaults to <c>true</c>; can be turned off in Settings if a virtual adapter's
    /// address is intentionally needed.
    /// </summary>
    public bool ExcludeVirtualAdapters { get; set; } = true;

    /// <summary>
    /// When <c>true</c> the update check also considers pre-release (beta) builds.
    /// Defaults to <c>false</c> so normal users only receive stable releases.
    /// </summary>
    public bool IncludeBetaUpdates { get; set; } = false;

    /// <summary>
    /// When <c>true</c> a Windows toast notification is shown whenever a clipboard text or
    /// file is received from a remote peer. Defaults to <c>false</c>.
    /// </summary>
    public bool NotifyOnReceive { get; set; } = false;

    /// <summary>
    /// When <c>true</c> this PC accepts <c>keepawake: ping</c> requests from remote
    /// PigeonPost peers and calls <c>SetThreadExecutionState</c> to prevent the
    /// screensaver and display-off while pings keep arriving.
    /// Defaults to <c>false</c> — opt-in only.
    /// </summary>
    public bool AllowKeepAwake { get; set; } = false;

    /// <summary>
    /// Whitelist of machine names (e.g. <c>DESKTOP-ABC</c>) that are allowed to send
    /// keep-awake pings to this PC. Only evaluated when <see cref="AllowKeepAwake"/>
    /// is <c>true</c>. An empty list means no sender is authorised even if the master
    /// toggle is on.
    /// </summary>
    public List<string> KeepAwakeSenders { get; set; } = [];

    /// <summary>
    /// IP allowlist — exact addresses or CIDR ranges (e.g. <c>192.168.1.0/24</c>).
    /// When the list is empty all source IPs are accepted.
    /// </summary>
    public List<string> IpAllowlist { get; set; } = [];

    /// <summary>
    /// Number of days between server token rotation reminders.
    /// <c>0</c> disables reminders. Defaults to <c>0</c>.
    /// </summary>
    public int TokenRotationIntervalDays { get; set; } = 0;

    /// <summary>
    /// UTC timestamp of the most recent <see cref="AuthToken"/> rotation.
    /// <c>null</c> = never explicitly rotated (token was auto-generated on first run).
    /// </summary>
    public DateTimeOffset? AuthTokenRotatedAt { get; set; }

    /// <summary>When <c>true</c> a webhook POST is sent for each received file or clipboard item.</summary>
    public bool WebhookEnabled { get; set; } = false;

    /// <summary>URL to POST webhook payloads to.</summary>
    public string WebhookUrl { get; set; } = string.Empty;

    /// <summary>When <c>true</c> the clipboard text preview (truncated to 200 chars) is included in the webhook payload.</summary>
    public bool WebhookIncludeClipboardPreview { get; set; } = false;

    /// <summary>
    /// Recurring time windows during which PigeonPost automatically keeps the PC awake
    /// regardless of peer pings. Empty list = feature disabled.
    /// </summary>
    public List<KeepAwakeScheduleEntry> KeepAwakeSchedule { get; set; } = [];

    /// <summary>
    /// Remote PigeonPost peers this PC can push clipboard content and files to.
    /// Bearer tokens are encrypted with Windows DPAPI at rest; the plaintext
    /// <see cref="PeerEntry.BearerToken"/> is populated at runtime after loading.
    /// </summary>
    public List<PeerEntry> Peers { get; set; } = [];

    /// <summary>When <c>true</c> the Peers button is visible in the main window.</summary>
    public bool ShowPeersMenu { get; set; } = false;

    /// <summary>When <c>true</c> the Clipboard History panel is visible in the main window.</summary>
    public bool ShowClipboardHistory { get; set; } = false;

    /// <summary>When <c>true</c> the File Transfer History panel is visible in the main window.</summary>
    public bool ShowFileTransferHistory { get; set; } = false;

    /// <summary>When <c>true</c> the Files Received stat card is visible in the main window.</summary>
    public bool ShowFilesReceivedCard { get; set; } = true;

    /// <summary>When <c>true</c> the Clipboard Sends stat card is visible in the main window.</summary>
    public bool ShowClipboardSendsCard { get; set; } = true;

    /// <summary>When <c>true</c> the Clipboard Reads stat card is visible in the main window.</summary>
    public bool ShowClipboardReadsCard { get; set; } = true;

    /// <summary>When <c>true</c> the Uptime stat card is visible in the main window.</summary>
    public bool ShowUptimeCard { get; set; } = true;

    /// <summary>
    /// Preferred display language for the UI.  An empty string means "follow Windows".
    /// Changes take effect after a full application restart.
    /// </summary>
    public string Language { get; set; } = string.Empty;
}

/// <summary>
/// Loads and saves <see cref="AppSettings"/> to a JSON file in the per-user local app-data folder.
/// All members are static; there is exactly one <see cref="Current"/> instance per process.
/// </summary>
public static class SettingsService
{
    private static readonly string SettingsDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PigeonPost");

    private static readonly string SettingsFile = Path.Combine(SettingsDir, "settings.json");

    private static readonly JsonSerializerOptions WriteOptions =
        new() { WriteIndented = true };

    /// <summary>The active settings for this process. Modified in-place by the Settings dialog.</summary>
    public static AppSettings Current { get; private set; } = Load();

    /// <summary>
    /// Reads settings from disk. Returns defaults when the file does not exist or is corrupt.
    /// Ensures <see cref="AppSettings.AuthToken"/> is always populated.
    /// </summary>
    public static AppSettings Load()
    {
        AppSettings settings;
        try
        {
            if (File.Exists(SettingsFile))
            {
                var json = File.ReadAllText(SettingsFile);
                settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
            else
            {
                settings = new AppSettings();
            }
        }
        catch { settings = new AppSettings(); }

        // Guarantee a non-empty token exists (first run, or settings file predates this feature).
        if (string.IsNullOrEmpty(settings.AuthToken))
            settings.AuthToken = GenerateToken();

        // Decrypt DPAPI-protected peer bearer tokens at load time so the rest of
        // the app can use the plaintext BearerToken field without touching disk.
        foreach (var peer in settings.Peers)
        {
            if (!string.IsNullOrEmpty(peer.BearerTokenProtected))
                peer.BearerToken = DecryptToken(peer.BearerTokenProtected) ?? "";
        }

        return settings;
    }

    /// <summary>Generates a cryptographically random URL-safe bearer token.</summary>
    public static string GenerateToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
               .TrimEnd('=')
               .Replace('+', '-')
               .Replace('/', '_');

    /// <summary>Persists <see cref="Current"/> to disk. Failures are silently ignored.</summary>
    public static void Save()
    {
        try
        {
            // Encrypt each peer's plaintext BearerToken into BearerTokenProtected with
            // Windows DPAPI (CurrentUser scope) before writing to disk so tokens are
            // never stored in plaintext.
            foreach (var peer in Current.Peers)
            {
                if (!string.IsNullOrEmpty(peer.BearerToken))
                    peer.BearerTokenProtected = EncryptToken(peer.BearerToken);
                else
                    peer.BearerTokenProtected = ""; // clear stale encrypted value
            }

            Directory.CreateDirectory(SettingsDir);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(Current, WriteOptions));
        }
        catch { /* best-effort save */ }
    }

    // ----------------------------------------------------------------- DPAPI helpers

    /// <summary>
    /// Encrypts <paramref name="token"/> with Windows DPAPI (CurrentUser scope)
    /// and returns the result as a Base64 string.
    /// </summary>
    private static string EncryptToken(string token)
    {
        var plain     = Encoding.UTF8.GetBytes(token);
        var encrypted = ProtectedData.Protect(plain, null, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(encrypted);
    }

    /// <summary>
    /// Decrypts a Base64-encoded DPAPI blob back to the plaintext token.
    /// Returns <c>null</c> if decryption fails (e.g. token was encrypted by a
    /// different Windows user account, or the data is corrupt).
    /// </summary>
    private static string? DecryptToken(string base64)
    {
        try
        {
            var encrypted = Convert.FromBase64String(base64);
            var plain     = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch { return null; }
    }
}
