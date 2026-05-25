// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PigeonPost.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace PigeonPost;

/// <summary>
/// Standalone settings window. Replaces the former <c>SettingsDialog</c> ContentDialog.
///
/// Theme changes are applied immediately for live preview.
/// Clicking Cancel (or closing the window without saving) reverts the theme to
/// whatever it was when the window was opened.
/// Clicking Save persists all settings to <c>settings.json</c> and fires
/// <see cref="SettingsSaved"/>.
/// </summary>
public sealed partial class SettingsWindow : Window
{
    /// <summary>Raised when the user clicks Save and all settings have been persisted.</summary>
    public event EventHandler? SettingsSaved;

    /// <summary>Version string shown in the footer, read from the assembly at runtime.</summary>
    public string AppVersion =>
        "v" + (System.Reflection.Assembly.GetExecutingAssembly()
                    .GetName().Version?.ToString(3) ?? "1.0.0");

    /// <summary>Callback that applies a theme string to the main window for live preview.</summary>
    private readonly Action<string> _applyMainTheme;

    /// <summary>Theme that was active when the window was opened (used to revert on cancel).</summary>
    private readonly string _originalTheme;

    /// <summary>Set to <c>true</c> when the user clicks Save so the Closing handler knows not to revert.</summary>
    private bool _saved;

    /// <summary>
    /// Initialises the settings window and pre-populates all controls from
    /// <see cref="SettingsService.Current"/>.
    /// </summary>
    /// <param name="applyMainTheme">
    /// Delegate that applies a theme string ("Light"/"Dark"/"System") to the main window
    /// and the activity-log window for live preview.
    /// </param>
    public SettingsWindow(Action<string> applyMainTheme)
    {
        _applyMainTheme = applyMainTheme;
        _originalTheme  = SettingsService.Current.Theme;

        InitializeComponent();
        Services.LocalizationService.ApplyFlowDirection(RootGrid);
        RootGrid.Opacity = 0;
        RootGrid.Loaded += async (_, _) =>
        {
            Services.LocalizationService.ApplyLanguage(RootGrid);
            Services.LocalizationService.HookExpanders(RootGrid, DispatcherQueue);
            RootGrid.Opacity = 1;
            await CheckFirewallStatusAsync();
        };

        try
        {
            var scale = GetScaleFactor();
            AppWindow?.Resize(new Windows.Graphics.SizeInt32(
                (int)(560 * scale), (int)(580 * scale)));
        }
        catch { /* AppWindow unavailable in some test hosts */ }

        // Pre-populate controls from current settings.
#if STORE_BUILD
        // Store build: StartupTask.GetAsync() is async; fire-and-forget from constructor.
        _ = LoadAutostartStateAsync();

        // Hide the entire Updates section — the Microsoft Store manages updates.
        UpdatesSection.Visibility = Visibility.Collapsed;
#else
        AutostartSwitch.IsOn   = AutostartService.GetEnabled();
        IncludeBetaSwitch.IsOn = SettingsService.Current.IncludeBetaUpdates;
#endif
        DownloadsFolderBox.Text   = SettingsService.Current.DownloadsFolder;
        RequireAuthSwitch.IsOn    = SettingsService.Current.AuthEnabled;
        AuthTokenBox.Password     = SettingsService.Current.AuthToken;
        AllowKeepAwakeSwitch.IsOn            = SettingsService.Current.AllowKeepAwake;
        NotifyOnReceiveSwitch.IsOn           = SettingsService.Current.NotifyOnReceive;
        SenderNamesBox.Text                  = string.Join("\n", SettingsService.Current.KeepAwakeSenders);
        KeepAwakeScheduleBox.Text            = FormatSchedule(SettingsService.Current.KeepAwakeSchedule);
        ExcludeVirtualAdaptersSwitch.IsOn    = SettingsService.Current.ExcludeVirtualAdapters;
        PortBox.Value                        = SettingsService.Current.Port;
        MaxFileSizeBox.Value                 = SettingsService.Current.MaxFileSizeMb;
        IpAllowlistBox.Text                  = string.Join("\n", SettingsService.Current.IpAllowlist);
        TokenRotationIntervalBox.Value       = SettingsService.Current.TokenRotationIntervalDays;
        WebhookEnabledSwitch.IsOn            = SettingsService.Current.WebhookEnabled;
        WebhookUrlBox.Text                   = SettingsService.Current.WebhookUrl ?? string.Empty;
        WebhookClipboardPreviewSwitch.IsOn   = SettingsService.Current.WebhookIncludeClipboardPreview;
        ShowPeersMenuSwitch.IsOn             = SettingsService.Current.ShowPeersMenu;
        ShowClipboardHistorySwitch.IsOn      = SettingsService.Current.ShowClipboardHistory;
        ShowFileTransferHistorySwitch.IsOn   = SettingsService.Current.ShowFileTransferHistory;
        ShowFilesReceivedCardSwitch.IsOn     = SettingsService.Current.ShowFilesReceivedCard;
        ShowClipboardSendsCardSwitch.IsOn    = SettingsService.Current.ShowClipboardSendsCard;
        ShowClipboardReadsCardSwitch.IsOn    = SettingsService.Current.ShowClipboardReadsCard;
        ShowUptimeCardSwitch.IsOn            = SettingsService.Current.ShowUptimeCard;
        UpdateTokenRotationStatus();

        // Select the matching theme radio without triggering the live-preview handler.
        ThemeRadios.SelectionChanged -= ThemeRadios_SelectionChanged;
        SelectThemeRadio(SettingsService.Current.Theme);
        ThemeRadios.SelectionChanged += ThemeRadios_SelectionChanged;

        PopulateLanguageCombo();

        // Revert theme if the window is closed without saving.
        if (AppWindow != null)
            AppWindow.Closing += OnClosing;
    }

