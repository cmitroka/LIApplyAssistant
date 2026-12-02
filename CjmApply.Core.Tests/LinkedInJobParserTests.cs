using CjmApply.Core.Parsing;
using Xunit;

namespace CjmApply.Core.Tests;

public class LinkedInJobParserTests
{
    [Fact]
    public void HtmlParser_ExtractsIdFromJobCardComponentRef_AndDedupes()
    {
        var html = """
            <div componentkey="job-card-component-ref-111222333">
              <button aria-label="Dismiss Senior Designer job"></button>
              <span aria-hidden="true">Acme Corp</span>
              <span>Remote, United States</span>
            </div>
            <div componentkey="job-card-component-ref-111222333">
              <button aria-label="Dismiss Senior Designer job"></button>
              <span aria-hidden="true">Acme Corp</span>
            </div>
            <div componentkey="job-card-component-ref-444555666">
              <button aria-label="Dismiss Staff Engineer job"></button>
              <span aria-hidden="true">Beta LLC</span>
              <span>Austin, TX</span>
            </div>
            """;

        var jobs = LinkedInHtmlJobParser.Parse(html);

        Assert.Equal(2, jobs.Count);
        Assert.Equal("111222333", jobs[0].LinkedInJobId);
        Assert.Equal("Senior Designer", jobs[0].JobTitle);
        Assert.Equal("444555666", jobs[1].LinkedInJobId);
        Assert.Equal("Staff Engineer", jobs[1].JobTitle);
        Assert.All(jobs, j => Assert.Contains(j.LinkedInJobId, j.ApplyUrl!));
    }

    [Fact]
    public void HtmlParser_ExtractsIdFromCurrentJobId_WhenNoCardRef()
    {
        var html = """
            <div>
              <a href="/jobs/view/currentJobId=998877665">link</a>
              <button aria-label="Dismiss Platform Engineer job"></button>
              <span aria-hidden="true">Orbit Inc</span>
              <span>Hybrid · New York, NY</span>
            </div>
            """;

        var jobs = LinkedInHtmlJobParser.Parse(html);

        Assert.Single(jobs);
        Assert.Equal("998877665", jobs[0].LinkedInJobId);
        Assert.Equal("Platform Engineer", jobs[0].JobTitle);
    }

    [Fact]
    public void HtmlParser_SkipsCardsWithoutNumericId()
    {
        var html = """
            <div>
              <button aria-label="Dismiss Ghost Role job"></button>
              <span aria-hidden="true">No Id Co</span>
            </div>
            """;

        Assert.Empty(LinkedInHtmlJobParser.Parse(html));
    }

    [Fact]
    public void PasteParser_SkipsTextBlocksWithoutLinkedInJobId()
    {
        var paste = """
            Ghost Role
            No Id Co
            Remote
            """;

        Assert.Empty(LinkedInPasteParser.Parse(paste));
    }

    [Fact]
    public void PasteParser_ExtractsIdFromViewUrlInText()
    {
        var paste = """
            Backend Engineer
            Northstar
            Austin, TX
            https://www.linkedin.com/jobs/view/1234567890/
            """;

        var jobs = LinkedInPasteParser.Parse(paste);

        Assert.Single(jobs);
        Assert.Equal("1234567890", jobs[0].LinkedInJobId);
    }

    [Theory]
    [InlineData("componentkey=\"job-card-component-ref-42\"", "42")]
    [InlineData("currentJobId=99", "99")]
    [InlineData("https://www.linkedin.com/jobs/view/77/", "77")]
    [InlineData("no id here", null)]
    public void ExtractLinkedInJobId_SupportsKnownPatterns(string text, string? expected)
    {
        Assert.Equal(expected, LinkedInPasteParser.ExtractLinkedInJobId(text));
    }
}
