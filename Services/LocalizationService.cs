// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.UI.Xaml;
using Microsoft.Windows.ApplicationModel.Resources;

namespace PigeonPost.Services;

/// <summary>
/// Provides access to localized strings from the Windows App SDK resource system.
/// Works for both packaged (Store) and unpackaged (Winget) builds.
/// </summary>
public static class LocalizationService
{
    private static ResourceLoader? _loader;

    /// <summary>The shared <see cref="ResourceLoader"/> instance (lazily initialized).</summary>
    public static ResourceLoader Loader => _loader ??= new ResourceLoader();

    /// <summary>
    /// Returns the localized string for <paramref name="key"/>.
    /// Falls back to <paramref name="key"/> itself when the resource is missing,
    /// so the UI always displays something useful rather than throwing.
    /// </summary>
    public static string Get(string key)
    {
        try { return Loader.GetString(key); }
        catch { return key; }
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="tag"/> is a right-to-left language.
    /// Add entries here as RTL language files are contributed.
    /// </summary>
    public static bool IsRtl(string tag) =>
        tag is "ar" or "ar-SA" or "ar-AE" or "ar-EG" or "ar-MA" or
               "he" or "he-IL" or
               "fa" or "fa-IR" or
               "ur" or "ur-PK";

    /// <summary>
    /// Sets <see cref="FrameworkElement.FlowDirection"/> on <paramref name="root"/> based
    /// on the active language. Call immediately after <c>InitializeComponent()</c> in every
    /// window so that layout mirroring is in place before the first render.
    /// When an RTL language file is added in the future, no code changes are needed here.
    /// </summary>
    public static void ApplyFlowDirection(FrameworkElement root)
    {
        var saved = SettingsService.Current.Language;
        var effective = string.IsNullOrEmpty(saved)
            ? Windows.Globalization.ApplicationLanguages.Languages.Count > 0
                ? Windows.Globalization.ApplicationLanguages.Languages[0]
                : "en-US"
            : saved;
        root.FlowDirection = IsRtl(effective)
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
    }
}
