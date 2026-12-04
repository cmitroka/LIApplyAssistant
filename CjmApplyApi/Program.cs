using System.Text.Json;
using CjmApply.Core.Parsing;
using CjmApplyApi;
using Microsoft.Data.Sqlite;

var builder = WebApplication.CreateBuilder(args);

var dbPath = Environment.GetEnvironmentVariable("CJM_APPLY_DB")
    ?? builder.Configuration["Sqlite:Path"]
    ?? Path.Combine(AppContext.BaseDirectory, "cjm-apply.db");

var apiKey = Environment.GetEnvironmentVariable("CJM_APPLY_API_KEY")
    ?? builder.Configuration["ApiKey"]
    ?? "";

builder.Services.AddSingleton(new SqliteOptions(dbPath, apiKey));

// Browser callers (SPA) only — allow listed origins. Empty list = no CORS
// (non-browser clients with an API key are unaffected).
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>()
    ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy.AllowAnyHeader().AllowAnyMethod();
        if (corsOrigins.Length > 0)
            policy.WithOrigins(corsOrigins);
        else
            policy.SetIsOriginAllowed(_ => false);
    });
});

var app = builder.Build();

JobStore.EnsureSchema(dbPath);

if (corsOrigins.Length > 0)
    app.UseCors();

var wwwroot = Path.Combine(app.Environment.ContentRootPath, "wwwroot");
if (Directory.Exists(wwwroot))
{
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

var api = app.MapGroup("/api");

api.MapGet("/health", (SqliteOptions options) => Results.Ok(new
{
    status = "ok",
    dbPath = options.DbPath,
    dbExists = File.Exists(options.DbPath),
}));

api.MapPost("/parse", (ParseRequest request, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    var text = request.Text ?? "";
    var source = LinkedInHtmlJobParser.LooksLikeHtml(text) ? "html" : "text";
    var jobs = LinkedInPasteParser.Parse(text);
    LocationHeuristics.ApplyRemoteBatchHeuristic(jobs);
    var dto = jobs.Select(JobStore.FromRecord).ToList();
    return Results.Ok(new { jobs = dto, count = dto.Count, source });
});

api.MapPost("/jobs/import", async (ImportRequest request, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (request.Jobs is null || request.Jobs.Count == 0)
        return Results.BadRequest(new { error = "jobs is required" });

    var result = await JobStore.UpsertManyAsync(options.DbPath, request.Jobs);
    return Results.Ok(result);
});

api.MapGet("/jobs", async (
    SqliteOptions options,
    HttpRequest http,
    int? take,
    bool? unrated,
    bool? hasDescription,
    string? fields,
    string? view,
    string? ids,
    bool? includeJd) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    var slimRating = string.Equals(fields, "rating", StringComparison.OrdinalIgnoreCase);
    var triage = string.Equals(view, "triage", StringComparison.OrdinalIgnoreCase);

    if (!string.IsNullOrWhiteSpace(view) && !triage)
        return Results.BadRequest(new { error = "view must be triage or omitted" });
    if (triage && slimRating)
        return Results.BadRequest(new { error = "view=triage cannot be combined with fields=rating" });

    var idsSpecified = ids is not null;
    List<string>? idList = null;
    if (idsSpecified)
    {
        idList = ids!
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    var includeJdValue = includeJd != false;
    var query = new JobListQuery
    {
        Take = Math.Clamp(take ?? (triage ? 2000 : 500), 1, 2000),
        // Triage is empty-JD + non-ignored (not an unrated queue).
        UnratedOnly = !triage && unrated == true,
        HasDescriptionOnly = hasDescription == true,
        MissingDescriptionOnly = triage,
        // Rating queue and triage never include ignored jobs.
        ExcludeIgnored = triage || slimRating || unrated == true,
        SlimRatingFields = slimRating,
        TriageFields = triage,
        IdsSpecified = idsSpecified,
        Ids = idList,
    };
    var jobs = await JobStore.ListAsync(options.DbPath, query);

    if (triage)
    {
        var triageJobs = jobs.Select(j => new
        {
            linkedInJobId = j.LinkedInJobId,
            jobTitle = j.JobTitle,
            applyCount = j.ApplyCount,
        });
        return Results.Ok(new { jobs = triageJobs, count = jobs.Count });
    }

    if (slimRating)
    {
        if (includeJdValue)
        {
            var slim = jobs.Select(j => new
            {
                linkedInJobId = j.LinkedInJobId,
                jobTitle = j.JobTitle,
                company = j.Company,
                location = j.Location,
                jobDescription = j.JobDescription,
                jobDescriptionCapturedAt = j.JobDescriptionCapturedAt,
                postedDate = j.PostedDate,
                isTopApplicant = j.IsTopApplicant,
                applyCount = j.ApplyCount,
                compMin = j.CompMin,
                compMax = j.CompMax,
                remote = j.Remote,
                resumeUsed = j.ResumeUsed,
                rating = j.Rating,
            });
            return Results.Ok(new { jobs = slim, count = jobs.Count });
        }

        var slimNoJd = jobs.Select(j => new
        {
            linkedInJobId = j.LinkedInJobId,
            jobTitle = j.JobTitle,
            company = j.Company,
            location = j.Location,
            jobDescriptionCapturedAt = j.JobDescriptionCapturedAt,
            postedDate = j.PostedDate,
            isTopApplicant = j.IsTopApplicant,
            applyCount = j.ApplyCount,
            compMin = j.CompMin,
            compMax = j.CompMax,
            remote = j.Remote,
            resumeUsed = j.ResumeUsed,
            rating = j.Rating,
        });
        return Results.Ok(new { jobs = slimNoJd, count = jobs.Count });
    }

    if (!includeJdValue)
    {
        foreach (var j in jobs)
        {
            j.JobDescription = null;
            j.JobDescriptionRaw = null;
        }

        return Results.Json(
            new { jobs, count = jobs.Count },
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            });
    }

    return Results.Ok(new { jobs, count = jobs.Count });
});

