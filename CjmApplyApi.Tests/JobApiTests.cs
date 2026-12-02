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

        var clearRating = await Client.PostAsJsonAsync("/api/jobs/1001", new { rating = (int?)null });
        Assert.Equal(HttpStatusCode.OK, clearRating.StatusCode);
        var cleared = await clearRating.Content.ReadFromJsonAsync<JobDto>();
        Assert.NotNull(cleared);
        Assert.Null(cleared!.Rating);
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
