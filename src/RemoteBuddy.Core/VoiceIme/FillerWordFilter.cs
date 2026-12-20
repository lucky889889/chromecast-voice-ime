// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Text.RegularExpressions;

namespace RemoteBuddy.Core.VoiceIme;

/// <summary>
/// Zero-latency offline filter for isolated spoken Chinese filler words accompanied by punctuation pauses,
/// preserving standalone confirmations like "嗯" and normal phrases like "那个软件" or "还不错啊".
/// </summary>
public static partial class FillerWordFilter
{
    private const string Fillers = "(?:嗯+|呃+|额+|啊+|哎+|唉+|诶+|噢+|哦+|呐+|那个|就是说|怎么说呢)";

    // Leading filler followed by pause punctuation and remaining sentence content.
    [GeneratedRegex("^" + Fillers + "[，,、。\\.！!？\\?…\\s]+(?=.+)", RegexOptions.Compiled)]
    private static partial Regex LeadingFillerRegex();

    // Mid-sentence filler surrounded by pause punctuation.
    [GeneratedRegex("([，,、；;。\\.！!？\\?])" + Fillers + "[，,、…\\s]+", RegexOptions.Compiled)]
    private static partial Regex MidSentenceFillerRegex();

    // Trailing filler preceded by pause punctuation at the end of a sentence.
    [GeneratedRegex("([，,、；;])" + Fillers + "([。\\.！!？\\?…]*)$", RegexOptions.Compiled)]
    private static partial Regex TrailingFillerRegex();

    // Collapse repeated pause punctuation created after stripping fillers.
    [GeneratedRegex("[，,]{2,}", RegexOptions.Compiled)]
    private static partial Regex DuplicateCommaRegex();

    public static string Clean(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;

        string current = text.Trim();
        string previous;
        int guard = 0;
        do
        {
            previous = current;
            current = LeadingFillerRegex().Replace(current, string.Empty);
            current = MidSentenceFillerRegex().Replace(current, "$1");
            current = TrailingFillerRegex().Replace(current, "$2");
            current = DuplicateCommaRegex().Replace(current, "，");
            current = current.Trim();
        }
        while (!string.Equals(current, previous, StringComparison.Ordinal) && ++guard < 5);

        return string.IsNullOrWhiteSpace(current) ? text.Trim() : current;
    }
}
