// Copyright (c) 2026 Holger Imbery. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.ApplicationModel.Resources;

namespace PigeonPost.Services;

/// <summary>
/// Provides access to localized strings from the Windows App SDK (MRT Core) resource system.
/// Works for both packaged (Store) and unpackaged (Winget) builds.
///
/// For unpackaged builds x:Uid always resolves from the Windows system display language,
/// which cannot be overridden by any runtime API.  Instead, call
/// <see cref="ApplyLanguage(FrameworkElement)"/> after every window's
/// <c>InitializeComponent()</c> to apply the user-selected language from code-behind.
/// </summary>
public static class LocalizationService
{
    private static ResourceManager? _rm;
    private static ResourceMap? _map;
    private static ResourceContext? _ctx;

    private static (ResourceMap map, ResourceContext ctx) GetMapAndContext()
    {
        if (_map is null || _rm is null)
        {
            _rm  = new ResourceManager();
            _map = _rm.MainResourceMap.GetSubtree("Resources");
        }
        if (_ctx is null)
        {
            _ctx = _rm.CreateResourceContext();
            var lang = SettingsService.Current.Language;
            if (!string.IsNullOrEmpty(lang))
                _ctx.QualifierValues["Language"] = lang;
        }
        return (_map, _ctx);
    }

    private static ResourceMap Map => GetMapAndContext().map;

    /// <summary>
    /// Returns the localized string for <paramref name="key"/> using the user-selected language
    /// (or system language when no preference is saved).  Falls back to <paramref name="key"/>
    /// itself when the resource is missing so the UI always shows something useful.
    /// </summary>
    public static string Get(string key)
    {
        try
        {
            var (map, ctx) = GetMapAndContext();
            var value = map.TryGetValue(key.Replace('.', '/'), ctx)?.ValueAsString;
            return string.IsNullOrEmpty(value) ? key : value;
        }
        catch { return key; }
    }

    /// <summary>
    /// Returns <c>true</c> when <paramref name="tag"/> is a right-to-left language.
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

    /// <summary>
    /// Applies the user-selected language to every named XAML element in the window.
    /// Must be called after <c>InitializeComponent()</c> and after the window's content
    /// tree is fully built.  Does nothing when the saved language is empty (system default).
    ///
    /// Works by walking the visual tree, using each element's <c>Name</c> property as the
    /// MRT Core resource-key prefix (matching the x:Uid convention) and setting the
    /// corresponding translated value for each known property type.
    /// </summary>
    public static void ApplyLanguage(FrameworkElement root)
    {
        var lang = SettingsService.Current.Language;
        if (string.IsNullOrEmpty(lang)) return;

        var (map, ctx) = GetMapAndContext();
        Walk(root, map, ctx);
    }

    // ── Visual tree walker ────────────────────────────────────────────────────

    private static void Walk(DependencyObject node, ResourceMap map, ResourceContext ctx)
    {
        if (node is FrameworkElement fe && !string.IsNullOrEmpty(fe.Name))
            ApplyToElement(fe, map, ctx);

        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            Walk(VisualTreeHelper.GetChild(node, i), map, ctx);
    }

    private static void ApplyToElement(FrameworkElement fe, ResourceMap map, ResourceContext ctx)
    {
        var name = fe.Name;

        switch (fe)
        {
            case TextBlock tb:
                tb.Text = Lookup(map, ctx, name, "Text") ?? tb.Text;
                break;

            case Button btn:
                if (Lookup(map, ctx, name, "Content") is { } btnContent)
                    btn.Content = btnContent;
                break;

            case ToggleSwitch ts:
                if (Lookup(map, ctx, name, "Header") is { } tsHeader)
                    ts.Header = tsHeader;
                break;

            case ComboBox cb:
                if (Lookup(map, ctx, name, "Header") is { } cbHeader)
                    cb.Header = cbHeader;
                if (Lookup(map, ctx, name, "PlaceholderText") is { } cbPlaceholder)
                    cb.PlaceholderText = cbPlaceholder;
                break;

            case TextBox txb:
                if (Lookup(map, ctx, name, "Header") is { } txbHeader)
                    txb.Header = txbHeader;
                if (Lookup(map, ctx, name, "PlaceholderText") is { } txbPlaceholder)
                    txb.PlaceholderText = txbPlaceholder;
                if (Lookup(map, ctx, name, "Text") is { } txbText)
                    txb.Text = txbText;
                break;

            case CheckBox chk:
                if (Lookup(map, ctx, name, "Content") is { } chkContent)
                    chk.Content = chkContent;
                break;

            case RadioButton rb:
                if (Lookup(map, ctx, name, "Content") is { } rbContent)
                    rb.Content = rbContent;
                break;

            case InfoBar ib:
                if (Lookup(map, ctx, name, "Title") is { } ibTitle)
                    ib.Title = ibTitle;
                if (Lookup(map, ctx, name, "Message") is { } ibMessage)
                    ib.Message = ibMessage;
                break;
        }

        // Tooltip (attached property — applies to any element type)
        if (Lookup(map, ctx, name, "ToolTipService.ToolTip") is { } tip)
            ToolTipService.SetToolTip(fe, tip);
    }

    private static string? Lookup(ResourceMap map, ResourceContext ctx, string uid, string property)
    {
        try
        {
            var candidate = map.TryGetValue($"{uid}/{property}", ctx);
            return candidate?.ValueAsString is { Length: > 0 } s ? s : null;
        }
        catch { return null; }
    }
}