api.MapPost("/jobs/ignore-without-description", async (SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    var ignored = await JobStore.IgnoreWithoutDescriptionAsync(options.DbPath);
    return Results.Ok(new { ignored });
});

api.MapPost("/jobs/ignore", async (BulkIgnoreRequest? request, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (request?.Ids is null)
        return Results.BadRequest(new { error = "ids array is required" });

    string? ignoredBy = null;
    if (!string.IsNullOrWhiteSpace(request.IgnoredBy))
    {
        var by = request.IgnoredBy.Trim();
        if (!by.Equals("agent", StringComparison.OrdinalIgnoreCase)
            && !by.Equals("user", StringComparison.OrdinalIgnoreCase))
        {
            return Results.BadRequest(new { error = "ignoredBy must be 'agent' or 'user'" });
        }
        ignoredBy = by.ToLowerInvariant();
    }

    var result = await JobStore.IgnoreManyAsync(
        options.DbPath,
        request.Ids,
        request.Reason,
        ignoredBy);
    return Results.Ok(result);
});

api.MapPost("/jobs/backfill-descriptions", async (SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    var result = await JobStore.BackfillDescriptionsAsync(options.DbPath);
    return Results.Ok(result);
});

api.MapPost("/jobs/retrim", async (SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    var result = await JobStore.RetrimDescriptionsAsync(options.DbPath);
    return Results.Ok(result);
});

api.MapGet("/jobs/{linkedInJobId}", async (string linkedInJobId, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (string.IsNullOrWhiteSpace(linkedInJobId))
        return Results.BadRequest(new { error = "linkedInJobId is required" });

    var job = await JobStore.GetAsync(options.DbPath, linkedInJobId);
    return job is null
        ? Results.NotFound(new { error = "job not found" })
        : Results.Ok(job);
});

api.MapDelete("/jobs/batch/{importBatchId:int}", async (int importBatchId, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (importBatchId < 1)
        return Results.BadRequest(new { error = "importBatchId must be >= 1" });

    var deleted = await JobStore.DeleteByImportBatchAsync(options.DbPath, importBatchId);
    return Results.Ok(new { deleted, importBatchId });
});

api.MapDelete("/jobs/{linkedInJobId}", async (string linkedInJobId, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (string.IsNullOrWhiteSpace(linkedInJobId))
        return Results.BadRequest(new { error = "linkedInJobId is required" });

    var deleted = await JobStore.DeleteAsync(options.DbPath, linkedInJobId);
    return deleted
        ? Results.Ok(new { deleted = true, linkedInJobId })
        : Results.NotFound(new { error = "job not found" });
});

