using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CjmApplyApi;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace CjmApplyApi.Tests;

public class JobApiTests : IAsyncLifetime
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"cjm-apply-tests-{Guid.NewGuid():N}.db");
    private WebApplicationFactory<Program>? _factory;
    private HttpClient? _client;

    public Task InitializeAsync()
    {
        Environment.SetEnvironmentVariable("CJM_APPLY_DB", _dbPath);
        Environment.SetEnvironmentVariable("CJM_APPLY_API_KEY", "test-key");

        _factory = new WebApplicationFactory<Program>();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Add("X-Api-Key", "test-key");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null)
            await _factory.DisposeAsync();

        Environment.SetEnvironmentVariable("CJM_APPLY_DB", null);
        Environment.SetEnvironmentVariable("CJM_APPLY_API_KEY", null);

        try
        {
            if (File.Exists(_dbPath))
                File.Delete(_dbPath);
        }
        catch
        {
            // ignore temp cleanup races with SQLite
        }
    }

    [Fact]
    public async Task Post_PartialUpdate_UpdatesOnlyProvidedFields()
    {
        await SeedJobAsync("1001", applied: false, rating: null, remote: false, applyCount: 0);

        var response = await Client.PostAsJsonAsync("/api/jobs/1001", new
        {
            rating = 8,
            remote = true,
            applyCount = 42,
            jobDescription = "Build things.\nShip often.",
            postedDateText = "4 hours ago",
            resumeUsed = "Chris_Mitroka_Resume.pdf",
            jobTitle = "Staff Engineer",
            location = "Remote — US",
            rawPasteJd = "applyCount=1\npostedDateText=4 hours ago\n---\n1 person clicked apply",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var job = await response.Content.ReadFromJsonAsync<JobDto>();
        Assert.NotNull(job);
        Assert.Equal("1001", job!.LinkedInJobId);
        Assert.Equal(8, job.Rating);
        Assert.Null(job.CmScore);
        Assert.True(job.Remote);
        Assert.Equal(42, job.ApplyCount);
        Assert.False(job.Applied);
        Assert.Equal("Build things.\nShip often.", job.JobDescription);
        Assert.False(string.IsNullOrWhiteSpace(job.JobDescriptionCapturedAt));
        Assert.Equal("4 hours ago", job.PostedDateText);
        Assert.Equal(DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"), job.PostedDate);
        Assert.Equal("Chris_Mitroka_Resume.pdf", job.ResumeUsed);
        Assert.Equal("Staff Engineer", job.JobTitle);
        Assert.Equal("Remote — US", job.Location);
        Assert.Equal("applyCount=1\npostedDateText=4 hours ago\n---\n1 person clicked apply", job.RawPasteJd);

        var setCmScore = await Client.PostAsJsonAsync("/api/jobs/1001", new { cmScore = 87 });
        Assert.Equal(HttpStatusCode.OK, setCmScore.StatusCode);
        var withScore = await setCmScore.Content.ReadFromJsonAsync<JobDto>();
        Assert.Equal(87, withScore!.CmScore);

        var badCmScore = await Client.PostAsJsonAsync("/api/jobs/1001", new { cmScore = 101 });
        Assert.Equal(HttpStatusCode.BadRequest, badCmScore.StatusCode);

        var clearRating = await Client.PostAsJsonAsync("/api/jobs/1001", new { rating = (int?)null });
        Assert.Equal(HttpStatusCode.OK, clearRating.StatusCode);
        var cleared = await clearRating.Content.ReadFromJsonAsync<JobDto>();
        Assert.NotNull(cleared);
        Assert.Null(cleared!.Rating);
        Assert.Equal(87, cleared.CmScore);
        Assert.True(cleared.Remote);
        Assert.Equal(42, cleared.ApplyCount);
        Assert.Equal("Build things.\nShip often.", cleared.JobDescription);
        Assert.Equal("Chris_Mitroka_Resume.pdf", cleared.ResumeUsed);

        var clearResume = await Client.PostAsJsonAsync("/api/jobs/1001", new { resumeUsed = (string?)null });
        Assert.Equal(HttpStatusCode.OK, clearResume.StatusCode);
        var clearedResume = await clearResume.Content.ReadFromJsonAsync<JobDto>();
        Assert.NotNull(clearedResume);
        Assert.Null(clearedResume!.ResumeUsed);
    }

    [Fact]
    public async Task Post_Returns404_WhenJobMissing()
    {
        var response = await Client.PostAsJsonAsync("/api/jobs/missing-id", new { applied = true });
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Get_IncludesJobDescription()
    {
        await SeedJobAsync("2002", applied: false, rating: 3, remote: true, applyCount: 1);
        await Client.PostAsJsonAsync("/api/jobs/2002", new { jobDescription = "Line one\nLine two" });

        var one = await Client.GetFromJsonAsync<JobDto>("/api/jobs/2002");
        Assert.Equal("Line one\nLine two", one!.JobDescription);

        var list = await Client.GetFromJsonAsync<JsonElement>("/api/jobs?take=50");
        var jobs = list.GetProperty("jobs").EnumerateArray().ToList();
        Assert.Contains(jobs, j =>
            j.GetProperty("linkedInJobId").GetString() == "2002"
            && j.GetProperty("jobDescription").GetString() == "Line one\nLine two");
    }

    [Fact]
    public async Task Import_DedupesOnLinkedInJobId_AndNeverClearsAppliedTrue()
    {
        var first = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new
                {
                    linkedInJobId = "3003",
                    jobTitle = "Engineer",
                    company = "Acme",
                    location = "Remote",
                    applied = true,
                    remote = false,
                    applyCount = 5,
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, firstBody.GetProperty("added").GetInt32());
        Assert.Equal(1, firstBody.GetProperty("importBatchId").GetInt32());

        var second = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new
                {
                    linkedInJobId = "3003",
                    jobTitle = "Senior Engineer",
                    company = "Acme",
                    location = "Remote",
                    applied = false,
                    remote = true,
                    applyCount = 12,
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, secondBody.GetProperty("added").GetInt32());
        Assert.Equal(1, secondBody.GetProperty("updated").GetInt32());
        Assert.Equal(2, secondBody.GetProperty("importBatchId").GetInt32());

        var job = await Client.GetFromJsonAsync<JobDto>("/api/jobs/3003");
        Assert.NotNull(job);
        Assert.True(job!.Applied);
        Assert.Equal("Senior Engineer", job.JobTitle);
        Assert.True(job.Remote);
        Assert.Equal(12, job.ApplyCount);
        Assert.Equal(2, job.ImportBatchId);
    }

    [Fact]
    public async Task Delete_RemovesSingleJob_AndBatchDeletesSharedImport()
    {
        var batchA = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new { linkedInJobId = "4001", jobTitle = "One", company = "Acme", applied = false },
                new { linkedInJobId = "4002", jobTitle = "Two", company = "Acme", applied = false },
            },
        });
        Assert.Equal(HttpStatusCode.OK, batchA.StatusCode);
        var batchABody = await batchA.Content.ReadFromJsonAsync<JsonElement>();
        var batchId = batchABody.GetProperty("importBatchId").GetInt32();

        var batchB = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new { linkedInJobId = "4003", jobTitle = "Three", company = "Acme", applied = false },
            },
        });
        Assert.Equal(HttpStatusCode.OK, batchB.StatusCode);

        var deleteOne = await Client.DeleteAsync("/api/jobs/4001");
        Assert.Equal(HttpStatusCode.OK, deleteOne.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/jobs/4001")).StatusCode);

        var deleteBatch = await Client.DeleteAsync($"/api/jobs/batch/{batchId}");
        Assert.Equal(HttpStatusCode.OK, deleteBatch.StatusCode);
        var deletedBody = await deleteBatch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, deletedBody.GetProperty("deleted").GetInt32());

        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync("/api/jobs/4002")).StatusCode);
        var survivor = await Client.GetFromJsonAsync<JobDto>("/api/jobs/4003");
        Assert.Equal("Three", survivor!.JobTitle);
    }

    [Fact]
    public async Task Get_SlimRatingQueue_FiltersAndOmitsFatFields()
    {
        await SeedJobAsync("5001", applied: false, rating: null, remote: true, applyCount: 0);
        await SeedJobAsync("5002", applied: false, rating: 8, remote: true, applyCount: 0);
        await SeedJobAsync("5003", applied: false, rating: null, remote: false, applyCount: 0);
        await Client.PostAsJsonAsync("/api/jobs/5003", new { ignored = true });

        await Client.PostAsJsonAsync("/api/jobs/5001", new
        {
            jobDescription = """
                Requirements
                - Ship APIs
                Compensation
                $150,000 - $170,000
                Benefits
                - Free lunch
                Equal Opportunity
                We are an Equal Opportunity Employer.
                """,
            rawPasteJd = "huge-header-debug-blob",
            applyCount = 42,
            postedDateText = "4 hours ago",
        });

        var list = await Client.GetFromJsonAsync<JsonElement>(
            "/api/jobs?unrated=true&hasDescription=true&fields=rating&take=50");
        var jobs = list.GetProperty("jobs").EnumerateArray().ToList();
        Assert.Contains(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5001");
        Assert.DoesNotContain(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5002");
        Assert.DoesNotContain(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5003");

        var one = jobs.Single(j => j.GetProperty("linkedInJobId").GetString() == "5001");
        Assert.False(one.TryGetProperty("rawPasteJd", out _));
        Assert.False(one.TryGetProperty("rawPaste", out _));
        Assert.True(one.TryGetProperty("rating", out var ratingProp));
        Assert.Equal(JsonValueKind.Null, ratingProp.ValueKind);
        Assert.Contains("Ship APIs", one.GetProperty("jobDescription").GetString());
        Assert.DoesNotContain("Free lunch", one.GetProperty("jobDescription").GetString());
        Assert.Equal(150000, one.GetProperty("compMin").GetInt32());
        Assert.Equal(170000, one.GetProperty("compMax").GetInt32());
        Assert.Equal(42, one.GetProperty("applyCount").GetInt32());
        Assert.False(one.GetProperty("isTopApplicant").GetBoolean());
        Assert.Equal(
            DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd"),
            one.GetProperty("postedDate").GetString());
        Assert.False(string.IsNullOrWhiteSpace(one.GetProperty("jobDescriptionCapturedAt").GetString()));

        var full = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5001");
        Assert.NotNull(full!.JobDescriptionRaw);
        Assert.Contains("Free lunch", full.JobDescriptionRaw);
        Assert.DoesNotContain("Free lunch", full.JobDescription);
    }

    [Fact]
    public async Task Get_IdsAndIncludeJd_FiltersAndOmitsDescriptions()
    {
        await SeedJobAsync("5101", applied: false, rating: 7, remote: true, applyCount: 3);
        await SeedJobAsync("5102", applied: false, rating: null, remote: true, applyCount: 1);
        await Client.PostAsJsonAsync("/api/jobs/5101", new
        {
            jobDescription = "Enough text to count as a description for tests.",
            resumeUsed = "Chris_Mitroka_Resume.pdf",
        });

        var emptyIds = await Client.GetFromJsonAsync<JsonElement>("/api/jobs?ids=");
        Assert.Equal(0, emptyIds.GetProperty("count").GetInt32());
        Assert.Empty(emptyIds.GetProperty("jobs").EnumerateArray());

        var byIds = await Client.GetFromJsonAsync<JsonElement>(
            "/api/jobs?fields=rating&ids=5101,999999&includeJd=false");
        Assert.Equal(1, byIds.GetProperty("count").GetInt32());
        var row = byIds.GetProperty("jobs").EnumerateArray().Single();
        Assert.Equal("5101", row.GetProperty("linkedInJobId").GetString());
        Assert.Equal(7, row.GetProperty("rating").GetInt32());
        Assert.Equal("Chris_Mitroka_Resume.pdf", row.GetProperty("resumeUsed").GetString());
        Assert.False(row.TryGetProperty("jobDescription", out _));
        Assert.False(row.TryGetProperty("jobDescriptionRaw", out _));

        var fullNoJd = await Client.GetFromJsonAsync<JsonElement>(
            "/api/jobs?ids=5101,5102&includeJd=false");
        Assert.Equal(2, fullNoJd.GetProperty("count").GetInt32());
        foreach (var job in fullNoJd.GetProperty("jobs").EnumerateArray())
        {
            Assert.False(job.TryGetProperty("jobDescription", out _));
            Assert.False(job.TryGetProperty("jobDescriptionRaw", out _));
        }
    }

    [Fact]
    public async Task Get_TriageView_ReturnsEmptyJdNonIgnored_RegardlessOfRating()
    {
        await SeedJobAsync("5201", applied: false, rating: null, remote: true, applyCount: 11);
        await SeedJobAsync("5202", applied: false, rating: 5, remote: true, applyCount: 2);
        await SeedJobAsync("5203", applied: false, rating: null, remote: true, applyCount: 9);
        await SeedJobAsync("5204", applied: false, rating: null, remote: true, applyCount: 4);
        await Client.PostAsJsonAsync("/api/jobs/5201", new
        {
            jobTitle = "Has Jd",
            jobDescription = "Enough text to count as a description for tests.",
        });
        await Client.PostAsJsonAsync("/api/jobs/5202", new { jobTitle = "Rated Empty Jd" });
        await Client.PostAsJsonAsync("/api/jobs/5203", new { ignored = true, jobTitle = "Ignored Empty Jd" });
        await Client.PostAsJsonAsync("/api/jobs/5204", new { jobTitle = "Triage Target" });

        var conflict = await Client.GetAsync("/api/jobs?view=triage&fields=rating");
        Assert.Equal(HttpStatusCode.BadRequest, conflict.StatusCode);

        var badView = await Client.GetAsync("/api/jobs?view=nope");
        Assert.Equal(HttpStatusCode.BadRequest, badView.StatusCode);

        var triage = await Client.GetFromJsonAsync<JsonElement>("/api/jobs?view=triage");
        var jobs = triage.GetProperty("jobs").EnumerateArray().ToList();
        Assert.DoesNotContain(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5201");
        Assert.Contains(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5202");
        Assert.DoesNotContain(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5203");
        Assert.Contains(jobs, j => j.GetProperty("linkedInJobId").GetString() == "5204");

        var ratedEmpty = jobs.Single(j => j.GetProperty("linkedInJobId").GetString() == "5202");
        Assert.Equal("Rated Empty Jd", ratedEmpty.GetProperty("jobTitle").GetString());
        Assert.Equal(2, ratedEmpty.GetProperty("applyCount").GetInt32());
        Assert.False(ratedEmpty.TryGetProperty("jobDescription", out _));
        Assert.False(ratedEmpty.TryGetProperty("company", out _));
        Assert.Equal(3, ratedEmpty.EnumerateObject().Count());

        var one = jobs.Single(j => j.GetProperty("linkedInJobId").GetString() == "5204");
        Assert.Equal("Triage Target", one.GetProperty("jobTitle").GetString());
        Assert.Equal(4, one.GetProperty("applyCount").GetInt32());
    }

    [Fact]
    public async Task Import_DoesNotUnignore_OrClearAppliedRatingResume()
    {
        await SeedJobAsync("5401", applied: true, rating: 8, remote: true, applyCount: 3);
        await Client.PostAsJsonAsync("/api/jobs/5401", new
        {
            ignored = true,
            ignoredReason = "title triage",
            ignoredBy = "agent",
            resumeUsed = "Chris_Mitroka_Resume.pdf",
        });

        var import = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new
                {
                    linkedInJobId = "5401",
                    jobTitle = "Reimported Title",
                    company = "Reimported Co",
                    location = "Austin, TX",
                    applied = false,
                    ignored = false,
                    rating = (int?)null,
                    applyCount = 17,
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, import.StatusCode);

        var job = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5401");
        Assert.Equal("Reimported Title", job!.JobTitle);
        Assert.Equal("Reimported Co", job.Company);
        Assert.Equal(17, job.ApplyCount);
        Assert.True(job.Ignored);
        Assert.Equal("title triage", job.IgnoredReason);
        Assert.Equal("agent", job.IgnoredBy);
        Assert.True(job.Applied);
        Assert.Equal(8, job.Rating);
        Assert.Equal("Chris_Mitroka_Resume.pdf", job.ResumeUsed);
    }

    [Fact]
    public async Task BulkIgnore_ThenReimport_ExcludesFromTriage()
    {
        await SeedJobAsync("5501", applied: false, rating: null, remote: true, applyCount: 6);
        await Client.PostAsJsonAsync("/api/jobs/5501", new { jobTitle = "Will Ignore" });

        var before = await Client.GetFromJsonAsync<JsonElement>("/api/jobs?view=triage");
        Assert.Contains(
            before.GetProperty("jobs").EnumerateArray(),
            j => j.GetProperty("linkedInJobId").GetString() == "5501");

        var ignore = await Client.PostAsJsonAsync("/api/jobs/ignore", new
        {
            ids = new[] { "5501" },
            reason = "title triage",
            ignoredBy = "agent",
        });
        Assert.Equal(HttpStatusCode.OK, ignore.StatusCode);

        var reimport = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new
                {
                    linkedInJobId = "5501",
                    jobTitle = "Still Ignored After Import",
                    company = "Seed Co",
                    applyCount = 99,
                },
            },
        });
        Assert.Equal(HttpStatusCode.OK, reimport.StatusCode);

        var persisted = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5501");
        Assert.True(persisted!.Ignored);
        Assert.Equal("Still Ignored After Import", persisted.JobTitle);
        Assert.Equal(99, persisted.ApplyCount);

        var after = await Client.GetFromJsonAsync<JsonElement>("/api/jobs?view=triage");
        Assert.DoesNotContain(
            after.GetProperty("jobs").EnumerateArray(),
            j => j.GetProperty("linkedInJobId").GetString() == "5501");
    }

    [Fact]
    public async Task Post_BulkIgnore_ClassifiesIds_AndPersistsReason()
    {
        await SeedJobAsync("5301", applied: false, rating: null, remote: true, applyCount: 0);
        await SeedJobAsync("5302", applied: true, rating: null, remote: true, applyCount: 0);
        await SeedJobAsync("5303", applied: false, rating: null, remote: true, applyCount: 0);
        await Client.PostAsJsonAsync("/api/jobs/5303", new { ignored = true });

        var badBy = await Client.PostAsJsonAsync("/api/jobs/ignore", new
        {
            ids = new[] { "5301" },
            ignoredBy = "bot",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badBy.StatusCode);

        var response = await Client.PostAsJsonAsync("/api/jobs/ignore", new
        {
            ids = new[] { "5301", "5302", "5303", "5309" },
            reason = "title triage: too many applicants",
            ignoredBy = "agent",
        });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("ignored").GetInt32());
        Assert.Equal(2, body.GetProperty("skipped").GetInt32());
        Assert.Equal(1, body.GetProperty("notFound").GetInt32());

        var ignored = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5301");
        Assert.True(ignored!.Ignored);
        Assert.Equal("title triage: too many applicants", ignored.IgnoredReason);
        Assert.Equal("agent", ignored.IgnoredBy);

        var applied = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5302");
        Assert.True(applied!.Applied);
        Assert.False(applied.Ignored);

        var already = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5303");
        Assert.True(already!.Ignored);

        var second = await Client.PostAsJsonAsync("/api/jobs/ignore", new
        {
            ids = new[] { "5301", "5302", "5303", "5309" },
            reason = "should not overwrite",
            ignoredBy = "user",
        });
        var secondBody = await second.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(0, secondBody.GetProperty("ignored").GetInt32());
        Assert.Equal(3, secondBody.GetProperty("skipped").GetInt32());
        Assert.Equal(1, secondBody.GetProperty("notFound").GetInt32());

        ignored = await Client.GetFromJsonAsync<JobDto>("/api/jobs/5301");
        Assert.Equal("title triage: too many applicants", ignored!.IgnoredReason);
        Assert.Equal("agent", ignored.IgnoredBy);
    }

    [Fact]
    public async Task Retrim_ReturnsLengthStats_AndPreservesPay()
    {
        await SeedJobAsync("7001", applied: false, rating: null, remote: true, applyCount: 0);
        await Client.PostAsJsonAsync("/api/jobs/7001", new
        {
            jobDescription = """
                Requirements
                - Ship APIs
                The anticipated base pay range for this position is :: $149,000 USD - $175,000 USD
                Benefits
                - Free lunch
                - 401(k)
                Equal Opportunity
                We are an Equal Opportunity Employer.
                """,
        });

        var response = await Client.PostAsync("/api/jobs/retrim", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("scanned").GetInt32() >= 1);
        Assert.True(body.GetProperty("avgLengthBefore").GetDouble() > 0);
        Assert.True(body.GetProperty("avgLengthAfter").GetDouble() > 0);
        Assert.True(body.GetProperty("avgLengthAfter").GetDouble() <= body.GetProperty("avgLengthBefore").GetDouble());

        var job = await Client.GetFromJsonAsync<JobDto>("/api/jobs/7001");
        Assert.Contains("$149,000", job!.JobDescription);
        Assert.DoesNotContain("Free lunch", job.JobDescription);
        Assert.Contains("Free lunch", job.JobDescriptionRaw);
        Assert.Equal(149000, job.CompMin);
        Assert.Equal(175000, job.CompMax);
    }

    [Fact]
    public async Task IgnoreWithoutDescription_MarksOnlyEmptyJdRows()
    {
        await SeedJobAsync("6001", applied: false, rating: null, remote: true, applyCount: 0);
        await SeedJobAsync("6002", applied: false, rating: null, remote: true, applyCount: 0);
        await Client.PostAsJsonAsync("/api/jobs/6002", new { jobDescription = "Enough text to count as a description for tests." });

        var response = await Client.PostAsync("/api/jobs/ignore-without-description", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("ignored").GetInt32() >= 1);

        var empty = await Client.GetFromJsonAsync<JobDto>("/api/jobs/6001");
        var withDesc = await Client.GetFromJsonAsync<JobDto>("/api/jobs/6002");
        Assert.True(empty!.Ignored);
        Assert.False(withDesc!.Ignored);
    }

    private HttpClient Client => _client ?? throw new InvalidOperationException("Client not initialized");

    private async Task SeedJobAsync(string id, bool applied, int? rating, bool remote, int applyCount)
    {
        var response = await Client.PostAsJsonAsync("/api/jobs/import", new
        {
            jobs = new[]
            {
                new
                {
                    linkedInJobId = id,
                    jobTitle = "Seed Role",
                    company = "Seed Co",
                    location = "Remote",
                    applied,
                    rating,
                    remote,
                    applyCount,
                },
            },
        });
        response.EnsureSuccessStatusCode();
    }
}

public class JobStoreUpsertTests
{
    [Fact]
    public async Task UpsertMany_ProtectsAppliedTrue_AndDedupes()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"cjm-apply-store-{Guid.NewGuid():N}.db");
        try
        {
            JobStore.EnsureSchema(dbPath);

            var insert = await JobStore.UpsertManyAsync(dbPath,
            [
                new JobDto
                {
                    LinkedInJobId = "55",
                    JobTitle = "Designer",
                    Company = "Northstar",
                    Applied = true,
                    ApplyCount = 3,
                },
            ]);

            var update = await JobStore.UpsertManyAsync(dbPath,
            [
                new JobDto
                {
                    LinkedInJobId = "55",
                    JobTitle = "Lead Designer",
                    Company = "Northstar",
                    Applied = false,
                    ApplyCount = 9,
                    Remote = true,
                },
            ]);

            using var insertDoc = JsonDocument.Parse(JsonSerializer.Serialize(insert));
            using var updateDoc = JsonDocument.Parse(JsonSerializer.Serialize(update));
            Assert.Equal(1, insertDoc.RootElement.GetProperty("added").GetInt32());
            Assert.Equal(1, insertDoc.RootElement.GetProperty("importBatchId").GetInt32());
            Assert.Equal(1, updateDoc.RootElement.GetProperty("updated").GetInt32());
            Assert.Equal(2, updateDoc.RootElement.GetProperty("importBatchId").GetInt32());

            var job = await JobStore.GetAsync(dbPath, "55");
            Assert.NotNull(job);
            Assert.True(job!.Applied);
            Assert.Equal("Lead Designer", job.JobTitle);
            Assert.True(job.Remote);
            Assert.Equal(9, job.ApplyCount);
            Assert.Equal(2, job.ImportBatchId);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task UpsertMany_NeverClearsIgnoredOrUserState()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"cjm-apply-store-{Guid.NewGuid():N}.db");
        try
        {
            JobStore.EnsureSchema(dbPath);

            await JobStore.UpsertManyAsync(dbPath,
            [
                new JobDto
                {
                    LinkedInJobId = "77",
                    JobTitle = "Engineer",
                    Company = "Acme",
                    Applied = true,
                    Ignored = true,
                    IgnoredReason = "title triage",
                    IgnoredBy = "agent",
                    Rating = 7,
                    ResumeUsed = "resume.pdf",
                    ApplyCount = 2,
                },
            ]);

            await JobStore.UpsertManyAsync(dbPath,
            [
                new JobDto
                {
                    LinkedInJobId = "77",
                    JobTitle = "Senior Engineer",
                    Company = "Acme",
                    Applied = false,
                    Ignored = false,
                    Rating = null,
                    ResumeUsed = null,
                    ApplyCount = 40,
                },
            ]);

            var job = await JobStore.GetAsync(dbPath, "77");
            Assert.NotNull(job);
            Assert.Equal("Senior Engineer", job!.JobTitle);
            Assert.Equal(40, job.ApplyCount);
            Assert.True(job.Ignored);
            Assert.Equal("title triage", job.IgnoredReason);
            Assert.Equal("agent", job.IgnoredBy);
            Assert.True(job.Applied);
            Assert.Equal(7, job.Rating);
            Assert.Equal("resume.pdf", job.ResumeUsed);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task Update_ReturnsNull_WhenMissing()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"cjm-apply-store-{Guid.NewGuid():N}.db");
        try
        {
            JobStore.EnsureSchema(dbPath);
            var updated = await JobStore.UpdateAsync(
                dbPath,
                "nope",
                applied: true,
                ignored: null,
                remote: null,
                applyCount: null,
                hasRating: false,
                rating: null,
                hasCmScore: false,
                cmScore: null,
                hasJobDescription: false,
                jobDescription: null);
            Assert.Null(updated);
        }
        finally
        {
            try { File.Delete(dbPath); } catch { /* ignore */ }
        }
    }
}