    // ── Closing ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Reverts the theme to its pre-settings state when the window is closed without
    /// having been saved (i.e. via the title-bar X or the Cancel button).
    /// </summary>
    private void OnClosing(Microsoft.UI.Windowing.AppWindow sender,
                           Microsoft.UI.Windowing.AppWindowClosingEventArgs args)
    {
        if (!_saved)
        {
            _applyMainTheme(_originalTheme);
            ApplyLocalTheme(_originalTheme);
        }
    }

    // ── Save ─────────────────────────────────────────────────────────────────

    private async void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        // ── Port validation ───────────────────────────────────────────────────
        var newPort = (int)PortBox.Value;
        if (newPort < 1024 || newPort > 65535)
        {
            PortErrorText.Text       = "Port must be between 1024 and 65535.";
            PortErrorText.Visibility = Visibility.Visible;
            return;
        }

        if (newPort != SettingsService.Current.Port)
        {
            // Test-bind to catch port conflicts before committing the new value.
            if (!IsPortAvailable(newPort))
            {
                PortErrorText.Text       = $"Port {newPort} is already in use. Choose a different port.";
                PortErrorText.Visibility = Visibility.Visible;
                return;
            }
        }

        PortErrorText.Visibility = Visibility.Collapsed;

#if STORE_BUILD
        await AutostartService.SetEnabledAsync(AutostartSwitch.IsOn);
#else
        AutostartService.SetEnabled(AutostartSwitch.IsOn);
#endif

