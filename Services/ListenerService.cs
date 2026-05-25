// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using PigeonPost.Models;
using Windows.ApplicationModel.DataTransfer;

namespace PigeonPost.Services;

/// <summary>
/// Embedded HTTP server that exposes the PigeonPost local API.
///
/// Accepted requests (all via POST to "/"):
///   <list type="bullet">
///     <item><c>clipboard: send</c>    — body text is written to the Windows clipboard.</item>
///     <item><c>clipboard: receive</c> — current clipboard text is returned as the response body.</item>
///     <item><c>clipboard: clear</c>   — clipboard is emptied.</item>
///     <item><c>filename: &lt;name&gt;</c> — binary body is saved to the Downloads folder.</item>
///   </list>
///
/// The listener binds one prefix per local IPv4 address (see <see cref="NetworkHelper"/>)
/// so it accepts traffic on any interface without requiring administrator privileges.
/// </summary>
public sealed class ListenerService : IDisposable
{
    private readonly AppState _state;
    private readonly DispatcherQueue _ui;
    private readonly KeepAwakeService? _keepAwake;
    // Not readonly: after a failed Start() the HttpListener is left in an unusable state
    // and must be replaced with a fresh instance for the localhost-only fallback retry.
    private HttpListener _listener = new();
    private CancellationTokenSource? _cts;

    /// <param name="state">Shared application state (counters, pause flag, log event).</param>
    /// <param name="ui">UI dispatcher used to marshal clipboard calls onto the UI thread.</param>
    /// <param name="keepAwake">Optional keep-awake service; activated by <c>keepawake: ping</c> requests.</param>
    public ListenerService(AppState state, DispatcherQueue ui, KeepAwakeService? keepAwake = null)
    {
        _state     = state;
        _ui        = ui;
        _keepAwake = keepAwake;
    }

    // ----------------------------------------------------------------- start / stop

    // Wildcard prefix that covers every network interface and IP address on the machine.
    // HTTP.sys requires a URL ACL reservation for this prefix unless the process is elevated.
    // Computed as a property so it always reflects the current port from Settings.
    private static string WildcardPrefix => $"http://+:{Constants.Port}/";

    /// <summary>
    /// Registers HTTP prefixes and starts the accept loop on a background thread.
    ///
    /// <para>
    /// Strategy:
    /// <list type="number">
    ///   <item>Try <c>http://+:PORT/</c> — works if the URL ACL is already registered
    ///         or the process is elevated.</item>
    ///   <item>If that fails, attempt a one-time URL ACL registration via an elevated
    ///         <c>netsh</c> process (triggers a UAC prompt).  On success retry step 1.</item>
    ///   <item>If elevation is declined or fails, fall back to <c>localhost</c> only.</item>
    /// </list>
    /// Once the URL ACL is registered it persists across reboots — UAC is only needed once.
    /// </para>
    /// </summary>
    public void Start()
    {
        // ---- Attempt 1: wildcard prefix (works if URL ACL exists or running as admin) ----
        _listener.Prefixes.Add(WildcardPrefix);
        if (TryStartListener())
        {
            // Wildcard succeeded — all interfaces are bound.
            FinishStart(lan: true);
            return;
        }

        // The failed Start() leaves the listener dead; create a fresh instance.
        try { _listener.Close(); } catch { /* already dead */ }
        _listener = new HttpListener();

#if !STORE_BUILD
        // ---- Attempt 2: register URL ACL via elevated netsh, then retry ----
        // Skipped in Store/MSIX builds: the privateNetworkClientServer capability in the
        // package manifest grants the necessary URL ACL automatically, and spawning a
        // UAC-elevated netsh process in an automated review environment (no interactive
        // user) would block for up to 10 s before timing out — making the app appear to
        // crash at launch.
        if (TryRegisterUrlAcl())
        {
            _listener.Prefixes.Add(WildcardPrefix);
            if (TryStartListener())
            {
                FinishStart(lan: true);
                return;
            }
            // netsh succeeded but Start still failed — should not happen; clean up.
            try { _listener.Close(); } catch { }
            _listener = new HttpListener();
        }
#endif

        // ---- Attempt 3: localhost-only fallback ----
        _listener.Prefixes.Add($"http://localhost:{Constants.Port}/");
        if (!TryStartListener())
            return;   // Even localhost failed — port probably in use, give up.

        FinishStart(lan: false);
    }