api.MapPost("/jobs/{linkedInJobId}", async (string linkedInJobId, JobUpdateRequest request, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (string.IsNullOrWhiteSpace(linkedInJobId))
        return Results.BadRequest(new { error = "linkedInJobId is required" });

    int? rating = null;
    var hasRating = request.Rating.ValueKind is not JsonValueKind.Undefined;
    if (hasRating)
    {
        if (request.Rating.ValueKind == JsonValueKind.Null)
            rating = null;
        else if (request.Rating.ValueKind == JsonValueKind.Number && request.Rating.TryGetInt32(out var ratingValue))
            rating = ratingValue;
        else
            return Results.BadRequest(new { error = "rating must be 1-10 or null" });

        if (rating is not null && (rating < 1 || rating > 10))
            return Results.BadRequest(new { error = "rating must be 1-10 or null" });
    }

    int? cmScore = null;
    var hasCmScore = request.CmScore.ValueKind is not JsonValueKind.Undefined;
    if (hasCmScore)
    {
        if (request.CmScore.ValueKind == JsonValueKind.Null)
            cmScore = null;
        else if (request.CmScore.ValueKind == JsonValueKind.Number && request.CmScore.TryGetInt32(out var cmScoreValue))
            cmScore = cmScoreValue;
        else
            return Results.BadRequest(new { error = "cmScore must be 1-100 or null" });

        if (cmScore is not null && (cmScore < 1 || cmScore > 100))
            return Results.BadRequest(new { error = "cmScore must be 1-100 or null" });
    }

    if (request.ApplyCount is < 0)
        return Results.BadRequest(new { error = "applyCount must be >= 0" });

    var hasJobDescription = request.JobDescription.ValueKind is not JsonValueKind.Undefined;
    string? jobDescription = null;
    if (hasJobDescription)
    {
        if (request.JobDescription.ValueKind == JsonValueKind.Null)
            jobDescription = null;
        else if (request.JobDescription.ValueKind == JsonValueKind.String)
            jobDescription = request.JobDescription.GetString();
        else
            return Results.BadRequest(new { error = "jobDescription must be a string or null" });
    }

    var hasPostedDateText = request.PostedDateText.ValueKind is not JsonValueKind.Undefined;
    string? postedDateText = null;
    if (hasPostedDateText)
    {
        if (request.PostedDateText.ValueKind == JsonValueKind.Null)
            postedDateText = null;
        else if (request.PostedDateText.ValueKind == JsonValueKind.String)
            postedDateText = request.PostedDateText.GetString();
        else
            return Results.BadRequest(new { error = "postedDateText must be a string or null" });
    }

    var hasResumeUsed = request.ResumeUsed.ValueKind is not JsonValueKind.Undefined;
    string? resumeUsed = null;
    if (hasResumeUsed)
    {
        if (request.ResumeUsed.ValueKind == JsonValueKind.Null)
            resumeUsed = null;
        else if (request.ResumeUsed.ValueKind == JsonValueKind.String)
            resumeUsed = request.ResumeUsed.GetString();
        else
            return Results.BadRequest(new { error = "resumeUsed must be a string or null" });
    }

    var hasJobTitle = request.JobTitle.ValueKind is not JsonValueKind.Undefined;
    string? jobTitle = null;
    if (hasJobTitle)
    {
        if (request.JobTitle.ValueKind == JsonValueKind.Null)
            jobTitle = null;
        else if (request.JobTitle.ValueKind == JsonValueKind.String)
            jobTitle = request.JobTitle.GetString();
        else
            return Results.BadRequest(new { error = "jobTitle must be a string or null" });
    }

    var hasCompany = request.Company.ValueKind is not JsonValueKind.Undefined;
    string? company = null;
    if (hasCompany)
    {
        if (request.Company.ValueKind == JsonValueKind.Null)
            company = null;
        else if (request.Company.ValueKind == JsonValueKind.String)
            company = request.Company.GetString();
        else
            return Results.BadRequest(new { error = "company must be a string or null" });
    }

    var hasLocation = request.Location.ValueKind is not JsonValueKind.Undefined;
    string? location = null;
    if (hasLocation)
    {
        if (request.Location.ValueKind == JsonValueKind.Null)
            location = null;
        else if (request.Location.ValueKind == JsonValueKind.String)
            location = request.Location.GetString();
        else
            return Results.BadRequest(new { error = "location must be a string or null" });
    }

    var hasCompensationText = request.CompensationText.ValueKind is not JsonValueKind.Undefined;
    string? compensationText = null;
    if (hasCompensationText)
    {
        if (request.CompensationText.ValueKind == JsonValueKind.Null)
            compensationText = null;
        else if (request.CompensationText.ValueKind == JsonValueKind.String)
            compensationText = request.CompensationText.GetString();
        else
            return Results.BadRequest(new { error = "compensationText must be a string or null" });
    }

    var hasRawPaste = request.RawPaste.ValueKind is not JsonValueKind.Undefined;
    string? rawPaste = null;
    if (hasRawPaste)
    {
        if (request.RawPaste.ValueKind == JsonValueKind.Null)
            rawPaste = null;
        else if (request.RawPaste.ValueKind == JsonValueKind.String)
            rawPaste = request.RawPaste.GetString();
        else
            return Results.BadRequest(new { error = "rawPaste must be a string or null" });
    }

    var hasRawPasteJd = request.RawPasteJd.ValueKind is not JsonValueKind.Undefined;
    string? rawPasteJd = null;
    if (hasRawPasteJd)
    {
        if (request.RawPasteJd.ValueKind == JsonValueKind.Null)
            rawPasteJd = null;
        else if (request.RawPasteJd.ValueKind == JsonValueKind.String)
            rawPasteJd = request.RawPasteJd.GetString();
        else
            return Results.BadRequest(new { error = "rawPasteJd must be a string or null" });
    }

    string? ignoredReason = null;
    if (request.IgnoredReason.ValueKind is not JsonValueKind.Undefined)
    {
        if (request.IgnoredReason.ValueKind == JsonValueKind.Null)
            ignoredReason = null;
        else if (request.IgnoredReason.ValueKind == JsonValueKind.String)
            ignoredReason = string.IsNullOrWhiteSpace(request.IgnoredReason.GetString())
                ? null
                : request.IgnoredReason.GetString()!.Trim();
        else
            return Results.BadRequest(new { error = "ignoredReason must be a string or null" });
    }

    string? ignoredBy = null;
    if (request.IgnoredBy.ValueKind is not JsonValueKind.Undefined)
    {
        if (request.IgnoredBy.ValueKind == JsonValueKind.Null)
            ignoredBy = null;
        else if (request.IgnoredBy.ValueKind == JsonValueKind.String)
        {
            var by = request.IgnoredBy.GetString()?.Trim();
            if (!string.IsNullOrWhiteSpace(by)
                && !by.Equals("agent", StringComparison.OrdinalIgnoreCase)
                && !by.Equals("user", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "ignoredBy must be 'agent' or 'user'" });
            }
            ignoredBy = string.IsNullOrWhiteSpace(by) ? null : by.ToLowerInvariant();
        }
        else
            return Results.BadRequest(new { error = "ignoredBy must be a string or null" });
    }

    if (request.Applied is null &&
        request.Ignored is null &&
        request.Remote is null &&
        request.ApplyCount is null &&
        !hasRating &&
        !hasCmScore &&
        !hasJobDescription &&
        !hasPostedDateText &&
        !hasResumeUsed &&
        !hasJobTitle &&
        !hasCompany &&
        !hasLocation &&
        !hasCompensationText &&
        !hasRawPaste &&
        !hasRawPasteJd)
    {
        return Results.BadRequest(new
        {
            error = "at least one of applied, ignored, remote, rating, cmScore, applyCount, jobDescription, postedDateText, resumeUsed, jobTitle, company, location, compensationText, rawPaste, rawPasteJd is required"
        });
    }

    var updated = await JobStore.UpdateAsync(
        options.DbPath,
        linkedInJobId,
        request.Applied,
        request.Ignored,
        request.Remote,
        request.ApplyCount,
        hasRating,
        rating,
        hasCmScore,
        cmScore,
        hasJobDescription,
        jobDescription,
        hasPostedDateText,
        postedDateText,
        hasResumeUsed,
        resumeUsed,
        hasJobTitle,
        jobTitle,
        hasCompany,
        company,
        hasLocation,
        location,
        hasCompensationText,
        compensationText,
        hasRawPaste,
        rawPaste,
        hasRawPasteJd,
        rawPasteJd,
        ignoredReason,
        ignoredBy);

    return updated is null
        ? Results.NotFound(new { error = "job not found" })
        : Results.Ok(updated);
});