        SettingsService.Current.DownloadsFolder    = DownloadsFolderBox.Text;
        SettingsService.Current.Theme              = SelectedThemeTag();
        SettingsService.Current.AuthEnabled        = RequireAuthSwitch.IsOn;
        SettingsService.Current.AuthToken          = AuthTokenBox.Password;
        SettingsService.Current.AllowKeepAwake            = AllowKeepAwakeSwitch.IsOn;
        SettingsService.Current.NotifyOnReceive            = NotifyOnReceiveSwitch.IsOn;
        SettingsService.Current.KeepAwakeSenders           =
            [.. SenderNamesBox.Text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => s.Length > 0)];
        SettingsService.Current.KeepAwakeSchedule          = ParseSchedule(KeepAwakeScheduleBox.Text);
        App.ScheduledKeepAwake?.UpdateSchedule(SettingsService.Current.KeepAwakeSchedule);
        SettingsService.Current.ExcludeVirtualAdapters     = ExcludeVirtualAdaptersSwitch.IsOn;
        SettingsService.Current.Port                       = newPort;
        SettingsService.Current.MaxFileSizeMb              = (int)MaxFileSizeBox.Value;
        SettingsService.Current.IpAllowlist                =
            [.. IpAllowlistBox.Text
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(s => s.Length > 0)];
        SettingsService.Current.TokenRotationIntervalDays  = (int)TokenRotationIntervalBox.Value;
        SettingsService.Current.WebhookEnabled             = WebhookEnabledSwitch.IsOn;
        SettingsService.Current.WebhookUrl                 = WebhookUrlBox.Text.Trim();
        SettingsService.Current.WebhookIncludeClipboardPreview = WebhookClipboardPreviewSwitch.IsOn;
        SettingsService.Current.ShowPeersMenu              = ShowPeersMenuSwitch.IsOn;
        SettingsService.Current.ShowClipboardHistory       = ShowClipboardHistorySwitch.IsOn;
        SettingsService.Current.ShowFileTransferHistory    = ShowFileTransferHistorySwitch.IsOn;
        SettingsService.Current.ShowFilesReceivedCard      = ShowFilesReceivedCardSwitch.IsOn;
        SettingsService.Current.ShowClipboardSendsCard     = ShowClipboardSendsCardSwitch.IsOn;
        SettingsService.Current.ShowClipboardReadsCard     = ShowClipboardReadsCardSwitch.IsOn;
        SettingsService.Current.ShowUptimeCard             = ShowUptimeCardSwitch.IsOn;
        SettingsService.Current.Language                   = (LanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
        // AuthTokenRotatedAt is written directly in RegenerateTokenButton_Click; persist it here too.
#if !STORE_BUILD
        SettingsService.Current.IncludeBetaUpdates = IncludeBetaSwitch.IsOn;
#endif
        SettingsService.Save();

        _saved = true;
        SettingsSaved?.Invoke(this, EventArgs.Empty);
        Close();
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="port"/> can be bound right now
    /// (i.e. no other process is listening on it).
    /// Uses a quick TCP test-bind on localhost; the listener is released immediately.
    /// </summary>
    private static bool IsPortAvailable(int port)
    {
        try
        {
            var tl = new TcpListener(IPAddress.Loopback, port);
            tl.Start();
            tl.Stop();
            return true;
        }
        catch { return false; }
    }

    // ── Firewall ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Checks whether a Windows Firewall inbound rule for the configured port exists
    /// and updates the status icon, text, and button visibility accordingly.
    /// </summary>
    private async Task CheckFirewallStatusAsync()
    {
        var port = (int)PortBox.Value;

        FirewallStatusIcon.Glyph = "\uE72C";
        FirewallStatusIcon.ClearValue(IconElement.ForegroundProperty);
        FirewallStatusText.Text = LocalizationService.Get("FirewallStatusChecking");
        AddFirewallRuleButton.Visibility = Visibility.Collapsed;

        bool hasRule = await FirewallService.HasRuleForPortAsync(port);

        if (hasRule)
        {
            FirewallStatusIcon.Glyph = "\uE73E";
            FirewallStatusIcon.Foreground =
                Application.Current.Resources["SystemFillColorSuccessBrush"] as Brush;
            FirewallStatusText.Text = string.Format(
                LocalizationService.Get("FirewallStatusOk"), port);
            AddFirewallRuleButton.Visibility = Visibility.Collapsed;
        }
        else
        {
            FirewallStatusIcon.Glyph = "\uE7BA";
            FirewallStatusIcon.Foreground =
                Application.Current.Resources["SystemFillColorCautionBrush"] as Brush;
            FirewallStatusText.Text = string.Format(
                LocalizationService.Get("FirewallStatusMissing"), port);
            AddFirewallRuleButton.Visibility = Visibility.Visible;
        }
    }

    /// <summary>
    /// Launches an elevated process to add the inbound firewall rule for the current port,
    /// then re-checks the status.
    /// </summary>
    private async void AddFirewallRuleButton_Click(object sender, RoutedEventArgs e)
    {
        var port = (int)PortBox.Value;

        AddFirewallRuleButton.IsEnabled = false;
        FirewallStatusIcon.Glyph = "\uE72C";
        FirewallStatusIcon.ClearValue(IconElement.ForegroundProperty);
        FirewallStatusText.Text = LocalizationService.Get("FirewallStatusAdding");

        bool added = await FirewallService.AddRuleElevated(port);
        AddFirewallRuleButton.IsEnabled = true;

        if (!added)
        {
            FirewallStatusIcon.Glyph = "\uE7BA";
            FirewallStatusIcon.Foreground =
                Application.Current.Resources["SystemFillColorCautionBrush"] as Brush;
            FirewallStatusText.Text = LocalizationService.Get("FirewallStatusCancelled");
            AddFirewallRuleButton.Visibility = Visibility.Visible;
            return;
        }

        await CheckFirewallStatusAsync();
    }

    // ── Cancel ───────────────────────────────────────────────────────────────

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Close();

    // ── Advanced settings toggle ──────────────────────────────────────────────

    private void ShowAdvancedSwitch_Toggled(object sender, RoutedEventArgs e)
    {
        AdvancedSettingsPanel.Visibility = ShowAdvancedSwitch.IsOn
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    // ── Theme live preview ────────────────────────────────────────────────────

    /// <summary>
    /// Applies the selected theme immediately to both the main window (via callback)
    /// and this window's own root so the user gets a live preview.
    /// </summary>
    private void ThemeRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var theme = SelectedThemeTag();
        _applyMainTheme(theme);
        ApplyLocalTheme(theme);
    }

    // ── Browse for folder ─────────────────────────────────────────────────────

    /// <summary>Opens a FolderPicker using this window's own HWND and updates the path box.</summary>
    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();

        // Bind the picker to this window's HWND (no external host window needed).
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));

        picker.SuggestedStartLocation = PickerLocationId.Downloads;
        picker.FileTypeFilter.Add("*");

        var folder = await picker.PickSingleFolderAsync();
        if (folder is not null)
            DownloadsFolderBox.Text = folder.Path;
    }

    // ── Update check ─────────────────────────────────────────────────────────

    /// <summary>
    /// Checks for a newer release on GitHub. On the second click (when an update was found)
    /// it downloads and applies the update.
    /// Compiled only for the Winget/Velopack build — Store builds hide this button entirely.
    /// </summary>
    private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
    {
#if !STORE_BUILD
        if (CheckUpdateButton.Tag as string != "update-ready")
        {
            CheckUpdateButton.IsEnabled = false;
            CheckUpdateButton.Content   = LocalizationService.Get("UpdateChecking");
            UpdateStatusText.Visibility = Visibility.Collapsed;

            var update = await UpdateService.CheckForUpdatesAsync(IncludeBetaSwitch.IsOn);

            if (update is null)
            {
                UpdateStatusText.Text       = LocalizationService.Get("UpdateUpToDate");
                UpdateStatusText.Visibility = Visibility.Visible;
                CheckUpdateButton.Content   = LocalizationService.Get("CheckUpdateButton.Content");
                CheckUpdateButton.IsEnabled = true;
            }
            else
            {
                var newVer = update.TargetFullRelease?.Version?.ToString() ?? "newer version";
                UpdateStatusText.Text       = string.Format(LocalizationService.Get("UpdateAvailable"), newVer);
                UpdateStatusText.Visibility = Visibility.Visible;
                CheckUpdateButton.Content   = LocalizationService.Get("UpdateDownloadInstall");
                CheckUpdateButton.Tag       = "update-ready";
                CheckUpdateButton.IsEnabled = true;
                CheckUpdateButton.DataContext = update;
            }

            return;
        }

        if (CheckUpdateButton.DataContext is not Velopack.UpdateInfo pendingUpdate) return;

        CheckUpdateButton.IsEnabled = false;
        CheckUpdateButton.Content   = LocalizationService.Get("UpdateDownloading");
        UpdateStatusText.Text       = LocalizationService.Get("UpdateDownloadingMessage");

        await UpdateService.DownloadAndApplyAsync(pendingUpdate, pct =>
            DispatcherQueue.TryEnqueue(() =>
                CheckUpdateButton.Content = string.Format(LocalizationService.Get("UpdateDownloadingPct"), pct)));
#endif
    }

