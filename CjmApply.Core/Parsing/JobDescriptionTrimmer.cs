using System.Text;
using System.Text.RegularExpressions;

namespace CjmApply.Core.Parsing;

/// <summary>
/// Shared JD trimmer for capture + retrim. Drops LinkedIn boilerplate while keeping
/// role content and any pay/salary/comp/bonus/equity lines. Never returns less than
/// 40% of the original length (falls back to original on over-aggressive detection).
/// </summary>
public static partial class JobDescriptionTrimmer
{
    private const double MinKeepRatio = 0.40;

    private static readonly string[] DropHeadingNeedles =
    [
        "equal opportunity",
        "equal employment",
        "eeo",
        "eeoc",
        "affirmative action",
        "accommodation",
        "disability",
        "diversity statement",
        "diversity equity",
        "diversity, equity",
        "benefits",
        "perks",
        "what we offer",
        "what you'll get",
        "what youll get",
        "our benefits",
        "our perks",
        "about us",
        "about the company",
        "about the organization",
        "about our company",
        "who we are",
        "our company",
        "our mission",
        "our values",
        "our culture",
        "why join",
        "why you'll love",
        "why youll love",
        "why work",
        "life at ",
        "privacy notice",
        "privacy policy",
        "similar jobs",
        "people also viewed",
        "recruitment agencies",
        "agency referrals",
        "no agencies",
        "unsolicited resumes",
        "background check disclosure",
        "voluntary self-identification",
        "e-verify",
        "everify",
        "recruiting fraud",
        "recruitment fraud",
        "fraudulent",
        "pay transparency",
        "equal pay act",
    ];

    private static readonly string[] KeepHeadingNeedles =
    [
        "responsibilities",
        "what you'll do",
        "what youll do",
        "what you will do",
        "the role",
        "about the role",
        "about the job",
        "about this role",
        "about this job",
        "position summary",
        "job summary",
        "job description",
        "overview",
        "requirements",
        "qualifications",
        "what we're looking for",
        "what were looking for",
        "you have",
        "you bring",
        "must have",
        "nice to have",
        "preferred",
        "required",
        "skills",
        "experience",
        "tech stack",
        "technologies",
        "compensation",
        "salary",
        "pay",
        "base pay",
        "bonus",
        "equity",
        "location",
        "remote",
        "hybrid",
        "travel",
        "clearance",
        "citizenship",
        "security clearance",
        "work authorization",
        "team",
        "reporting",
        "reports to",
    ];

    /// <summary>Trims boilerplate from a LinkedIn job description.</summary>
    public static string? Trim(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var normalized = Normalize(text);
        var trimmed = TrimCore(normalized);

        if (string.IsNullOrWhiteSpace(trimmed))
            return normalized;

        // Guard: never store less than 40% of the original (bad section detection).
        if (trimmed.Length < normalized.Length * MinKeepRatio)
            return normalized;

        return trimmed;
    }

    /// <summary>Normalizes whitespace without dropping content.</summary>
    public static string Normalize(string text) =>
        text
            .Replace('\u00a0', ' ')
            .Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Trim();

    private static string TrimCore(string normalized)
    {
        var lines = normalized.Split('\n');
        var output = new StringBuilder();
        var dropping = false;

        foreach (var raw in lines)
        {
            var line = raw.TrimEnd();
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                if (!dropping && output.Length > 0)
                    output.Append('\n');
                continue;
            }

            if (LooksLikeHeading(trimmed))
            {
                dropping = ShouldDropHeading(trimmed);
                if (dropping)
                    continue;
            }
            else if (!dropping && StartsDropSection(trimmed) && !LooksLikePayLine(trimmed))
            {
                // Paragraph-start boilerplate without a formal heading.
                dropping = true;
                continue;
            }

            if (dropping)
            {
                if (LooksLikePayLine(trimmed))
                {
                    output.Append(trimmed).Append('\n');
                    continue;
                }

                continue;
            }

            if (IsStandaloneBoilerplateLine(trimmed))
                continue;

            output.Append(trimmed).Append('\n');
        }

