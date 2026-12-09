using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SpotifyMcp;

/// <summary>
/// Builds a "same song" key so that remasters, live versions, edits,
/// compilations etc. of one song by one artist collapse together.
/// "Chan Chan - Remastered 2010" and "Chan Chan (En Vivo)" → "chan chan|compay segundo".
/// </summary>
public static class TrackKey
{
    static readonly Regex Brackets = new(@"\s*[\(\[\{][^\)\]\}]*[\)\]\}]", RegexOptions.Compiled);
    static readonly Regex DashSuffix = new(@"\s+[-–—]\s+.*$", RegexOptions.Compiled);
    static readonly Regex Feat = new(@"\s+(feat\.?|ft\.?|featuring)\s+.*$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex NonAlnum = new(@"[^a-z0-9]+", RegexOptions.Compiled);

    // Tags that mean a genuinely different recording/arrangement, so it is NOT a duplicate
    // (unlike "Remastered", "Live", "En Vivo", "Radio Edit", which are treated as the same song).
    static readonly Regex DistinctTags = new(
        @"\b(remix|instrumental|acoustic|acustico|acustica|karaoke|duo|a ?capp?ella|cover|bachata version|salsa version)\b",
        RegexOptions.Compiled);

    /// <summary>Title without version info, original casing (good for BPM lookups).</summary>
    public static string CleanTitle(string title)
    {
        var t = Brackets.Replace(title, "");
        t = DashSuffix.Replace(t, "");
        t = Feat.Replace(t, "");
        t = t.Trim();
        return t.Length > 0 ? t : title.Trim();
    }

    public static string Normalize(string s)
    {
        var decomposed = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return NonAlnum.Replace(sb.ToString().ToLowerInvariant(), " ").Trim();
    }

    public static string Of(string title, IReadOnlyList<string> artists)
    {
        var tags = DistinctTags.Matches(Normalize(title)).Select(m => m.Value.Replace(" ", "")).Distinct().OrderBy(t => t);
        var tagPart = string.Join("+", tags);
        var titlePart = Normalize(CleanTitle(title)) + (tagPart.Length > 0 ? "#" + tagPart : "");
        return $"{titlePart}|{Normalize(artists.Count > 0 ? artists[0] : "")}";
    }

    public static string Of(string title, string artist) => Of(title, new[] { artist });
}