api.MapPost("/sql", async (SqlRequest request, SqliteOptions options, HttpRequest http) =>
{
    if (!IsAuthorized(http, options.ApiKey))
        return Results.Unauthorized();

    if (string.IsNullOrWhiteSpace(request.Sql))
        return Results.BadRequest(new { error = "sql is required" });

    try
    {
        var result = await ExecuteSqlAsync(options.DbPath, request.Sql, request.Parameters);
        return Results.Ok(result);
    }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ex.Message });
    }
});

if (Directory.Exists(wwwroot))
    app.MapFallbackToFile("index.html");

app.Run();

static bool IsAuthorized(HttpRequest request, string configuredKey)
{
    if (string.IsNullOrWhiteSpace(configuredKey))
        return true;

    if (!request.Headers.TryGetValue("X-Api-Key", out var provided))
        return false;

    return string.Equals(provided.ToString(), configuredKey, StringComparison.Ordinal);
}

static async Task<object> ExecuteSqlAsync(
    string dbPath,
    string sql,
    Dictionary<string, JsonElement>? parameters)
{
    await using var connection = new SqliteConnection($"Data Source={dbPath}");
    await connection.OpenAsync();

    await using (var pragma = connection.CreateCommand())
    {
        pragma.CommandText = "PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync();
    }

    var batches = SplitStatements(sql);
    object? last = null;

    foreach (var statement in batches)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = statement;
        BindParameters(command, parameters);

        if (IsQuery(statement))
        {
            await using var reader = await command.ExecuteReaderAsync();
            last = await ReadResultAsync(reader);
        }
        else
        {
            var affected = await command.ExecuteNonQueryAsync();
            last = new { rowsAffected = affected };
        }
    }

    return last ?? new { rowsAffected = 0 };
}

