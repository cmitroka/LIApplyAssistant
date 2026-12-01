using System.Text.RegularExpressions;
using CjmApply.Core.Models;

namespace CjmApply.Core.Parsing;

public static partial class LocationHeuristics
{
    /// <summary>
    /// True when the location looks like Pennsylvania (state name or PA abbreviation).
    /// Explicit "Remote" locations are never treated as PA.
    /// </summary>
    public static bool LooksLikePennsylvania(string? location)
    {
        if (string.IsNullOrWhiteSpace(location))
            return false;

        var text = location.Trim();
        if (RemoteWord().IsMatch(text))
            return false;

        if (text.Contains("Pennsylvania", StringComparison.OrdinalIgnoreCase))
            return true;

        return PaAbbreviation().IsMatch(text);
    }

    /// <summary>
    /// If a majority of jobs with a location are not in PA, mark every job in the batch Remote.
    /// </summary>
    public static void ApplyRemoteBatchHeuristic(IReadOnlyList<JobRecord> jobs)
    {
        var located = jobs
            .Where(j => !string.IsNullOrWhiteSpace(j.Location))
            .ToList();

        if (located.Count == 0)
            return;

        var paCount = located.Count(j => LooksLikePennsylvania(j.Location));
        var remoteBatch = paCount * 2 <= located.Count;
        foreach (var job in jobs)
            job.Remote = remoteBatch;
    }

    [GeneratedRegex(@"\bRemote\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RemoteWord();

    // ", PA", " PA ", trailing " PA", "PA 19335", etc. — not "SPA" / "PARENT".
    [GeneratedRegex(@"(^|[\s,])PA($|[\s,]|\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PaAbbreviation();
}
