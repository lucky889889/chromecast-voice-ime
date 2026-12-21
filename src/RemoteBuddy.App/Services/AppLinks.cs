// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Diagnostics;
using RemoteBuddy.Core.Localization;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.Services;

internal static class AppLinks
{
    private const string ChineseWebsiteUrl = "https://remote.zfdang.com";
    private const string EnglishWebsiteUrl = "https://remote.zfdang.com/index.en.html";
    internal const string ProjectGitHubUrl = "https://github.com/lucky889889/chromecast-voice-ime";
    internal const string ProjectReleasesUrl = "https://github.com/lucky889889/chromecast-voice-ime/releases";
    internal const string UpstreamGitHubUrl = "https://github.com/zfdang/remote-buddy-windows";
    internal const string GitHubUrl = UpstreamGitHubUrl;
    internal const string CapsWriterReleasesUrl = "https://github.com/HaujetZhao/CapsWriter-Offline/releases";

    internal static string WebsiteUrl => AppLocalization.IsChinese ? ChineseWebsiteUrl : EnglishWebsiteUrl;
    internal static string DevicesFaqUrl => FaqSection("hardware");
    internal static string InputMethodsFaqUrl => FaqSection("input-methods");
    internal static string ButtonMappingFaqUrl => FaqSection("button-mapping");
    internal static string ApplicationIntegrationFaqUrl => FaqSection("integrations");
    internal static string FaqItem(string anchor) => FaqSection(anchor);

    private static string FaqSection(string anchor)
    {
        string baseUrl = AppLocalization.IsChinese
            ? "https://remote.zfdang.com/faq.html"
            : "https://remote.zfdang.com/faq_en.html";
        return $"{baseUrl}#{anchor}";
    }

    internal static void OpenExternalUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        string? failureReason = null;
        bool opened = WindowsApplicationLauncher.OpenUrl(url, reason => failureReason = reason);
        if (opened) return;

        // When the Windows desktop shell itself runs elevated (e.g. UAC disabled / built-in Admin),
        // ExplorerShellLauncher refuses to de-elevate; fall back to direct ShellExecute for safe web URLs.
        if (CustomActionUrlPolicy.TryValidateUrl(url, out var uri) &&
            uri != null &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
                return;
            }
            catch (Exception ex)
            {
                failureReason = ex.Message;
            }
        }

        ActionFeedback.ReportFailure(
            AppLocalization.Get("Service_Launch_OpenUrl"),
            failureReason ?? AppLocalization.Get("Service_Launch_InvalidUrl"));
    }
}
