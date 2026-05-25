// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Collections.ObjectModel;
using System.IO;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using PigeonPost.Models;
using PigeonPost.Services;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PigeonPost;

/// <summary>
/// Floating window for the demo-script sender (PC 2).
/// Lets the presenter load a .txt file, navigate lines one-by-one, and push each line
/// to the receiver's clipboard. Navigation shortcuts: Ctrl+Shift+Right/Left/R.
/// </summary>
public sealed partial class DemoSenderWindow : Window
{
    private readonly DemoSessionService _session;
    private readonly ObservableCollection<string> _lines = [];

    public DemoSenderWindow(PeerEntry peer)
    {
        InitializeComponent();
        Services.LocalizationService.ApplyFlowDirection(RootGrid);
        RootGrid.Loaded += (_, _) =>
        {
            Services.LocalizationService.ApplyLanguage(RootGrid);
            Services.LocalizationService.HookExpanders(RootGrid, DispatcherQueue);
        };

        Title = "Demo Script — PigeonPost";
        PeerNameLabel.Text = $"→ {peer.Name}";

        _session = new DemoSessionService(App.Sender!, App.State)
        {
            TargetPeer = peer,
        };

        _session.PositionChanged += OnPositionChanged;

        ScriptLinesList.ItemsSource = _lines;

        // Size the window comfortably.
        try
        {
            var scale = GetScaleFactor();
            AppWindow?.Resize(new Windows.Graphics.SizeInt32(
                (int)(480 * scale), (int)(520 * scale)));
        }
        catch { /* best-effort */ }

        // Register keyboard shortcuts.
        RootGrid.KeyDown += OnKeyDown;
        RootGrid.Loaded  += (_, _) => RootGrid.Focus(FocusState.Programmatic);

        Closed += (_, _) => _session.Detach();
    }

    // ----------------------------------------------------------------- theme

    public void ApplyTheme(ElementTheme theme) => RootGrid.RequestedTheme = theme;

    // ----------------------------------------------------------------- file loading

    private async void LoadFileButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".txt");
            picker.FileTypeFilter.Add("*");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

            var file = await picker.PickSingleFileAsync();
            if (file is null) return;

            var text  = await Windows.Storage.FileIO.ReadTextAsync(file);
            var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

            _session.LoadLines(lines);

            _lines.Clear();
            foreach (var l in lines)
                if (!string.IsNullOrWhiteSpace(l)) _lines.Add(l);

            RefreshUI();
        }
        catch (Exception ex)
        {
            App.State.Emit(LogLevel.Error, $"Demo: could not load script: {ex.Message}");
        }
    }

    // ----------------------------------------------------------------- navigation

    private async void PrevButton_Click(object sender, RoutedEventArgs e)
        => await _session.PreviousAsync();

    private async void NextButton_Click(object sender, RoutedEventArgs e)
        => await _session.NextAsync();

    private async void ResendButton_Click(object sender, RoutedEventArgs e)
        => await _session.ResendAsync();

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
            case Windows.System.VirtualKey.Right:
                e.Handled = true;
                await _session.NextAsync();
                break;
            case Windows.System.VirtualKey.Left:
                e.Handled = true;
                await _session.PreviousAsync();
                break;
            case Windows.System.VirtualKey.R:
                e.Handled = true;
                await _session.ResendAsync();
                break;
        }
    }

    // ----------------------------------------------------------------- position sync

    private void OnPositionChanged(object? sender, EventArgs e)
        => DispatcherQueue.TryEnqueue(RefreshUI);

    private void RefreshUI()
    {
        var hasLines  = _session.HasLines;
        var idx       = _session.CurrentIndex;
        var total     = _session.TotalLines;

        PositionLabel.Text     = hasLines ? $"Line {idx + 1} of {total}" : "No script loaded";
        PrevButton.IsEnabled   = hasLines && idx > 0;
        NextButton.IsEnabled   = hasLines && idx < total - 1;
        ResendButton.IsEnabled = hasLines && idx >= 0;

        // Update context panel
        ContextPrevText.Text    = hasLines && idx > 0        ? _session.PreviousLine : "—";
        ContextCurrentText.Text = hasLines && idx >= 0       ? _session.CurrentLine  : "(no script)";
        ContextNextText.Text    = hasLines && idx < total - 1 ? _session.PreviewLine  : "(end of script)";

        if (hasLines && idx >= 0 && idx < _lines.Count)
            ScriptLinesList.SelectedIndex = idx;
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
