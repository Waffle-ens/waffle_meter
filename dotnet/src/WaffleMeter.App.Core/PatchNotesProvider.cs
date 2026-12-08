namespace WaffleMeter.App.Core;

/// <summary>
/// Pulls ONE version's section out of the bundled <c>RELEASE_NOTES.md</c> — pure/testable string work, kept
/// out of the WPF project (the App loads the embedded file and hands the text in). RELEASE_NOTES.md is a
/// concatenation of <c>"# 패치노트 vX.Y.Z (date)"</c> sections, newest first; each body is <c>"## [태그] 제목"</c>
/// sub-headings + <c>"- "</c> bullets. Used by the one-time post-update patch-note popup, and — every section at
/// once (<see cref="Sections"/>) — by the 업데이트 내역 window in settings.
/// </summary>
public static class PatchNotesProvider
{
    /// <summary>Every version section in file order (newest first, as the file is kept). A section whose heading
    /// carries no <c>vX.Y.Z</c> token, or whose body is empty, is skipped — the list is for people to read, and a
    /// row that opens to nothing is worse than no row. A repeated version keeps its first (newest) section.</summary>
    public static IReadOnlyList<PatchNotesSection> Sections(string? releaseNotesMarkdown)
    {
        var sections = new List<PatchNotesSection>();
        if (string.IsNullOrWhiteSpace(releaseNotesMarkdown))
        {
            return sections;
        }

        string[] lines = releaseNotesMarkdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        while (i < lines.Length)
        {
            if (!IsTopHeading(lines[i]))
            {
                i++;
                continue;
            }

            string heading = lines[i];
            int start = i + 1;
            int end = start;
            while (end < lines.Length && !IsTopHeading(lines[end]))
            {
                end++;
            }

            i = end;
            string? version = VersionOfHeading(heading);
            string body = string.Join("\n", lines[start..end]).Trim();
            if (version is null || body.Length == 0 || !seen.Add(version))
            {
                continue;
            }

            sections.Add(new PatchNotesSection(version, DateOfHeading(heading), body));
        }

        return sections;
    }

    /// <summary>The <c>X.Y.Z</c> of a <c>"# 패치노트 vX.Y.Z (date)"</c> heading: the first <c>v</c> that is followed
    /// by a digit, up to the first character that is neither a digit nor a dot.</summary>
    private static string? VersionOfHeading(string heading)
    {
        for (int i = 0; i < heading.Length - 1; i++)
        {
            if (heading[i] != 'v' || !char.IsDigit(heading[i + 1]) || (i > 0 && char.IsLetterOrDigit(heading[i - 1])))
            {
                continue;
            }

            int end = i + 1;
            while (end < heading.Length && (char.IsDigit(heading[end]) || heading[end] == '.'))
            {
                end++;
            }

            string version = heading[(i + 1)..end].TrimEnd('.');
            return version.Length > 0 ? version : null;
        }

        return null;
    }

    /// <summary>The text inside the heading's last parentheses (the release date), or null.</summary>
    private static string? DateOfHeading(string heading)
    {
        int close = heading.LastIndexOf(')');
        int open = close > 0 ? heading.LastIndexOf('(', close) : -1;
        if (open < 0)
        {
            return null;
        }

        string date = heading[(open + 1)..close].Trim();
        return date.Length > 0 ? date : null;
    }

    /// <summary>The base <c>"X.Y.Z"</c> of a running version string — drops a <c>-dev</c>/<c>-rc</c> prerelease
    /// suffix and any <c>+commit</c> metadata, so a dev build (<c>"2.7.6-dev"</c>) still matches the
    /// <c>"v2.7.6"</c> notes.</summary>
    public static string BaseVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return "";
        }

        int cut = version.IndexOfAny(['-', '+']);
        return (cut >= 0 ? version[..cut] : version).Trim();
    }

    /// <summary>The markdown body of the <c>"# 패치노트 v{version}"</c> section (heading line excluded), trimmed —
    /// or <c>null</c> when that version has no section. Matches on the base version and on a whole version token
    /// (so <c>v2.7.6</c> never matches <c>v2.7.60</c>).</summary>
    public static string? SectionForVersion(string? releaseNotesMarkdown, string? version)
    {
        if (string.IsNullOrWhiteSpace(releaseNotesMarkdown))
        {
            return null;
        }

        string baseVer = BaseVersion(version);
        if (baseVer.Length == 0)
        {
            return null;
        }

        string[] lines = releaseNotesMarkdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        int start = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (IsTopHeading(lines[i]) && HeadingMatchesVersion(lines[i], baseVer))
            {
                start = i + 1;
                break;
            }
        }

        if (start < 0)
        {
            return null;
        }

        int end = lines.Length;
        for (int i = start; i < lines.Length; i++)
        {
            if (IsTopHeading(lines[i]))
            {
                end = i;
                break;
            }
        }

        string body = string.Join("\n", lines[start..end]).Trim();
        return body.Length > 0 ? body : null;
    }

    /// <summary>A top-level <c>"# "</c> heading (a version section start), not a <c>"## "</c> sub-heading.</summary>
    private static bool IsTopHeading(string line)
    {
        string t = line.TrimStart().TrimStart('﻿'); // the first line may still carry the file's BOM
        return t.StartsWith("# ", StringComparison.Ordinal);
    }

    /// <summary>True when the heading contains the version as a WHOLE token: <c>v{baseVer}</c> followed by a
    /// non-<c>[0-9.]</c> char (space, <c>(</c>, end), so <c>v2.7.6</c> does not match <c>v2.7.60</c> or
    /// <c>v2.7.61</c>.</summary>
    private static bool HeadingMatchesVersion(string heading, string baseVer)
    {
        string token = "v" + baseVer;
        int from = 0;
        while (true)
        {
            int idx = heading.IndexOf(token, from, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            int after = idx + token.Length;
            char next = after < heading.Length ? heading[after] : ' ';
            if (!char.IsDigit(next) && next != '.')
            {
                return true;
            }

            from = idx + 1;
        }
    }
}

/// <summary>One version's entry in RELEASE_NOTES.md.</summary>
/// <param name="Version">Bare <c>X.Y.Z</c>, no <c>v</c>.</param>
/// <param name="Date">The date as written in the heading (e.g. <c>2026-12-08</c>), or null when it has none.</param>
/// <param name="Body">The section's markdown, heading line excluded, trimmed.</param>
public sealed record PatchNotesSection(string Version, string? Date, string Body);