        var result = CollapseBlankLines(output.ToString()).Trim();
        return result.Length > 0 ? result : normalized;
    }

    private static bool LooksLikeHeading(string line)
    {
        if (line.Length > 80)
            return false;
        if (line.EndsWith(':'))
            return true;
        if (line.Length <= 48 && !line.Contains('.') && HeadingLike().IsMatch(line))
            return true;
        return false;
    }

    private static bool ShouldDropHeading(string heading)
    {
        var h = heading.TrimEnd(':').ToLowerInvariant();
        if (KeepHeadingNeedles.Any(k => h.Contains(k, StringComparison.Ordinal)))
            return false;
        if (DropHeadingNeedles.Any(k => h.Contains(k, StringComparison.Ordinal)))
            return true;

        // "About Contoso" / "About Acme Corp" company intros (not about the role/job).
        if (h.StartsWith("about ", StringComparison.Ordinal)
            && !h.StartsWith("about the role", StringComparison.Ordinal)
            && !h.StartsWith("about the job", StringComparison.Ordinal)
            && !h.StartsWith("about this role", StringComparison.Ordinal)
            && !h.StartsWith("about this job", StringComparison.Ordinal)
            && !h.StartsWith("about the position", StringComparison.Ordinal)
            && !h.StartsWith("about the opportunity", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Long paragraph that clearly opens a droppable section (About us / Benefits / EEO).
    /// Ambiguous lines are not matched (kept).
    /// </summary>
    private static bool StartsDropSection(string line)
    {
        if (line.Length < 12 || LooksLikePayLine(line))
            return false;

        var t = line.ToLowerInvariant();
        if (t.StartsWith("about us", StringComparison.Ordinal)
            || t.StartsWith("about the company", StringComparison.Ordinal)
            || t.StartsWith("who we are", StringComparison.Ordinal)
            || t.StartsWith("our mission", StringComparison.Ordinal)
            || t.StartsWith("our values", StringComparison.Ordinal)
            || t.StartsWith("our culture", StringComparison.Ordinal)
            || t.StartsWith("benefits", StringComparison.Ordinal)
            || t.StartsWith("perks", StringComparison.Ordinal)
            || t.StartsWith("what we offer", StringComparison.Ordinal)
            || t.StartsWith("we are an equal opportunity", StringComparison.Ordinal)
            || t.StartsWith("equal opportunity employer", StringComparison.Ordinal)
            || t.StartsWith("truckstop provides equal employment", StringComparison.Ordinal)
            || t.StartsWith("we provide equal employment", StringComparison.Ordinal)
            || t.StartsWith("company provides equal employment", StringComparison.Ordinal)
            || t.StartsWith("all qualified applicants will receive consideration", StringComparison.Ordinal))
        {
            return true;
        }

        // "About <CompanyName>" short openers (not "About the role/job").
        if (AboutCompanyOpen().IsMatch(line)
            && !t.Contains("about the role", StringComparison.Ordinal)
            && !t.Contains("about the job", StringComparison.Ordinal)
            && !t.Contains("about this role", StringComparison.Ordinal)
            && !t.Contains("about this job", StringComparison.Ordinal)
            && !t.Contains("about the position", StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

    internal static bool LooksLikePayLine(string line)
    {
        var t = line.ToLowerInvariant();
        if (line.Contains('$'))
            return true;
        if (t.Contains("base pay", StringComparison.Ordinal)
            || t.Contains("base salary", StringComparison.Ordinal)
            || t.Contains("salary range", StringComparison.Ordinal)
            || t.Contains("pay range", StringComparison.Ordinal)
            || t.Contains("compensation range", StringComparison.Ordinal)
            || t.Contains("anticipated", StringComparison.Ordinal) && (t.Contains("pay") || t.Contains("salary")))
        {
            return true;
        }

        if ((t.Contains("bonus") || t.Contains("equity") || t.Contains("rsu") || t.Contains("stock"))
            && (t.Contains("eligible") || t.Contains("target") || t.Contains("grant") || t.Contains("%")))
        {
            return true;
        }

        return false;
    }

    private static bool IsStandaloneBoilerplateLine(string line)
    {
        var t = line.ToLowerInvariant();

        // LinkedIn tracking tags
        if (LiTag().IsMatch(line))
            return true;

        // URL-only / learn-more trailers
        if (UrlOnly().IsMatch(line))
            return true;
        if (t.StartsWith("learn more", StringComparison.Ordinal))
            return true;

        if (t.StartsWith("we are an equal opportunity", StringComparison.Ordinal))
            return true;
        if (t.Contains("equal opportunity employer", StringComparison.Ordinal) && line.Length < 400)
            return true;
        if (t.Contains("equal employment opportunities", StringComparison.Ordinal) && line.Length < 500)
            return true;
        if (t.Contains("prohibits discrimination", StringComparison.Ordinal) && line.Length < 500)
            return true;

        if (t.Contains("e-verify", StringComparison.Ordinal) || t.Contains("everify", StringComparison.Ordinal))
            return true;

        if (t.Contains("recruiting fraud", StringComparison.Ordinal)
            || t.Contains("recruitment fraud", StringComparison.Ordinal)
            || t.Contains("beware of fraud", StringComparison.Ordinal)
            || t.Contains("phishing", StringComparison.Ordinal) && t.Contains("recruit", StringComparison.Ordinal))
        {
            return true;
        }

        // Pay-transparency legal disclaimer without an actual pay figure.
        if (!LooksLikePayLine(line)
            && (t.Contains("pay transparency", StringComparison.Ordinal)
                || t.Contains("equal pay for equal work", StringComparison.Ordinal)
                || t.Contains("salary disclosure", StringComparison.Ordinal)))
        {
            return true;
        }

        if (t.StartsWith("applicants must be currently authorized", StringComparison.Ordinal))
            return false; // keep work-auth — useful signal

        return false;
    }

    private static string CollapseBlankLines(string text) =>
        MultiBlank().Replace(text, "\n\n");

    [GeneratedRegex(@"^[A-Z][A-Za-z0-9 /&',\-]{2,47}$", RegexOptions.CultureInvariant)]
    private static partial Regex HeadingLike();

    [GeneratedRegex(@"\n{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex MultiBlank();

    [GeneratedRegex(@"#LI-[A-Za-z0-9_\-]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LiTag();

    [GeneratedRegex(@"^https?://\S+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlOnly();

    [GeneratedRegex(@"^About\s+[A-Z][\w .,&'\-]{1,60}$", RegexOptions.CultureInvariant)]
    private static partial Regex AboutCompanyOpen();
}
