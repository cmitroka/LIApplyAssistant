using System.Globalization;
using System.Text.RegularExpressions;

namespace CjmApply.Core.Parsing;

public readonly record struct CompensationRange(int Min, int Max);

/// <summary>
/// Parses annual USD compensation from free text (JD body or CompensationText).
/// </summary>
public static partial class CompensationParser
{
    public static CompensationRange? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        // Prefer pay near compensation wording when the JD is long.
        var sample = PreferPayWindow(text);

        var range = RangeWithDollar().Match(sample);
        if (range.Success)
            return FromMatch(range.Groups[1].Value, range.Groups[2].Value, hourly: false);

        range = RangeKStyle().Match(sample);
        if (range.Success)
            return FromMatch(range.Groups[1].Value, range.Groups[2].Value, hourly: false, kSuffix: true);

        range = RangeNoDollarK().Match(sample);
        if (range.Success)
            return FromMatch(range.Groups[1].Value, range.Groups[2].Value, hourly: false, kSuffix: true);

        var single = SingleWithDollar().Match(sample);
        if (single.Success)
        {
            var n = ParseMoney(single.Groups[1].Value, kSuffix: false);
            if (n is > 0)
                return new CompensationRange(n.Value, n.Value);
        }

        single = SingleKStyle().Match(sample);
        if (single.Success)
        {
            var n = ParseMoney(single.Groups[1].Value, kSuffix: true);
            if (n is > 0)
                return new CompensationRange(n.Value, n.Value);
        }

        var hourly = HourlyRange().Match(sample);
        if (hourly.Success)
        {
            var a = ParseMoney(hourly.Groups[1].Value, kSuffix: false);
            var b = ParseMoney(hourly.Groups[2].Value, kSuffix: false);
            if (a is > 0 && b is > 0)
            {
                // Approximate annual: hourly * 2080
                var min = (int)Math.Round(a.Value * 2080d);
                var max = (int)Math.Round(b.Value * 2080d);
                return Normalize(min, max);
            }
        }

        return null;
    }

    private static string PreferPayWindow(string text)
    {
        // Short JDs: scan whole text. Longer: prefer a window near pay wording that
        // actually contains a dollar amount (skip early "competitive compensation" fluff).
        if (text.Length <= 8_000)
            return text;

        var markers = new[]
        {
            "base pay", "base salary", "salary range", "pay range",
            "anticipated", "annual salary", "yearly salary", "compensation",
        };
        var lower = text.ToLowerInvariant();
        foreach (var marker in markers)
        {
            var searchFrom = 0;
            while (searchFrom < lower.Length)
            {
                var idx = lower.IndexOf(marker, searchFrom, StringComparison.Ordinal);
                if (idx < 0) break;
                var start = Math.Max(0, idx - 120);
                var len = Math.Min(2_500, text.Length - start);
                var window = text.Substring(start, len);
                if (DollarAmount().IsMatch(window))
                    return window;
                searchFrom = idx + marker.Length;
            }
        }

        // Fallback: scan the whole JD for dollar ranges (still bounded).
        return text.Length > 40_000 ? text[..40_000] : text;
    }

    private static CompensationRange? FromMatch(
        string left,
        string right,
        bool hourly,
        bool kSuffix = false)
    {
        var a = ParseMoney(left, kSuffix);
        var b = ParseMoney(right, kSuffix);
        if (a is null || b is null || a <= 0 || b <= 0)
            return null;
        var min = a.Value;
        var max = b.Value;
        if (hourly)
        {
            min = (int)Math.Round(min * 2080d);
            max = (int)Math.Round(max * 2080d);
        }
        return Normalize(min, max);
    }

    private static CompensationRange Normalize(int min, int max)
    {
        if (min > max)
            (min, max) = (max, min);
        return new CompensationRange(min, max);
    }

    private static int? ParseMoney(string raw, bool kSuffix)
    {
        var cleaned = raw.Trim().Replace(",", "", StringComparison.Ordinal).Replace("$", "", StringComparison.Ordinal);
        var hasK = kSuffix || cleaned.EndsWith("k", StringComparison.OrdinalIgnoreCase) || cleaned.EndsWith("K");
        if (cleaned.EndsWith("k", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[..^1];

        if (!double.TryParse(cleaned, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
            return null;

        if (hasK)
            value *= 1000;

        if (value is < 1000 or > 2_000_000)
        {
            // Likely misread; reject extremes for annual salaries
            if (!hasK && value is >= 15 and <= 500)
                return null; // bare hourly-looking number without /hr context
            if (value is < 10_000 or > 2_000_000)
                return null;
        }

        return (int)Math.Round(value);
    }

    [GeneratedRegex(@"\$\s*\d", RegexOptions.CultureInvariant)]
    private static partial Regex DollarAmount();

    // $140,000 - $180,000 | $149,000 USD - $175,000 USD | $140000–$180000
    [GeneratedRegex(
        @"\$\s*(\d{1,3}(?:,\d{3})+|\d{4,7})\s*(?:USD|CAD|EUR|GBP)?\s*[-–—to]+\s*\$?\s*(\d{1,3}(?:,\d{3})+|\d{4,7})\s*(?:USD|CAD|EUR|GBP)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RangeWithDollar();

    // $140K - $180K /yr
    [GeneratedRegex(
        @"\$\s*(\d{2,3})\s*[kK]\s*[-–—to]+\s*\$?\s*(\d{2,3})\s*[kK]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RangeKStyle();

    // 120K/yr - 150K/yr
    [GeneratedRegex(
        @"(\d{2,3})\s*[kK]\s*(?:/?\s*yr|/?\s*year)?\s*[-–—to]+\s*(\d{2,3})\s*[kK]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RangeNoDollarK();

    [GeneratedRegex(
        @"\$\s*(\d{1,3}(?:,\d{3})+|\d{5,7})\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SingleWithDollar();

    [GeneratedRegex(
        @"\$\s*(\d{2,3})\s*[kK]\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SingleKStyle();

    [GeneratedRegex(
        @"\$?\s*(\d{2,3}(?:\.\d+)?)\s*[-–—to]+\s*\$?\s*(\d{2,3}(?:\.\d+)?)\s*(?:/?\s*hr|/?\s*hour|per\s+hour)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HourlyRange();
}