    /// <summary>
    /// Tries to register <c>http://+:PORT/</c> as a URL ACL reservation for Everyone by
    /// launching <c>netsh</c> with the <c>runas</c> verb, which triggers a UAC prompt.
    /// Returns <c>true</c> if the reservation was created (or already existed).
    /// </summary>
    private bool TryRegisterUrlAcl()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName        = "netsh",
                // "user=Everyone" works for all locales; the ACL is machine-wide.
                Arguments       = $"http add urlacl url={WildcardPrefix} user=Everyone",
                Verb            = "runas",   // triggers UAC elevation prompt
                UseShellExecute = true,
                WindowStyle     = System.Diagnostics.ProcessWindowStyle.Hidden,
                CreateNoWindow  = true,
            };

            using var proc = System.Diagnostics.Process.Start(psi);
            proc?.WaitForExit(10_000);   // wait up to 10 s for netsh to complete

            // Exit code 0 = created; 183 = already exists — both are success.
            var code = proc?.ExitCode ?? -1;
            if (code is 0 or 183)
            {
                _state.Emit(LogLevel.Info, "URL ACL registered — LAN access enabled permanently");
                return true;
            }

            _state.Emit(LogLevel.Warn, $"netsh urlacl registration returned exit code {code}");
            return false;
        }
        catch (Exception ex)
        {
            // Typically Win32Exception with "The operation was canceled by the user" when
            // the UAC prompt is dismissed, or an IO error if netsh is not found.
            _state.Emit(LogLevel.Warn, $"URL ACL registration skipped: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// Starts the accept loop and emits the startup log line after the listener is bound.
    /// </summary>
    /// <param name="lan"><c>true</c> when the wildcard prefix is active (all interfaces reachable).</param>
    private void FinishStart(bool lan)
    {
        _cts = new CancellationTokenSource();
        _ = Task.Run(() => AcceptLoop(_cts.Token));

        if (lan)
        {
            var ip = NetworkHelper.GetNetworkState().Ip;
            _state.Emit(LogLevel.Success,
                $"Server started on all interfaces — LAN: http://{ip}:{Constants.Port}/");
        }
        else
        {
#if STORE_BUILD
            _state.Emit(LogLevel.Warn,
                $"Listening on localhost:{Constants.Port} only " +
                $"(wildcard binding unavailable — LAN access restricted)");
#else
            _state.Emit(LogLevel.Warn,
                $"Listening on localhost:{Constants.Port} only " +
                $"(UAC was declined — LAN access unavailable)");
            _state.Emit(LogLevel.Info,
                $"To enable LAN access run once as Administrator, or run: " +
                $"netsh http add urlacl url=http://+:{Constants.Port}/ user=Everyone");
#endif
        }
        _state.Emit(LogLevel.Info,
            $"Files saved to: {Constants.DownloadsFolder}");
    }

    /// <summary>
    /// Calls <see cref="HttpListener.Start()"/> and returns <c>true</c> on success.
    /// Logs the error and returns <c>false</c> on failure without throwing.
    /// </summary>
    private bool TryStartListener()
    {
        try
        {
            _listener.Start();
            return true;
        }
        catch (Exception ex)
        {
            // Access denied is expected the first time (no URL ACL); only log at Debug level.
            _state.Emit(LogLevel.Info,
                $"HttpListener.Start failed (will retry): {ex.Message}");
            return false;
        }
    }

    /// <summary>Stops the HTTP listener and cancels the accept loop.</summary>
    public void Stop()
    {
        try { _cts?.Cancel(); }  catch { /* best-effort */ }
        try { _listener.Stop(); } catch { /* best-effort */ }
    }

    /// <summary>Stops and restarts the HTTP listener, rebinding to the current network interfaces.</summary>
    public void Restart()
    {
        Stop();
        try { _listener.Close(); } catch { /* already closed */ }
        _listener = new HttpListener();
        Start();
    }

    /// <inheritdoc/>
    public void Dispose() => Stop();

    // ----------------------------------------------------------------- accept loop

    /// <summary>
    /// Continuously dequeues incoming <see cref="HttpListenerContext"/> objects and
    /// dispatches each one to <see cref="HandleAsync"/> on a thread-pool thread.
    /// Exits cleanly when cancellation is requested or the listener is stopped.
    /// </summary>
    private async Task AcceptLoop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext ctx;
            try
            {
                ctx = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Log unexpected failures so the user sees the server stopped rather
                // than wondering why requests are no longer handled.
                if (!ct.IsCancellationRequested)
                    _state.Emit(LogLevel.Error, $"Accept loop stopped: {ex.Message}");
                break;
            }

            // Handle each request concurrently; never await here to keep accepting.
            _ = Task.Run(() => HandleAsync(ctx));
        }
    }

    // ----------------------------------------------------------------- request dispatcher

    /// <summary>
    /// Validates the HTTP method and pause state, then routes to the appropriate handler.
    /// All unhandled exceptions are caught and surfaced in the activity log.
    /// </summary>
    private async Task HandleAsync(HttpListenerContext ctx)
    {
        try
        {
            // Only POST is supported — reject anything else up-front.
            if (ctx.Request.HttpMethod != "POST")
            {
                await WriteAsync(ctx, 405, "Method not allowed");
                return;
            }

            // Capture the remote IP once; passed to per-request handlers so it appears in the log.
            var sourceIp = ctx.Request.RemoteEndPoint?.Address?.ToString();

            // IP allowlist check — empty list means allow all.
            var allowlist = SettingsService.Current.IpAllowlist;
            if (!NetworkHelper.IsIpAllowed(sourceIp, allowlist))
            {
                _state.Emit(LogLevel.Warn, "Request rejected — IP not in allowlist", sourceIp);
                await WriteAsync(ctx, 403, "Forbidden");
                return;
            }

            // Honour the pause flag; return 503 so the client can detect the paused state.
            if (_state.Paused)
            {
                _state.Emit(LogLevel.Warn, "Request rejected — server is paused", sourceIp);
                await WriteAsync(ctx, 503, "Server is paused");
                return;
            }

            // Enforce bearer token authentication when enabled in settings.
            if (SettingsService.Current.AuthEnabled)
            {
                var authHeader = ctx.Request.Headers["Authorization"] ?? string.Empty;
                var expected   = $"Bearer {SettingsService.Current.AuthToken}";
                if (!string.Equals(authHeader, expected, StringComparison.Ordinal))
                {
                    ctx.Response.Headers["WWW-Authenticate"] = "Bearer";
                    _state.Emit(LogLevel.Warn, "Request rejected — invalid or missing bearer token", sourceIp);
                    await WriteAsync(ctx, 401, "Unauthorized");
                    return;
                }
            }

            // Log every incoming request for easier debugging (remove once stable).
            _state.Emit(LogLevel.Info,
                $"→ {ctx.Request.HttpMethod} headers=[{string.Join(", ", ctx.Request.Headers.AllKeys ?? [])}] qs=[{ctx.Request.QueryString}]",
                sourceIp);

            var clipboardAction = ctx.Request.Headers["clipboard"];

            // Demo-preview: carries the current + next script lines for DemoReceiverWindow.
            // Must be checked BEFORE the clipboard header so a combined request
            // (clipboard: send + demo-push: true) is handled separately.
            var demoPreview = ctx.Request.Headers["demo-preview"];
            var demoCurrent = ctx.Request.Headers["demo-current"];
            if (demoPreview != null || demoCurrent != null)
            {
                var current    = demoCurrent != null ? Uri.UnescapeDataString(demoCurrent) : "";
                var preview    = demoPreview != null ? Uri.UnescapeDataString(demoPreview) : "";
                var senderPort  = ctx.Request.Headers["demo-sender-port"] ?? "";
                var senderToken = ctx.Request.Headers["demo-sender-token"] ?? "";
                var senderAddr  = string.IsNullOrEmpty(senderPort)
                    ? sourceIp
                    : $"{sourceIp}:{senderPort}";
                _state.EmitDemoUpdate(current, preview, senderAddr, senderToken);
                await WriteAsync(ctx, 200, "ok");
                return;
            }

            // Demo-cmd: navigation command sent from the receiver back to the sender PC.
            var demoCmd = ctx.Request.Headers["demo-cmd"];
            if (!string.IsNullOrEmpty(demoCmd))
            {
                _state.EmitDemoCommand(demoCmd);
                await WriteAsync(ctx, 200, "ok");
                return;
            }

            if (!string.IsNullOrEmpty(clipboardAction))
            {
                await HandleClipboardAsync(ctx, clipboardAction, sourceIp);
                return;
            }

            var keepawakeAction = ctx.Request.Headers["keepawake"];
            if (!string.IsNullOrEmpty(keepawakeAction))
            {
                await HandleKeepAwakeAsync(ctx, keepawakeAction);
                return;
            }

            // Accept filename from header OR query string (?filename=...).
            // Query-string values are URL-encoded by iOS Shortcuts and decoded automatically
            // by HttpListenerRequest, so special characters (spaces, umlauts, timestamps)
            // never produce an "invalid header" rejection from HTTP.sys.
            var filename = ctx.Request.Headers["filename"]
                        ?? ctx.Request.QueryString["filename"];
            if (!string.IsNullOrEmpty(filename))
            {
                await HandleFileAsync(ctx, filename, sourceIp);
                return;
            }

            // Neither expected header/query param was present.
            _state.Emit(LogLevel.Error, "Bad request — missing filename or clipboard header", sourceIp);
            await WriteAsync(ctx, 400, "Bad request");
        }
        catch (Exception ex)
        {
            _state.Emit(LogLevel.Error, $"Unhandled error: {ex.Message}");
            try { await WriteAsync(ctx, 500, ex.Message); } catch { /* response may already be started */ }
        }
    }

    // --------------------------------------------------------------- clipboard handlers

    /// <summary>
    /// Handles the three clipboard actions: <c>send</c>, <c>clear</c>, <c>receive</c>.
    /// Clipboard reads and writes must happen on the UI thread, so both helpers marshal
    /// via <see cref="DispatcherQueue.TryEnqueue"/>.
    /// </summary>
    private async Task HandleClipboardAsync(HttpListenerContext ctx, string action, string? sourceIp = null)
    {
        switch (action.ToLowerInvariant())
        {
            case "send":
            {
                var contentType = ctx.Request.ContentType ?? "";
                if (contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    await HandleImageClipboardAsync(ctx, contentType, sourceIp);
                    return;
                }

                // Read the request body as UTF-8 text.
                // Accepts three formats so plain curl AND iOS Shortcuts (JSON mode) both work:
                //   1. Plain text:           hello world
                //   2. JSON string literal:  "hello world"        (iOS Shortcuts, no key)
                //   3. JSON object with key: {"text":"hello"}     (iOS Shortcuts, key = text)
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var raw  = await reader.ReadToEndAsync();
                var text = ExtractText(raw);
                await SetClipboardOnUiAsync(text);
                _state.IncrementClipboardSends();

                // demo-push: silent push — suppress notification and history entry so
                // the presenter's screen stays clean during a live demo.
                var isDemoPush = string.Equals(
                    ctx.Request.Headers["demo-push"], "true", StringComparison.OrdinalIgnoreCase);

                if (!isDemoPush)
                {
                    _state.EmitClipboardReceived(text, sourceIp);
                    _state.Emit(LogLevel.Clipboard,
                        $"Received \u2192 clipboard: \"{Truncate(text, 60)}\"", sourceIp);
                    App.Webhook?.FireClipboardAsync(text, sourceIp);
                }
                else
                {
                    _state.Emit(LogLevel.Info,
                        $"Demo \u2192 clipboard: \"{Truncate(text, 40)}\"", sourceIp);
                }

                await WriteAsync(ctx, 200, "Data copied to clipboard");
                break;
            }

            case "clear":
            {
                await SetClipboardOnUiAsync(string.Empty);
                _state.IncrementClipboardClears();
                _state.Emit(LogLevel.Clipboard, "Clipboard cleared", sourceIp);
                await WriteAsync(ctx, 200, "Clipboard cleared");
                break;
            }

            case "receive":
            {
                // Return the current clipboard text as the response body.
                var data = await GetClipboardOnUiAsync();
                _state.IncrementClipboardReceives();
                _state.Emit(LogLevel.Clipboard,
                    $"Sent clipboard \u2192 device: \"{Truncate(data, 60)}\"", sourceIp);
                await WriteAsync(ctx, 200, data);
                break;
            }

            default:
                _state.Emit(LogLevel.Error, $"Invalid clipboard action: {action}", sourceIp);
                await WriteAsync(ctx, 400, "Invalid clipboard action");
                break;
        }
    }

    // --------------------------------------------------------------- image clipboard handler

    /// <summary>
    /// Reads a binary image body and places it on the clipboard as a bitmap.
    /// Supports any format decodable by <see cref="Windows.Graphics.Imaging.BitmapDecoder"/> (JPEG, PNG, GIF, BMP, TIFF, HEIF).
    /// </summary>
    private async Task HandleImageClipboardAsync(HttpListenerContext ctx, string contentType, string? sourceIp)
    {
        using var ms = new MemoryStream();
        await ctx.Request.InputStream.CopyToAsync(ms);
        ms.Position = 0;

        var tcs = new TaskCompletionSource();
        if (!_ui.TryEnqueue(async () =>
            {
                try
                {
                    var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                    var writer = new Windows.Storage.Streams.DataWriter(stream);
                    writer.WriteBytes(ms.ToArray());
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    stream.Seek(0);

                    var dp = new DataPackage();
                    dp.SetBitmap(Windows.Storage.Streams.RandomAccessStreamReference.CreateFromStream(stream));
                    Clipboard.SetContent(dp);
                    Clipboard.Flush();
                    tcs.TrySetResult();
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }))
        {
            tcs.TrySetException(new InvalidOperationException("UI dispatcher is unavailable."));
        }

        await tcs.Task;
        _state.IncrementClipboardSends();
        _state.Emit(LogLevel.Clipboard,
            $"Received → clipboard: image ({contentType})", sourceIp);
        await WriteAsync(ctx, 200, "Image copied to clipboard");
    }

    // --------------------------------------------------------------- keep-awake handler

    /// <summary>
    /// Handles keep-awake requests (<c>keepawake: ping</c> / <c>keepawake: stop</c>).
    /// Two conditions must both be true before the request is honoured:
    /// <list type="number">
    ///   <item>The receiver's <see cref="AppSettings.AllowKeepAwake"/> master toggle is on.</item>
    ///   <item>The sender's machine name (from the <c>keepawake-sender</c> header) appears in
    ///         <see cref="AppSettings.KeepAwakeSenders"/>.</item>
    /// </list>
    /// Returns 403 with a descriptive message when either check fails.
    /// </summary>
    private async Task HandleKeepAwakeAsync(HttpListenerContext ctx, string action)
    {
        var settings = SettingsService.Current;

        if (!settings.AllowKeepAwake)
        {
            _state.Emit(LogLevel.Warn, "Keep-awake request rejected — not enabled in Settings");
            await WriteAsync(ctx, 403, "Keep-awake not enabled on this server");
            return;
        }

        // Read the sender's self-reported machine name.
        var sender = ctx.Request.Headers["keepawake-sender"] ?? string.Empty;

        // Empty whitelist means no one is authorised even when the master toggle is on.
        if (settings.KeepAwakeSenders.Count == 0)
        {
            _state.Emit(LogLevel.Warn,
                $"Keep-awake request from '{sender}' rejected — no senders are whitelisted");
            await WriteAsync(ctx, 403, "No keep-awake senders are authorised on this server");
            return;
        }

        var authorised = settings.KeepAwakeSenders
            .Any(s => s.Equals(sender, StringComparison.OrdinalIgnoreCase));

        if (!authorised)
        {
            _state.Emit(LogLevel.Warn,
                $"Keep-awake request rejected — '{sender}' is not in the allowed-senders list");
            await WriteAsync(ctx, 403, $"Sender '{sender}' is not authorised");
            return;
        }

        switch (action.ToLowerInvariant())
        {
            case "ping":
                _keepAwake?.Ping();
                await WriteAsync(ctx, 200, "OK");
                break;

            case "stop":
                _keepAwake?.Disable();
                _state.Emit(LogLevel.Info, $"Keep-awake: stopped by {sender}");
                await WriteAsync(ctx, 200, "Keep-awake stopped");
                break;

            default:
                _state.Emit(LogLevel.Error, $"Invalid keepawake action: {action}");
                await WriteAsync(ctx, 400, "Invalid keepawake action");
                break;
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> to the Windows clipboard on the UI thread.
    /// <c>Clipboard.Flush()</c> keeps the data alive after the app exits.
    /// </summary>
    private Task SetClipboardOnUiAsync(string text)
    {
        var tcs = new TaskCompletionSource();

        // TryEnqueue returns false when the DispatcherQueue is shutting down.
        if (!_ui.TryEnqueue(() =>
            {
                try
                {
                    var dp = new DataPackage();
                    dp.SetText(text);
                    Clipboard.SetContent(dp);
                    Clipboard.Flush();
                    tcs.TrySetResult();
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }))
        {
            tcs.TrySetException(new InvalidOperationException("UI dispatcher is unavailable."));
        }

        return tcs.Task;
    }

    /// <summary>
    /// Reads the current clipboard text on the UI thread and returns it.
    /// Returns <see cref="string.Empty"/> if the clipboard does not contain text.
    /// </summary>
    private Task<string> GetClipboardOnUiAsync()
    {
        var tcs = new TaskCompletionSource<string>();

        // async void lambda is intentional here: DispatcherQueueHandler is void-returning,
        // so we use async void to be able to await GetTextAsync() inside the enqueued work.
        // The entire body is wrapped in try/catch so exceptions are routed through the TCS.
        if (!_ui.TryEnqueue(async () =>
            {
                try
                {
                    var content = Clipboard.GetContent();
                    if (content.Contains(StandardDataFormats.Text))
                    {
                        var text = await content.GetTextAsync();
                        tcs.TrySetResult(text ?? string.Empty);
                    }
                    else
                    {
                        tcs.TrySetResult(string.Empty);
                    }
                }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }))
        {
            tcs.TrySetException(new InvalidOperationException("UI dispatcher is unavailable."));
        }

        return tcs.Task;
    }

    // ------------------------------------------------------------------ file handler

    /// <summary>
    /// Saves the request body as a file in <see cref="Constants.DownloadsFolder"/>.
    /// Path-traversal is prevented by stripping all directory components from the filename.
    /// </summary>
    private async Task HandleFileAsync(HttpListenerContext ctx, string filename, string? sourceIp = null)
    {
        var contentLength = ctx.Request.ContentLength64;

        // Log the raw URL so mismatches between what iOS Shortcuts builds and
        // what HTTP.sys delivers are visible in the activity log for debugging.
        _state.Emit(LogLevel.Info,
            $"File request — raw URL: {ctx.Request.Url?.PathAndQuery ?? "(null)"}  " +
            $"filename param: \"{filename}\"", sourceIp);

        // Enforce the maximum file size limit when configured (0 = unlimited).
        var maxMb = SettingsService.Current.MaxFileSizeMb;
        if (maxMb > 0 && contentLength > 0 && contentLength > (long)maxMb * 1024 * 1024)
        {
            _state.Emit(LogLevel.Warn,
                $"File rejected — size {contentLength / 1024.0 / 1024.0:N1} MB exceeds {maxMb} MB limit",
                sourceIp);
            await WriteAsync(ctx, 413, $"File exceeds the {maxMb} MB size limit");
            return;
        }

        // Buffer the entire body into memory before writing to disk.
        using var ms = new MemoryStream();
        await ctx.Request.InputStream.CopyToAsync(ms);
        var data = ms.ToArray();

        // ContentLength64 is -1 when the header is absent; >= 0 means the client
        // declared an explicit length that we can validate.
        if (contentLength >= 0 && data.Length != contentLength)
        {
            _state.Emit(LogLevel.Error, $"Length mismatch on \"{filename}\"", sourceIp);
            await WriteAsync(ctx, 400, "Content length does not match the actual data length");
            return;
        }

        // ── Safe path resolution (supports subfolder routing) ─────────────────────
        // The filename parameter may contain path separators sent by the client to
        // route the file into a subdirectory (e.g. "photos/vacation/img.jpg").
        // We sanitise each segment individually: reject traversal components ("..",
        // "."), strip illegal characters, and then verify the final canonical path
        // stays under the downloads root.
        var rawSegments  = filename.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var safeSegments = new List<string>(rawSegments.Length);

        foreach (var seg in rawSegments)
        {
            // Reject traversal and hidden/device names.
            if (seg == "." || seg == "..")
            {
                _state.Emit(LogLevel.Error, $"Invalid filename — traversal component in \"{filename}\"", sourceIp);
                await WriteAsync(ctx, 400, "Invalid filename");
                return;
            }

            // Strip characters Windows forbids in path components.
            var clean = string.Concat(seg.Split(Path.GetInvalidFileNameChars()));
            if (!string.IsNullOrWhiteSpace(clean))
                safeSegments.Add(clean);
        }

        if (safeSegments.Count == 0)
        {
            _state.Emit(LogLevel.Error, "Invalid filename", sourceIp);
            await WriteAsync(ctx, 400, "Invalid filename");
            return;
        }

        // If the client sent only an extension with no stem (e.g. ".jpg") — which
        // can happen when iOS Shortcuts drops the variable from the URL — fall back
        // to a server-generated timestamp name for the leaf segment.
        var leafName = safeSegments[^1];
        if (string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(leafName)))
        {
            var ext = Path.GetExtension(leafName);
            safeSegments[^1] = DateTimeOffset.Now.ToString("yyyy-MM-dd_HH-mm-ss") + ext;
        }

        // Build the candidate save path and confirm it resolves inside the root.
        var relativePath = Path.Combine([.. safeSegments]);
        var saveDir      = safeSegments.Count > 1
            ? Path.Combine(Constants.DownloadsFolder, Path.Combine([.. safeSegments[..^1]]))
            : Constants.DownloadsFolder;
        var savePath     = Path.Combine(Constants.DownloadsFolder, relativePath);

        // Canonical check: GetFullPath resolves any remaining symlinks / double dots.
        var root = Path.GetFullPath(Constants.DownloadsFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(savePath).StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            _state.Emit(LogLevel.Error, $"Path traversal blocked for \"{filename}\"", sourceIp);
            await WriteAsync(ctx, 400, "Invalid filename");
            return;
        }

        Directory.CreateDirectory(saveDir);
        await File.WriteAllBytesAsync(savePath, data);

        _state.IncrementFilesReceived();
        _state.Emit(LogLevel.File, $"Saved \"{relativePath}\" ({data.Length / 1024.0:N1} KB)", sourceIp);
        var fileInfo = new System.IO.FileInfo(savePath);
        _state.EmitFileReceived(new FileTransferEntry(safeSegments[^1], savePath, fileInfo.Length, sourceIp));
        App.Webhook?.FireFileAsync(safeSegments[^1], fileInfo.Length, sourceIp);
        await WriteAsync(ctx, 200, "File uploaded successfully");
    }

    // ----------------------------------------------------------------- helpers

    /// <summary>Writes a plain-text HTTP response and closes the output stream.</summary>
    private static async Task WriteAsync(HttpListenerContext ctx, int status, string body)
    {
        try
        {
            ctx.Response.StatusCode    = status;
            var bytes                  = Encoding.UTF8.GetBytes(body);
            ctx.Response.ContentType   = "text/plain; charset=utf-8";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
        }
        finally
        {
            // Always close the stream so the client does not hang waiting for the response.
            try { ctx.Response.OutputStream.Close(); } catch { /* already closed */ }
        }
    }

    /// <summary>
    /// Trims <paramref name="s"/> to at most <paramref name="max"/> characters,
    /// replaces newlines with spaces, and appends "…" when truncation occurs.
    /// </summary>
    private static string Truncate(string? s, int max)
    {
        if (string.IsNullOrEmpty(s)) return string.Empty;
        s = s.Replace('\n', ' ').Replace('\r', ' ');
        return s.Length <= max ? s : s[..max] + "\u2026";
    }

    /// <summary>
    /// Extracts plain text from a request body that may be:
    /// <list type="bullet">
    ///   <item>Plain UTF-8 text  →  returned as-is</item>
    ///   <item>JSON string literal <c>"hello"</c>  →  the unquoted string</item>
    ///   <item>JSON object <c>{"text":"hello"}</c>  →  the value of the "text" key</item>
    /// </list>
    /// This lets iOS Shortcuts in JSON body mode work alongside plain <c>curl -d</c> calls.
    /// </summary>
    private static string ExtractText(string raw)
    {
        var trimmed = raw.Trim();

        // Only attempt JSON parsing if the body looks like JSON.
        if (trimmed.StartsWith('"') || trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var root = doc.RootElement;

                // {"text": "..."} — iOS Shortcuts JSON object with a "text" key.
                if (root.ValueKind == JsonValueKind.Object &&
                    root.TryGetProperty("text", out var textProp))
                    return textProp.GetString() ?? string.Empty;

                // "plain string" — JSON string literal.
                if (root.ValueKind == JsonValueKind.String)
                    return root.GetString() ?? string.Empty;
            }
            catch { /* Not valid JSON — fall through and use raw body. */ }
        }

        return raw;
    }
}