static void BindParameters(SqliteCommand command, Dictionary<string, JsonElement>? parameters)
{
    if (parameters is null || parameters.Count == 0)
        return;

    foreach (var (name, value) in parameters)
    {
        var paramName = name.StartsWith('@') ? name : "@" + name;
        command.Parameters.AddWithValue(paramName, ToClr(value));
    }
}

static object ToClr(JsonElement value) => value.ValueKind switch
{
    JsonValueKind.Null => DBNull.Value,
    JsonValueKind.String => value.GetString() ?? "",
    JsonValueKind.True => 1,
    JsonValueKind.False => 0,
    JsonValueKind.Number when value.TryGetInt64(out var l) => l,
    JsonValueKind.Number when value.TryGetDouble(out var d) => d,
    _ => value.ToString(),
};

static async Task<object> ReadResultAsync(SqliteDataReader reader)
{
    var columns = Enumerable.Range(0, reader.FieldCount)
        .Select(reader.GetName)
        .ToArray();

    var rows = new List<Dictionary<string, object?>>();
    while (await reader.ReadAsync())
    {
        var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < reader.FieldCount; i++)
            row[columns[i]] = reader.IsDBNull(i) ? null : reader.GetValue(i);
        rows.Add(row);
    }

    return new { columns, rows, rowCount = rows.Count };
}

static bool IsQuery(string sql)
{
    var trimmed = sql.TrimStart();
    return StartsWithKeyword(trimmed, "SELECT")
        || StartsWithKeyword(trimmed, "WITH")
        || StartsWithKeyword(trimmed, "PRAGMA")
        || StartsWithKeyword(trimmed, "EXPLAIN");
}

static bool StartsWithKeyword(string sql, string keyword) =>
    sql.StartsWith(keyword, StringComparison.OrdinalIgnoreCase)
    && (sql.Length == keyword.Length || !char.IsLetterOrDigit(sql[keyword.Length]));

static List<string> SplitStatements(string sql)
{
    var list = new List<string>();
    var current = new System.Text.StringBuilder();
    var inSingle = false;
    var inDouble = false;

    for (var i = 0; i < sql.Length; i++)
    {
        var c = sql[i];
        if (c == '\'' && !inDouble)
            inSingle = !inSingle;
        else if (c == '"' && !inSingle)
            inDouble = !inDouble;

        if (c == ';' && !inSingle && !inDouble)
        {
            var piece = current.ToString().Trim();
            if (piece.Length > 0)
                list.Add(piece);
            current.Clear();
            continue;
        }

        current.Append(c);
    }

    var last = current.ToString().Trim();
    if (last.Length > 0)
        list.Add(last);

    return list.Count > 0 ? list : [sql.Trim()];
}

internal sealed record SqliteOptions(string DbPath, string ApiKey);

internal sealed class SqlRequest
{
    public string Sql { get; set; } = "";
    public Dictionary<string, JsonElement>? Parameters { get; set; }
}

internal sealed class ParseRequest
{
    public string? Text { get; set; }
}

internal sealed class ImportRequest
{
    public List<JobDto>? Jobs { get; set; }
}

public partial class Program;