#if STORE_BUILD
    /// <summary>
    /// Asynchronously loads the StartupTask state and updates the toggle switch.
    /// Called from the constructor as a fire-and-forget because StartupTask.GetAsync is async.
    /// </summary>
    private async Task LoadAutostartStateAsync()
    {
        AutostartSwitch.IsOn = await AutostartService.GetEnabledAsync();
    }
#endif

    // ── Security ──────────────────────────────────────────────────────────────

    private void CopyTokenButton_Click(object sender, RoutedEventArgs e)
    {
        var dp = new DataPackage();
        dp.SetText(AuthTokenBox.Password);
        Clipboard.SetContent(dp);
    }

    private void RegenerateTokenButton_Click(object sender, RoutedEventArgs e)
    {
        var newToken = SettingsService.GenerateToken();
        AuthTokenBox.Password                          = newToken;
        SettingsService.Current.AuthToken              = newToken;
        SettingsService.Current.AuthTokenRotatedAt     = DateTimeOffset.UtcNow;
        UpdateTokenRotationStatus();
    }

    /// <summary>
    /// Updates the "last rotated" label and the overdue warning icon below the token box.
    /// </summary>
    private void UpdateTokenRotationStatus()
    {
        var rotatedAt    = SettingsService.Current.AuthTokenRotatedAt;
        var intervalDays = SettingsService.Current.TokenRotationIntervalDays;

        if (rotatedAt.HasValue)
        {
            TokenRotatedAtText.Text = string.Format(LocalizationService.Get("TokenLastRotated"), rotatedAt.Value.ToLocalTime().ToString("yyyy-MM-dd"));
            var overdue = intervalDays > 0 &&
                          (DateTimeOffset.UtcNow - rotatedAt.Value).TotalDays >= intervalDays;
            TokenOverdueIcon.Visibility = overdue ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            TokenRotatedAtText.Text = LocalizationService.Get("TokenNeverRotated");
            TokenOverdueIcon.Visibility = intervalDays > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void RevealTokenButton_Checked(object sender, RoutedEventArgs e)
    {
        AuthTokenBox.PasswordRevealMode = PasswordRevealMode.Visible;
        RevealTokenIcon.Glyph = "\uED1A"; // eye-hide glyph
    }

    private void RevealTokenButton_Unchecked(object sender, RoutedEventArgs e)
    {
        AuthTokenBox.PasswordRevealMode = PasswordRevealMode.Hidden;
        RevealTokenIcon.Glyph = "\uE7B3"; // eye glyph
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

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

    private string SelectedThemeTag() =>
        (ThemeRadios.SelectedItem as RadioButton)?.Tag as string ?? "System";

    private void SelectThemeRadio(string theme)
    {
        foreach (var item in ThemeRadios.Items)
        {
            if (item is RadioButton rb && rb.Tag as string == theme)
            {
                ThemeRadios.SelectedItem = rb;
                return;
            }
        }
        if (ThemeRadios.Items.Count > 0)
            ThemeRadios.SelectedIndex = ThemeRadios.Items.Count - 1;
    }

    /// <summary>Applies the theme to this window's own root grid.</summary>
    private void ApplyLocalTheme(string theme)
    {
        RootGrid.RequestedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark"  => ElementTheme.Dark,
            _       => ElementTheme.Default,
        };
    }

    /// <summary>Applies the theme to this window's root grid (called from MainWindow).</summary>
    public void ApplyTheme(ElementTheme theme) => RootGrid.RequestedTheme = theme;

    // ── Webhook ───────────────────────────────────────────────────────────────

    private async void TestWebhookButton_Click(object sender, RoutedEventArgs e)
    {
        var url = WebhookUrlBox.Text.Trim();
        if (string.IsNullOrEmpty(url))
        {
            WebhookTestStatusText.Text       = LocalizationService.Get("WebhookEnterUrl");
            WebhookTestStatusText.Visibility = Visibility.Visible;
            return;
        }

        TestWebhookButton.IsEnabled      = false;
        WebhookTestStatusText.Text       = LocalizationService.Get("WebhookSending");
        WebhookTestStatusText.Visibility = Visibility.Visible;

        var svc = new Services.WebhookService();
        var ok  = await svc.TestAsync(url).ConfigureAwait(false);

        DispatcherQueue.TryEnqueue(() =>
        {
            WebhookTestStatusText.Text  = ok ? LocalizationService.Get("WebhookSuccess") : LocalizationService.Get("WebhookFailed");
            TestWebhookButton.IsEnabled = true;
        });
    }

    // ── Schedule helpers ──────────────────────────────────────────────────────

    private static string FormatSchedule(System.Collections.Generic.List<Models.KeepAwakeScheduleEntry>? entries)
    {
        if (entries is null || entries.Count == 0) return string.Empty;
        return string.Join("\n", entries.Select(e =>
            $"{string.Join(" ", e.Days.Select(d => d.ToString()[..3]))} {e.Start:HH\\:mm}-{e.End:HH\\:mm}"));
    }

    private static System.Collections.Generic.List<Models.KeepAwakeScheduleEntry> ParseSchedule(string text)
    {
        var result = new System.Collections.Generic.List<Models.KeepAwakeScheduleEntry>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        static DayOfWeek? ParseDay(string s) => s.ToUpperInvariant() switch
        {
            "MON" or "MONDAY"    => DayOfWeek.Monday,
            "TUE" or "TUESDAY"   => DayOfWeek.Tuesday,
            "WED" or "WEDNESDAY" => DayOfWeek.Wednesday,
            "THU" or "THURSDAY"  => DayOfWeek.Thursday,
            "FRI" or "FRIDAY"    => DayOfWeek.Friday,
            "SAT" or "SATURDAY"  => DayOfWeek.Saturday,
            "SUN" or "SUNDAY"    => DayOfWeek.Sunday,
            _ => null,
        };

        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var lastSpace = line.LastIndexOf(' ');
                if (lastSpace < 0) continue;
                var dayPart  = line[..lastSpace].Trim();
                var timePart = line[(lastSpace + 1)..].Trim();
                var dashIdx  = timePart.IndexOf('-');
                if (dashIdx < 0) continue;
                if (!TimeOnly.TryParse(timePart[..dashIdx], out var start)) continue;
                if (!TimeOnly.TryParse(timePart[(dashIdx + 1)..], out var end)) continue;

                var days = new System.Collections.Generic.List<DayOfWeek>();
                foreach (var tok in dayPart.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (tok.Contains('-'))
                    {
                        var rangeParts = tok.Split('-');
                        if (rangeParts.Length == 2)
                        {
                            var from = ParseDay(rangeParts[0]);
                            var to   = ParseDay(rangeParts[1]);
                            if (from.HasValue && to.HasValue)
                            {
                                int f = (int)from.Value, t = (int)to.Value;
                                if (t < f) t += 7;
                                for (int d = f; d <= t; d++)
                                    days.Add((DayOfWeek)(d % 7));
                            }
                        }
                    }
                    else
                    {
                        var day = ParseDay(tok);
                        if (day.HasValue) days.Add(day.Value);
                    }
                }
                if (days.Count > 0)
                    result.Add(new Models.KeepAwakeScheduleEntry { Days = days, Start = start, End = end });
            }
            catch { /* skip malformed lines */ }
        }
        return result;
    }

    // ── Language ──────────────────────────────────────────────────────────────

    private void PopulateLanguageCombo()
    {
        var items = new[]
        {
            new ComboBoxItem { Content = "Follow Windows (automatic)",  Tag = "" },
            new ComboBoxItem { Content = "English (United States)",     Tag = "en-US" },
            new ComboBoxItem { Content = "Deutsch (Deutschland)",       Tag = "de-DE" },
            new ComboBoxItem { Content = "Français (France)",           Tag = "fr-FR" },
            new ComboBoxItem { Content = "Español (España)",            Tag = "es-ES" },
            new ComboBoxItem { Content = "Italiano (Italia)",           Tag = "it-IT" },
            new ComboBoxItem { Content = "हिन्दी (भारत)",              Tag = "hi-IN" },
            new ComboBoxItem { Content = "简体中文（中国）",              Tag = "zh-CN" },
        };
        foreach (var item in items)
            LanguageCombo.Items.Add(item);

        var saved = SettingsService.Current.Language;
        LanguageCombo.SelectionChanged -= LanguageCombo_SelectionChanged;
        LanguageCombo.SelectedItem = items.FirstOrDefault(i => (string)i.Tag! == saved) ?? items[0];
        LanguageCombo.SelectionChanged += LanguageCombo_SelectionChanged;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        LanguageRestartInfoBar.IsOpen = true;
    }

    private void RestartApp_Click(object sender, RoutedEventArgs e)
    {
        // Save immediately so the new language override is applied on restart.
        SettingsService.Current.Language = (LanguageCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? string.Empty;
        SettingsService.Save();
        Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
    }
}
