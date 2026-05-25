// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PigeonPost.Models;

namespace PigeonPost;

/// <summary>
/// Always-on-top compact window shown on PC 1 (the presenter / projector PC).
/// Displays the most-recently-received demo clipboard line and a preview of the next line.
/// The presenter can fully control the demo script from here without touching PC 2.
///
/// Hotkeys (when this window has focus):
///   Ctrl+Shift+Left  — previous line
///   Ctrl+Shift+Right — next line
///   Ctrl+Shift+R     — resend current line
/// </summary>
public sealed partial class DemoReceiverWindow : Window
{
    private string? _senderAddress;
    private string? _senderToken;

    // Guards against ApplyLanguage (Low priority) overwriting content set by UpdateLines (Normal priority).
    // UpdateLines stores pending content here; the Loaded callback applies it after ApplyLanguage finishes.
    private bool    _contentReady   = false;
    private string? _pendingCurrent;
    private string? _pendingPreview;

    public DemoReceiverWindow(string? senderAddress, string? senderToken = null)
    {
        InitializeComponent();
        Services.LocalizationService.ApplyFlowDirection(RootGrid);
        RootGrid.Loaded += (_, _) =>
        {
            // Defer one frame so Button templates are fully materialized before walking the visual tree.
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                Services.LocalizationService.ApplyLanguage(RootGrid);
                Services.LocalizationService.HookExpanders(RootGrid, DispatcherQueue);

                // Mark ready and flush any content that arrived before the initial translation ran.
                _contentReady = true;
                if (_pendingCurrent != null || _pendingPreview != null)
                {
                    CurrentLineText.Text = string.IsNullOrEmpty(_pendingCurrent) ? "(waiting\u2026)" : _pendingCurrent;
                    PreviewLineText.Text = string.IsNullOrEmpty(_pendingPreview) ? "(end of script)" : _pendingPreview;
                    _pendingCurrent = null;
                    _pendingPreview = null;
                }
            });
        };

        _senderAddress = senderAddress;
        _senderToken   = senderToken;
        Title = "Demo — PigeonPost";

        try
        {
            var scale = GetScaleFactor();
            AppWindow?.Resize(new Windows.Graphics.SizeInt32(
                (int)(340 * scale), (int)(260 * scale)));

            // Always on top so the presenter can see the script on the projected display
            // without switching windows.
            if (AppWindow?.Presenter is Microsoft.UI.Windowing.OverlappedPresenter op)
            {
                op.IsAlwaysOnTop  = true;
                op.IsMaximizable  = false;
                op.IsMinimizable  = false;
                op.IsResizable    = false;
            }
        }
        catch { /* best-effort */ }

        RootGrid.KeyDown += OnKeyDown;
        RootGrid.Loaded  += (_, _) => RootGrid.Focus(FocusState.Programmatic);
    }

    // ----------------------------------------------------------------- theme / updates

    public void ApplyTheme(ElementTheme theme) => RootGrid.RequestedTheme = theme;

    /// <summary>Updates the current and preview lines shown in the window.</summary>
    public void UpdateLines(string current, string preview)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_contentReady)
            {
                // ApplyLanguage hasn't run yet — store for when it does.
                _pendingCurrent = current;
                _pendingPreview = preview;
                return;
            }
            CurrentLineText.Text = string.IsNullOrEmpty(current) ? "(waiting\u2026)" : current;
            PreviewLineText.Text = string.IsNullOrEmpty(preview) ? "(end of script)" : preview;
        });
    }

    /// <summary>Updates the sender address and token used for sending commands back to PC 2.</summary>
    public void UpdateSenderAddress(string? address, string? token = null)
    {
        _senderAddress = address;
        if (token != null) _senderToken = token;
    }

    // ----------------------------------------------------------------- command buttons

    private async void BackButton_Click(object sender, RoutedEventArgs e)
        => await SendCommandAsync("previous");

    private async void ResendButton_Click(object sender, RoutedEventArgs e)
        => await SendCommandAsync("resend");

    private async void NextButton_Click(object sender, RoutedEventArgs e)
        => await SendCommandAsync("next");

    private async System.Threading.Tasks.Task SendCommandAsync(string cmd)
    {
        if (App.Sender is null || string.IsNullOrEmpty(_senderAddress))
        {
            App.State.Emit(LogLevel.Warn, $"Demo receiver: cannot send '{cmd}' — sender address not known yet");
            return;
        }

        try
        {
            // _senderAddress is "host:port" — split out the port.
            var parts = _senderAddress.Split(':');
            var host  = parts[0];
            var port  = parts.Length > 1 && int.TryParse(parts[1], out var p)
                ? p : Services.SettingsService.Current.Port;

            // Use the token the sender delivered in its demo-preview frame.
            var token = _senderToken ?? "";
            var (ok, error) = await App.Sender.SendDemoCmdAsync(host, port, token, cmd).ConfigureAwait(false);
            if (!ok)
                App.State.Emit(LogLevel.Warn, $"Demo receiver: '{cmd}' failed — {error}", host);
        }
        catch (Exception ex)
        {
            App.State.Emit(LogLevel.Error, $"Demo receiver: '{cmd}' exception — {ex.Message}");
        }
    }

    // ----------------------------------------------------------------- keyboard

    private async void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var ctrl  = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        var shift = Microsoft.UI.Input.InputKeyboardSource
            .GetKeyStateForCurrentThread(Windows.System.VirtualKey.Shift)
            .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (!ctrl || !shift) return;

        switch (e.Key)
        {
            case Windows.System.VirtualKey.Left:
                e.Handled = true;
                await SendCommandAsync("previous");
                break;
            case Windows.System.VirtualKey.Right:
                e.Handled = true;
                await SendCommandAsync("next");
                break;
            case Windows.System.VirtualKey.R:
                e.Handled = true;
                await SendCommandAsync("resend");
                break;
        }
    }

    // ----------------------------------------------------------------- DPI

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    private double GetScaleFactor()
    {
        try
        {
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            return GetDpiForWindow(hwnd) / 96.0;
        }
        catch { return 1.0; }
    }
}
