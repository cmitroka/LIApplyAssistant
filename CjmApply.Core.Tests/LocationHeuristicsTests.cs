using CjmApply.Core.Models;
using CjmApply.Core.Parsing;
using Xunit;

namespace CjmApply.Core.Tests;

public class LocationHeuristicsTests
{
    [Theory]
    [InlineData("Downingtown, PA", true)]
    [InlineData("Philadelphia, Pennsylvania", true)]
    [InlineData("PA 19335", true)]
    [InlineData("Austin, TX", false)]
    [InlineData("United States (Remote)", false)]
    [InlineData("Remote", false)]
    [InlineData("SPA Town, NY", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void LooksLikePennsylvania(string? location, bool expected)
    {
        Assert.Equal(expected, LocationHeuristics.LooksLikePennsylvania(location));
    }

    [Fact]
    public void ApplyRemoteBatchHeuristic_marks_all_when_majority_not_pa()
    {
        var jobs = new List<JobRecord>
        {
            new() { JobTitle = "A", Company = "1", Location = "Austin, TX" },
            new() { JobTitle = "B", Company = "2", Location = "Remote" },
            new() { JobTitle = "C", Company = "3", Location = "Downingtown, PA" },
            new() { JobTitle = "D", Company = "4", Location = null },
        };

        LocationHeuristics.ApplyRemoteBatchHeuristic(jobs);

        Assert.All(jobs, j => Assert.True(j.Remote));
    }

    [Fact]
    public void ApplyRemoteBatchHeuristic_leaves_false_when_majority_pa()
    {
        var jobs = new List<JobRecord>
        {
            new() { JobTitle = "A", Company = "1", Location = "Downingtown, PA" },
            new() { JobTitle = "B", Company = "2", Location = "Philadelphia, PA" },
            new() { JobTitle = "C", Company = "3", Location = "Austin, TX" },
        };

        LocationHeuristics.ApplyRemoteBatchHeuristic(jobs);

        Assert.All(jobs, j => Assert.False(j.Remote));
    }

    [Fact]
    public void ApplyRemoteBatchHeuristic_noop_when_no_locations()
    {
        var jobs = new List<JobRecord>
        {
            new() { JobTitle = "A", Company = "1", Location = null },
            new() { JobTitle = "B", Company = "2", Location = "  " },
        };

        LocationHeuristics.ApplyRemoteBatchHeuristic(jobs);

        Assert.All(jobs, j => Assert.False(j.Remote));
    }
}
