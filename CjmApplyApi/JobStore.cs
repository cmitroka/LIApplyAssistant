using System.Text.Json;
using System.Text.RegularExpressions;
using CjmApply.Core.Parsing;
using Microsoft.Data.Sqlite;

namespace CjmApplyApi;

public static partial class JobStore
{
    private const string JobSelectColumns = """
        LinkedInJobId, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
        IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, CompMin, CompMax, ResumeUsed,
        Applied, AppliedAt, Ignored, IgnoredAt, IgnoredReason, IgnoredBy, Rating, CmScore, Remote, ApplyCount,
        JobDescription, JobDescriptionRaw, JobDescriptionCapturedAt, RawPaste, RawPasteJd, ImportBatchId,
        CreatedAt, UpdatedAt
        """;

    private const string SlimRatingSelectColumns = """
        LinkedInJobId, JobTitle, Company, Location, JobDescription,
        JobDescriptionCapturedAt, PostedDate, IsTopApplicant, ApplyCount,
        CompMin, CompMax, Remote, ResumeUsed, Rating
        """;

    private const string TriageSelectColumns = """
        LinkedInJobId, JobTitle, ApplyCount
        """;

    public static async Task<List<JobDto>> ListAsync(string dbPath, int take) =>
        await ListAsync(dbPath, new JobListQuery { Take = take });

    public static async Task<List<JobDto>> ListAsync(string dbPath, JobListQuery query)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        // Explicit empty ids= must never mean "all jobs".
        if (query.IdsSpecified && (query.Ids is null || query.Ids.Count == 0))
            return [];

        var where = new List<string>();
        if (query.UnratedOnly)
            where.Add("Rating IS NULL");
        if (query.HasDescriptionOnly)
            where.Add("JobDescription IS NOT NULL AND length(trim(JobDescription)) > 0");
        if (query.MissingDescriptionOnly)
            where.Add("(JobDescription IS NULL OR length(trim(JobDescription)) = 0)");
        if (query.ExcludeIgnored)
            where.Add("Ignored = 0");

        await using var command = connection.CreateCommand();
        if (query.Ids is { Count: > 0 })
        {
            var idParams = new List<string>();
            for (var i = 0; i < query.Ids.Count; i++)
            {
                var name = $"@Id{i}";
                idParams.Add(name);
                command.Parameters.AddWithValue(name, query.Ids[i]);
            }
            where.Add($"LinkedInJobId IN ({string.Join(", ", idParams)})");
        }

        var whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";
        var columns = query.TriageFields
            ? TriageSelectColumns
            : query.SlimRatingFields
                ? SlimRatingSelectColumns
                : JobSelectColumns;

        command.CommandText = $"""
            SELECT {columns}
            FROM Jobs
            {whereSql}
            ORDER BY datetime(UpdatedAt) DESC
            LIMIT @Take;
            """;
        command.Parameters.AddWithValue("@Take", query.Take);

        var list = new List<JobDto>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            if (query.TriageFields)
                list.Add(MapTriageDto(reader));
            else if (query.SlimRatingFields)
                list.Add(MapSlimRatingDto(reader));
            else
                list.Add(MapJobDto(reader));
        }
        return list;
    }

    public static async Task<object> IgnoreManyAsync(
        string dbPath,
        IReadOnlyList<string> ids,
        string? reason,
        string? ignoredBy)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        var ignored = 0;
        var skipped = 0;
        var notFound = 0;
        var now = DateTime.UtcNow.ToString("o");
        var reasonTrimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        var byTrimmed = string.IsNullOrWhiteSpace(ignoredBy) ? null : ignoredBy.Trim();

        foreach (var rawId in ids)
        {
            var id = rawId?.Trim();
            if (string.IsNullOrWhiteSpace(id))
            {
                notFound++;
                continue;
            }

            await using var read = connection.CreateCommand();
            read.CommandText = """
                SELECT Applied, Ignored
                FROM Jobs
                WHERE LinkedInJobId = @LinkedInJobId
                LIMIT 1;
                """;
            read.Parameters.AddWithValue("@LinkedInJobId", id);
            await using var reader = await read.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
            {
                notFound++;
                continue;
            }

            var applied = !reader.IsDBNull(0) && Convert.ToInt64(reader.GetValue(0)) != 0;
            var alreadyIgnored = !reader.IsDBNull(1) && Convert.ToInt64(reader.GetValue(1)) != 0;
            await reader.DisposeAsync();

            if (applied || alreadyIgnored)
            {
                skipped++;
                continue;
            }

            await using var write = connection.CreateCommand();
            write.CommandText = """
                UPDATE Jobs
                SET Ignored = 1,
                    IgnoredAt = @IgnoredAt,
                    IgnoredReason = @IgnoredReason,
                    IgnoredBy = @IgnoredBy,
                    UpdatedAt = @IgnoredAt
                WHERE LinkedInJobId = @LinkedInJobId
                  AND Ignored = 0
                  AND Applied = 0;
                """;
            write.Parameters.AddWithValue("@IgnoredAt", now);
            write.Parameters.AddWithValue("@IgnoredReason", (object?)reasonTrimmed ?? DBNull.Value);
            write.Parameters.AddWithValue("@IgnoredBy", (object?)byTrimmed ?? DBNull.Value);
            write.Parameters.AddWithValue("@LinkedInJobId", id);
            var rows = await write.ExecuteNonQueryAsync();
            if (rows > 0)
                ignored++;
            else
                skipped++;
        }

        return new { ignored, skipped, notFound };
    }

    public static async Task<JobDto?> GetAsync(string dbPath, string linkedInJobId)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();
        return await GetOnConnectionAsync(connection, linkedInJobId);
    }

    public static async Task<JobDto?> UpdateAsync(
        string dbPath,
        string linkedInJobId,
        bool? applied,
        bool? ignored,
        bool? remote,
        int? applyCount,
        bool hasRating,
        int? rating,
        bool hasCmScore,
        int? cmScore,
        bool hasJobDescription,
        string? jobDescription,
        bool hasPostedDateText = false,
        string? postedDateText = null,
        bool hasResumeUsed = false,
        string? resumeUsed = null,
        bool hasJobTitle = false,
        string? jobTitle = null,
        bool hasCompany = false,
        string? company = null,
        bool hasLocation = false,
        string? location = null,
        bool hasCompensationText = false,
        string? compensationText = null,
        bool hasRawPaste = false,
        string? rawPaste = null,
        bool hasRawPasteJd = false,
        string? rawPasteJd = null,
        string? ignoredReason = null,
        string? ignoredBy = null)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using (var exists = connection.CreateCommand())
        {
            exists.CommandText = "SELECT 1 FROM Jobs WHERE LinkedInJobId = @LinkedInJobId LIMIT 1;";
            exists.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);
            if (await exists.ExecuteScalarAsync() is null)
                return null;
        }

        var sets = new List<string> { "UpdatedAt = @UpdatedAt" };
        var now = DateTime.UtcNow.ToString("o");

        await using var write = connection.CreateCommand();
        write.Parameters.AddWithValue("@UpdatedAt", now);
        write.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);

        if (applied is not null)
        {
            sets.Add("Applied = @Applied");
            sets.Add("AppliedAt = @AppliedAt");
            write.Parameters.AddWithValue("@Applied", applied.Value ? 1 : 0);
            write.Parameters.AddWithValue("@AppliedAt", applied.Value ? now : DBNull.Value);
        }

        if (ignored is not null)
        {
            sets.Add("Ignored = @Ignored");
            sets.Add("IgnoredAt = @IgnoredAt");
            sets.Add("IgnoredReason = @IgnoredReason");
            sets.Add("IgnoredBy = @IgnoredBy");
            write.Parameters.AddWithValue("@Ignored", ignored.Value ? 1 : 0);
            write.Parameters.AddWithValue("@IgnoredAt", ignored.Value ? now : DBNull.Value);
            if (ignored.Value)
            {
                write.Parameters.AddWithValue("@IgnoredReason", (object?)ignoredReason ?? DBNull.Value);
                write.Parameters.AddWithValue("@IgnoredBy", (object?)ignoredBy ?? DBNull.Value);
            }
            else
            {
                write.Parameters.AddWithValue("@IgnoredReason", DBNull.Value);
                write.Parameters.AddWithValue("@IgnoredBy", DBNull.Value);
            }
        }

        if (remote is not null)
        {
            sets.Add("Remote = @Remote");
            write.Parameters.AddWithValue("@Remote", remote.Value ? 1 : 0);
        }

        if (applyCount is not null)
        {
            sets.Add("ApplyCount = @ApplyCount");
            write.Parameters.AddWithValue("@ApplyCount", applyCount.Value);
        }

        if (hasRating)
        {
            sets.Add("Rating = @Rating");
            write.Parameters.AddWithValue("@Rating", (object?)rating ?? DBNull.Value);
        }

        if (hasCmScore)
        {
            sets.Add("CmScore = @CmScore");
            write.Parameters.AddWithValue("@CmScore", (object?)cmScore ?? DBNull.Value);
        }

        string? trimmedDescription = null;
        if (hasJobDescription)
        {
            var rawDescription = string.IsNullOrWhiteSpace(jobDescription)
                ? null
                : JobDescriptionTrimmer.Normalize(jobDescription);
            trimmedDescription = JobDescriptionTrimmer.Trim(rawDescription);
            sets.Add("JobDescription = @JobDescription");
            sets.Add("JobDescriptionRaw = @JobDescriptionRaw");
            sets.Add("JobDescriptionCapturedAt = @JobDescriptionCapturedAt");
            write.Parameters.AddWithValue(
                "@JobDescription",
                string.IsNullOrWhiteSpace(trimmedDescription) ? DBNull.Value : trimmedDescription);
            write.Parameters.AddWithValue(
                "@JobDescriptionRaw",
                (object?)rawDescription ?? DBNull.Value);
            write.Parameters.AddWithValue(
                "@JobDescriptionCapturedAt",
                string.IsNullOrWhiteSpace(trimmedDescription) ? DBNull.Value : now);
        }

        if (hasPostedDateText)
        {
            sets.Add("PostedDateText = @PostedDateText");
            sets.Add("PostedDate = @PostedDate");
            var trimmed = string.IsNullOrWhiteSpace(postedDateText) ? null : postedDateText.Trim();
            var resolved = LinkedInPasteParser.TryResolveRelativeDate(trimmed, DateTime.Today);
            write.Parameters.AddWithValue("@PostedDateText", (object?)trimmed ?? DBNull.Value);
            write.Parameters.AddWithValue(
                "@PostedDate",
                resolved is null ? DBNull.Value : resolved.Value.ToString("yyyy-MM-dd"));
        }

        if (hasResumeUsed)
        {
            sets.Add("ResumeUsed = @ResumeUsed");
            write.Parameters.AddWithValue(
                "@ResumeUsed",
                string.IsNullOrWhiteSpace(resumeUsed) ? DBNull.Value : resumeUsed.Trim());
        }

        if (hasJobTitle)
        {
            sets.Add("JobTitle = @JobTitle");
            write.Parameters.AddWithValue(
                "@JobTitle",
                string.IsNullOrWhiteSpace(jobTitle) ? DBNull.Value : jobTitle.Trim());
        }

        if (hasCompany)
        {
            sets.Add("Company = @Company");
            write.Parameters.AddWithValue(
                "@Company",
                string.IsNullOrWhiteSpace(company) ? DBNull.Value : company.Trim());
        }

        if (hasLocation)
        {
            sets.Add("Location = @Location");
            write.Parameters.AddWithValue(
                "@Location",
                string.IsNullOrWhiteSpace(location) ? DBNull.Value : location.Trim());
        }

        string? trimmedCompensation = null;
        if (hasCompensationText)
        {
            trimmedCompensation = string.IsNullOrWhiteSpace(compensationText)
                ? null
                : compensationText.Trim();
            sets.Add("CompensationText = @CompensationText");
            write.Parameters.AddWithValue(
                "@CompensationText",
                (object?)trimmedCompensation ?? DBNull.Value);
        }

        var pay = CompensationParser.TryParse(trimmedCompensation)
            ?? CompensationParser.TryParse(trimmedDescription);
        if (pay is not null)
        {
            sets.Add("CompMin = @CompMin");
            sets.Add("CompMax = @CompMax");
            write.Parameters.AddWithValue("@CompMin", pay.Value.Min);
            write.Parameters.AddWithValue("@CompMax", pay.Value.Max);
            if (!hasCompensationText && !string.IsNullOrWhiteSpace(trimmedDescription))
            {
                // Fill CompensationText from JD parse when the card didn't provide one.
                sets.Add("CompensationText = COALESCE(CompensationText, @CompensationTextFromJd)");
                write.Parameters.AddWithValue(
                    "@CompensationTextFromJd",
                    pay.Value.Min == pay.Value.Max
                        ? $"${pay.Value.Min:N0}"
                        : $"${pay.Value.Min:N0} - ${pay.Value.Max:N0}");
            }
        }

        if (hasRawPaste)
        {
            sets.Add("RawPaste = @RawPaste");
            write.Parameters.AddWithValue(
                "@RawPaste",
                string.IsNullOrWhiteSpace(rawPaste) ? DBNull.Value : rawPaste.Trim());
        }

        if (hasRawPasteJd)
        {
            sets.Add("RawPasteJd = @RawPasteJd");
            write.Parameters.AddWithValue(
                "@RawPasteJd",
                string.IsNullOrWhiteSpace(rawPasteJd) ? DBNull.Value : rawPasteJd.Trim());
        }

        write.CommandText = $"""
            UPDATE Jobs
            SET {string.Join(", ", sets)}
            WHERE LinkedInJobId = @LinkedInJobId;
            """;
        await write.ExecuteNonQueryAsync();
        return await GetOnConnectionAsync(connection, linkedInJobId);
    }

    /// <summary>
    /// Upserts by LinkedInJobId. Never overwrites Applied=true with false.
    /// Assigns one new ImportBatchId to every job touched in this call.
    /// </summary>
    public static async Task<object> UpsertManyAsync(string dbPath, List<JobDto> jobs)
    {
        var added = 0;
        var updated = 0;
        var skipped = 0;
        var errors = new List<object>();

        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using (var pragma = connection.CreateCommand())
        {
            pragma.CommandText = "PRAGMA busy_timeout = 5000;";
            await pragma.ExecuteNonQueryAsync();
        }

        var importBatchId = await NextImportBatchIdAsync(connection);

        foreach (var job in jobs)
        {
            if (job is null)
            {
                errors.Add(new { error = "Job entry was null" });
                continue;
            }

            var linkedInJobId = job.LinkedInJobId?.Trim() ?? "";
            var title = job.JobTitle?.Trim() ?? "";
            var company = job.Company?.Trim() ?? "";
            var location = job.Location?.Trim();

            if (string.IsNullOrWhiteSpace(linkedInJobId))
            {
                errors.Add(new { jobTitle = title, error = "linkedInJobId is required" });
                continue;
            }

            if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(company))
            {
                errors.Add(new { linkedInJobId, error = "JobTitle and Company are required" });
                continue;
            }

            try
            {
                var existing = await GetOnConnectionAsync(connection, linkedInJobId);
                var now = DateTime.UtcNow.ToString("o");
                var incomingApplied = job.Applied || !string.IsNullOrWhiteSpace(job.AppliedAt);
                var incomingIgnored = job.Ignored || !string.IsNullOrWhiteSpace(job.IgnoredAt);
                var rating = job.Rating is >= 1 and <= 10 ? job.Rating : null;
                var applyUrl = string.IsNullOrWhiteSpace(job.ApplyUrl)
                    ? $"https://www.linkedin.com/jobs/view/{linkedInJobId}/"
                    : job.ApplyUrl;
                PrepareJobPayload(job);

                if (existing is null)
                {
                    await using var insert = connection.CreateCommand();
                    insert.CommandText = """
                        INSERT INTO Jobs (
                            LinkedInJobId, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
                            IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, CompMin, CompMax, ResumeUsed,
                            Applied, AppliedAt, Ignored, IgnoredAt, IgnoredReason, IgnoredBy, Rating, CmScore, Remote, ApplyCount,
                            JobDescription, JobDescriptionRaw, JobDescriptionCapturedAt, RawPaste, RawPasteJd, ImportBatchId,
                            CreatedAt, UpdatedAt
                        ) VALUES (
                            @LinkedInJobId, @JobTitle, @Company, @Location, @Viewed, @PostedDateText, @PostedDate,
                            @IsTopApplicant, @ApplyUrl, @CompensationText, @CompSpecified, @CompMin, @CompMax, @ResumeUsed,
                            @Applied, @AppliedAt, @Ignored, @IgnoredAt, @IgnoredReason, @IgnoredBy, @Rating, @CmScore, @Remote, @ApplyCount,
                            @JobDescription, @JobDescriptionRaw, @JobDescriptionCapturedAt, @RawPaste, @RawPasteJd, @ImportBatchId,
                            @Now, @Now
                        );
                        """;
                    BindCommon(
                        insert,
                        linkedInJobId,
                        title,
                        company,
                        location,
                        job,
                        applyUrl,
                        incomingApplied,
                        incomingIgnored,
                        rating,
                        now,
                        importBatchId: importBatchId);
                    insert.Parameters.AddWithValue(
                        "@IgnoredReason",
                        incomingIgnored && !string.IsNullOrWhiteSpace(job.IgnoredReason)
                            ? job.IgnoredReason.Trim()
                            : DBNull.Value);
                    insert.Parameters.AddWithValue(
                        "@IgnoredBy",
                        incomingIgnored && !string.IsNullOrWhiteSpace(job.IgnoredBy)
                            ? job.IgnoredBy.Trim()
                            : DBNull.Value);
                    await insert.ExecuteNonQueryAsync();
                    added++;
                    continue;
                }

                // Never clear user/agent state on re-import (same as Applied).
                var applied = existing.Applied || incomingApplied;
                var appliedAt = existing.Applied
                    ? existing.AppliedAt
                    : (incomingApplied
                        ? (string.IsNullOrWhiteSpace(job.AppliedAt) ? now : job.AppliedAt)
                        : null);
                var ignored = existing.Ignored || incomingIgnored;
                var ignoredAt = existing.Ignored
                    ? existing.IgnoredAt
                    : (ignored
                        ? (string.IsNullOrWhiteSpace(job.IgnoredAt) ? now : job.IgnoredAt)
                        : null);

                await using var update = connection.CreateCommand();
                update.CommandText = """
                    UPDATE Jobs
                    SET JobTitle = @JobTitle,
                        Company = @Company,
                        Location = @Location,
                        Viewed = @Viewed,
                        PostedDateText = @PostedDateText,
                        PostedDate = @PostedDate,
                        IsTopApplicant = @IsTopApplicant,
                        ApplyUrl = @ApplyUrl,
                        CompensationText = @CompensationText,
                        CompSpecified = @CompSpecified,
                        CompMin = COALESCE(@CompMin, CompMin),
                        CompMax = COALESCE(@CompMax, CompMax),
                        ResumeUsed = COALESCE(ResumeUsed, @ResumeUsed),
                        Applied = @Applied,
                        AppliedAt = @AppliedAt,
                        Ignored = @Ignored,
                        IgnoredAt = @IgnoredAt,
                        IgnoredReason = CASE
                            WHEN Ignored = 1 OR @Ignored = 1 THEN COALESCE(IgnoredReason, @IgnoredReason)
                            ELSE IgnoredReason
                        END,
                        IgnoredBy = CASE
                            WHEN Ignored = 1 OR @Ignored = 1 THEN COALESCE(IgnoredBy, @IgnoredBy)
                            ELSE IgnoredBy
                        END,
                        Rating = COALESCE(Rating, @Rating),
                        CmScore = COALESCE(@CmScore, CmScore),
                        Remote = @Remote,
                        ApplyCount = CASE WHEN @ApplyCount > 0 THEN @ApplyCount ELSE ApplyCount END,
                        JobDescription = COALESCE(@JobDescription, JobDescription),
                        JobDescriptionRaw = COALESCE(@JobDescriptionRaw, JobDescriptionRaw),
                        JobDescriptionCapturedAt = CASE
                            WHEN @JobDescription IS NOT NULL THEN @JobDescriptionCapturedAt
                            ELSE JobDescriptionCapturedAt
                        END,
                        RawPaste = COALESCE(@RawPaste, RawPaste),
                        RawPasteJd = COALESCE(@RawPasteJd, RawPasteJd),
                        ImportBatchId = @ImportBatchId,
                        UpdatedAt = @Now
                    WHERE LinkedInJobId = @LinkedInJobId;
                    """;
                update.Parameters.AddWithValue(
                    "@IgnoredReason",
                    (object?)(string.IsNullOrWhiteSpace(job.IgnoredReason) ? null : job.IgnoredReason.Trim()) ?? DBNull.Value);
                update.Parameters.AddWithValue(
                    "@IgnoredBy",
                    (object?)(string.IsNullOrWhiteSpace(job.IgnoredBy) ? null : job.IgnoredBy.Trim()) ?? DBNull.Value);
                BindCommon(
                    update,
                    linkedInJobId,
                    title,
                    company,
                    location,
                    job,
                    applyUrl,
                    applied,
                    ignored,
                    rating,
                    now,
                    appliedAt,
                    ignoredAt,
                    importBatchId);
                await update.ExecuteNonQueryAsync();
                updated++;
            }
            catch (Exception ex)
            {
                errors.Add(new { linkedInJobId, error = ex.Message });
            }
        }

        return new { added, updated, skipped, errors, total = jobs.Count, importBatchId };
    }

    public static async Task<bool> DeleteAsync(string dbPath, string linkedInJobId)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Jobs WHERE LinkedInJobId = @LinkedInJobId;";
        command.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);
        var affected = await command.ExecuteNonQueryAsync();
        return affected > 0;
    }

    public static async Task<int> DeleteByImportBatchAsync(string dbPath, int importBatchId)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Jobs WHERE ImportBatchId = @ImportBatchId;";
        command.Parameters.AddWithValue("@ImportBatchId", importBatchId);
        return await command.ExecuteNonQueryAsync();
    }

    public static async Task<int> IgnoreWithoutDescriptionAsync(string dbPath)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        var now = DateTime.UtcNow.ToString("o");
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE Jobs
            SET Ignored = 1,
                IgnoredAt = @IgnoredAt,
                UpdatedAt = @IgnoredAt
            WHERE Ignored = 0
              AND (JobDescription IS NULL OR length(trim(JobDescription)) = 0);
            """;
        command.Parameters.AddWithValue("@IgnoredAt", now);
        return await command.ExecuteNonQueryAsync();
    }

    public static async Task<object> BackfillDescriptionsAsync(string dbPath)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using var read = connection.CreateCommand();
        read.CommandText = """
            SELECT LinkedInJobId, JobDescription, JobDescriptionRaw, CompensationText, CompMin, CompMax
            FROM Jobs
            WHERE (JobDescription IS NOT NULL AND length(trim(JobDescription)) > 0)
               OR (JobDescriptionRaw IS NOT NULL AND length(trim(JobDescriptionRaw)) > 0);
            """;

        var rows = new List<(string Id, string? Desc, string? Raw, string? CompText, int? Min, int? Max)>();
        await using (var reader = await read.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4)),
                    reader.IsDBNull(5) ? null : Convert.ToInt32(reader.GetValue(5))));
            }
        }

        var updated = 0;
        var now = DateTime.UtcNow.ToString("o");
        foreach (var row in rows)
        {
            var source = !string.IsNullOrWhiteSpace(row.Raw) ? row.Raw : row.Desc;
            var raw = string.IsNullOrWhiteSpace(source) ? null : JobDescriptionTrimmer.Normalize(source);
            var trimmed = JobDescriptionTrimmer.Trim(raw);
            var pay = CompensationParser.TryParse(trimmed)
                ?? CompensationParser.TryParse(row.CompText);
            var min = pay?.Min ?? row.Min;
            var max = pay?.Max ?? row.Max;
            if (string.Equals(trimmed, row.Desc, StringComparison.Ordinal)
                && string.Equals(raw, row.Raw, StringComparison.Ordinal)
                && min == row.Min
                && max == row.Max)
            {
                continue;
            }

            await using var write = connection.CreateCommand();
            write.CommandText = """
                UPDATE Jobs
                SET JobDescription = @JobDescription,
                    JobDescriptionRaw = COALESCE(JobDescriptionRaw, @JobDescriptionRaw),
                    CompMin = @CompMin,
                    CompMax = @CompMax,
                    UpdatedAt = @UpdatedAt
                WHERE LinkedInJobId = @LinkedInJobId;
                """;
            write.Parameters.AddWithValue("@JobDescription", (object?)trimmed ?? DBNull.Value);
            write.Parameters.AddWithValue("@JobDescriptionRaw", (object?)raw ?? DBNull.Value);
            write.Parameters.AddWithValue("@CompMin", (object?)min ?? DBNull.Value);
            write.Parameters.AddWithValue("@CompMax", (object?)max ?? DBNull.Value);
            write.Parameters.AddWithValue("@UpdatedAt", now);
            write.Parameters.AddWithValue("@LinkedInJobId", row.Id);
            await write.ExecuteNonQueryAsync();
            updated++;
        }

        return new { scanned = rows.Count, updated };
    }

    /// <summary>
    /// Re-runs <see cref="JobDescriptionTrimmer"/> from JobDescriptionRaw (or JobDescription
    /// when raw is null, persisting it to raw first). Returns length stats.
    /// </summary>
    public static async Task<object> RetrimDescriptionsAsync(string dbPath)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using var read = connection.CreateCommand();
        read.CommandText = """
            SELECT LinkedInJobId, JobDescription, JobDescriptionRaw
            FROM Jobs
            WHERE (JobDescription IS NOT NULL AND length(trim(JobDescription)) > 0)
               OR (JobDescriptionRaw IS NOT NULL AND length(trim(JobDescriptionRaw)) > 0);
            """;

        var rows = new List<(string Id, string? Desc, string? Raw)>();
        await using (var reader = await read.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                rows.Add((
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2)));
            }
        }

        long totalBefore = 0;
        long totalAfter = 0;
        var updated = 0;
        var now = DateTime.UtcNow.ToString("o");

        foreach (var row in rows)
        {
            var source = !string.IsNullOrWhiteSpace(row.Raw) ? row.Raw! : row.Desc;
            if (string.IsNullOrWhiteSpace(source))
                continue;

            var raw = JobDescriptionTrimmer.Normalize(source);
            var beforeLen = row.Desc?.Length ?? raw.Length;
            totalBefore += beforeLen;

            var trimmed = JobDescriptionTrimmer.Trim(raw) ?? raw;
            totalAfter += trimmed.Length;

            var rawMissing = string.IsNullOrWhiteSpace(row.Raw);
            var descChanged = !string.Equals(trimmed, row.Desc, StringComparison.Ordinal);
            if (!rawMissing && !descChanged)
                continue;

            await using var write = connection.CreateCommand();
            write.CommandText = """
                UPDATE Jobs
                SET JobDescription = @JobDescription,
                    JobDescriptionRaw = COALESCE(JobDescriptionRaw, @JobDescriptionRaw),
                    UpdatedAt = @UpdatedAt
                WHERE LinkedInJobId = @LinkedInJobId;
                """;
            write.Parameters.AddWithValue("@JobDescription", trimmed);
            write.Parameters.AddWithValue("@JobDescriptionRaw", raw);
            write.Parameters.AddWithValue("@UpdatedAt", now);
            write.Parameters.AddWithValue("@LinkedInJobId", row.Id);
            await write.ExecuteNonQueryAsync();
            updated++;
        }

        var scanned = rows.Count;
        return new
        {
            scanned,
            updated,
            avgLengthBefore = scanned == 0 ? 0 : Math.Round(totalBefore / (double)scanned, 1),
            avgLengthAfter = scanned == 0 ? 0 : Math.Round(totalAfter / (double)scanned, 1),
            totalLengthBefore = totalBefore,
            totalLengthAfter = totalAfter,
        };
    }

    private static void PrepareJobPayload(JobDto job)
    {
        if (!string.IsNullOrWhiteSpace(job.JobDescription))
        {
            var raw = string.IsNullOrWhiteSpace(job.JobDescriptionRaw)
                ? JobDescriptionTrimmer.Normalize(job.JobDescription)
                : JobDescriptionTrimmer.Normalize(job.JobDescriptionRaw);
            job.JobDescriptionRaw = raw;
            job.JobDescription = JobDescriptionTrimmer.Trim(raw);
        }

        var pay = CompensationParser.TryParse(job.JobDescription)
            ?? CompensationParser.TryParse(job.CompensationText);
        if (pay is null)
            return;

        job.CompMin ??= pay.Value.Min;
        job.CompMax ??= pay.Value.Max;
        if (string.IsNullOrWhiteSpace(job.CompensationText))
            job.CompensationText = pay.Value.Min == pay.Value.Max
                ? $"${pay.Value.Min:N0}"
                : $"${pay.Value.Min:N0} - ${pay.Value.Max:N0}";
    }

    private static async Task<int> NextImportBatchIdAsync(SqliteConnection connection)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COALESCE(MAX(ImportBatchId), 0) + 1 FROM Jobs;";
        var scalar = await command.ExecuteScalarAsync();
        return Convert.ToInt32(scalar);
    }

    public static void EnsureSchema(string dbPath)
    {
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
            Directory.CreateDirectory(dir);

        const int maxAttempts = 8;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            try
            {
                using var connection = new SqliteConnection($"Data Source={dbPath}");
                connection.Open();

                using (var pragma = connection.CreateCommand())
                {
                    pragma.CommandText = "PRAGMA busy_timeout = 15000;";
                    pragma.ExecuteNonQuery();
                }

                MigrateFromJobKeyIfNeeded(connection);

                using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE IF NOT EXISTS Jobs (
                        LinkedInJobId              TEXT NOT NULL PRIMARY KEY,
                        JobTitle                   TEXT NOT NULL,
                        Company                    TEXT NOT NULL,
                        Location                   TEXT NULL,
                        Viewed                     INTEGER NOT NULL DEFAULT 0,
                        PostedDateText             TEXT NULL,
                        PostedDate                 TEXT NULL,
                        IsTopApplicant             INTEGER NOT NULL DEFAULT 0,
                        ApplyUrl                   TEXT NULL,
                        CompensationText           TEXT NULL,
                        CompSpecified              TEXT NULL,
                        CompMin                    INTEGER NULL,
                        CompMax                    INTEGER NULL,
                        ResumeUsed                 TEXT NULL,
                        Applied                    INTEGER NOT NULL DEFAULT 0,
                        AppliedAt                  TEXT NULL,
                        Ignored                    INTEGER NOT NULL DEFAULT 0,
                        IgnoredAt                  TEXT NULL,
                        IgnoredReason              TEXT NULL,
                        IgnoredBy                  TEXT NULL,
                        Rating                     INTEGER NULL,
                        CmScore                    INTEGER NULL,
                        Remote                     INTEGER NOT NULL DEFAULT 0,
                        ApplyCount                 INTEGER NOT NULL DEFAULT 0,
                        JobDescription             TEXT NULL,
                        JobDescriptionRaw          TEXT NULL,
                        JobDescriptionCapturedAt   TEXT NULL,
                        RawPaste                   TEXT NULL,
                        RawPasteJd                 TEXT NULL,
                        ImportBatchId              INTEGER NULL,
                        CreatedAt                  TEXT NOT NULL,
                        UpdatedAt                  TEXT NOT NULL
                    );
                    """;
                command.ExecuteNonQuery();

                EnsureColumn(connection, "Applied", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "Ignored", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "IgnoredAt", "TEXT NULL");
                EnsureColumn(connection, "IgnoredReason", "TEXT NULL");
                EnsureColumn(connection, "IgnoredBy", "TEXT NULL");
                EnsureColumn(connection, "Rating", "INTEGER NULL");
                EnsureColumn(connection, "CmScore", "INTEGER NULL");
                EnsureColumn(connection, "Remote", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "ApplyCount", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "JobDescription", "TEXT NULL");
                EnsureColumn(connection, "JobDescriptionRaw", "TEXT NULL");
                EnsureColumn(connection, "JobDescriptionCapturedAt", "TEXT NULL");
                EnsureColumn(connection, "RawPasteJd", "TEXT NULL");
                EnsureColumn(connection, "ImportBatchId", "INTEGER NULL");
                EnsureColumn(connection, "CompMin", "INTEGER NULL");
                EnsureColumn(connection, "CompMax", "INTEGER NULL");
                return;
            }
            catch (SqliteException ex) when (ex.SqliteErrorCode == 5 && attempt < maxAttempts)
            {
                Thread.Sleep(TimeSpan.FromSeconds(attempt));
            }
        }
    }

    private static void MigrateFromJobKeyIfNeeded(SqliteConnection connection)
    {
        var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA table_info(Jobs);";
            using var reader = check.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
        }

        if (columns.Count == 0)
            return;

        if (columns.Contains("LinkedInJobId") && !columns.Contains("JobKey"))
            return;

        if (!columns.Contains("JobKey"))
            return;

        using (var create = connection.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS Jobs_LinkedInId (
                    LinkedInJobId              TEXT NOT NULL PRIMARY KEY,
                    JobTitle                   TEXT NOT NULL,
                    Company                    TEXT NOT NULL,
                    Location                   TEXT NULL,
                    Viewed                     INTEGER NOT NULL DEFAULT 0,
                    PostedDateText             TEXT NULL,
                    PostedDate                 TEXT NULL,
                    IsTopApplicant             INTEGER NOT NULL DEFAULT 0,
                    ApplyUrl                   TEXT NULL,
                    CompensationText           TEXT NULL,
                    CompSpecified              TEXT NULL,
                    ResumeUsed                 TEXT NULL,
                    Applied                    INTEGER NOT NULL DEFAULT 0,
                    AppliedAt                  TEXT NULL,
                    Ignored                    INTEGER NOT NULL DEFAULT 0,
                    IgnoredAt                  TEXT NULL,
                    Rating                     INTEGER NULL,
                    Remote                     INTEGER NOT NULL DEFAULT 0,
                    ApplyCount                 INTEGER NOT NULL DEFAULT 0,
                    JobDescription             TEXT NULL,
                    JobDescriptionCapturedAt   TEXT NULL,
                    RawPaste                   TEXT NULL,
                    CreatedAt                  TEXT NOT NULL,
                    UpdatedAt                  TEXT NOT NULL
                );
                """;
            create.ExecuteNonQuery();
        }

        using (var select = connection.CreateCommand())
        {
            select.CommandText = """
                SELECT JobKey, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
                       IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, ResumeUsed,
                       Applied, AppliedAt, Ignored, IgnoredAt, Rating, Remote,
                       COALESCE(ApplyCount, 0), RawPaste, CreatedAt, UpdatedAt
                FROM Jobs;
                """;
            using var reader = select.ExecuteReader();
            while (reader.Read())
            {
                var applyUrl = reader.IsDBNull(8) ? null : reader.GetString(8);
                var jobKey = reader.GetString(0);
                var linkedInJobId = ExtractDigits(applyUrl) ?? (DigitsOnly().IsMatch(jobKey) ? jobKey : null);
                if (string.IsNullOrWhiteSpace(linkedInJobId))
                    continue;

                using var insert = connection.CreateCommand();
                insert.CommandText = """
                    INSERT OR IGNORE INTO Jobs_LinkedInId (
                        LinkedInJobId, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
                        IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, ResumeUsed,
                        Applied, AppliedAt, Ignored, IgnoredAt, Rating, Remote, ApplyCount,
                        JobDescription, JobDescriptionCapturedAt, RawPaste, CreatedAt, UpdatedAt
                    ) VALUES (
                        @LinkedInJobId, @JobTitle, @Company, @Location, @Viewed, @PostedDateText, @PostedDate,
                        @IsTopApplicant, @ApplyUrl, @CompensationText, @CompSpecified, @ResumeUsed,
                        @Applied, @AppliedAt, @Ignored, @IgnoredAt, @Rating, @Remote, @ApplyCount,
                        NULL, NULL, @RawPaste, @CreatedAt, @UpdatedAt
                    );
                    """;
                insert.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);
                insert.Parameters.AddWithValue("@JobTitle", reader.GetString(1));
                insert.Parameters.AddWithValue("@Company", reader.GetString(2));
                insert.Parameters.AddWithValue("@Location", reader.IsDBNull(3) ? DBNull.Value : reader.GetValue(3));
                insert.Parameters.AddWithValue("@Viewed", reader.GetValue(4));
                insert.Parameters.AddWithValue("@PostedDateText", reader.IsDBNull(5) ? DBNull.Value : reader.GetValue(5));
                insert.Parameters.AddWithValue("@PostedDate", reader.IsDBNull(6) ? DBNull.Value : reader.GetValue(6));
                insert.Parameters.AddWithValue("@IsTopApplicant", reader.GetValue(7));
                insert.Parameters.AddWithValue("@ApplyUrl", (object?)applyUrl ?? DBNull.Value);
                insert.Parameters.AddWithValue("@CompensationText", reader.IsDBNull(9) ? DBNull.Value : reader.GetValue(9));
                insert.Parameters.AddWithValue("@CompSpecified", reader.IsDBNull(10) ? DBNull.Value : reader.GetValue(10));
                insert.Parameters.AddWithValue("@ResumeUsed", reader.IsDBNull(11) ? DBNull.Value : reader.GetValue(11));
                insert.Parameters.AddWithValue("@Applied", reader.GetValue(12));
                insert.Parameters.AddWithValue("@AppliedAt", reader.IsDBNull(13) ? DBNull.Value : reader.GetValue(13));
                insert.Parameters.AddWithValue("@Ignored", reader.GetValue(14));
                insert.Parameters.AddWithValue("@IgnoredAt", reader.IsDBNull(15) ? DBNull.Value : reader.GetValue(15));
                insert.Parameters.AddWithValue("@Rating", reader.IsDBNull(16) ? DBNull.Value : reader.GetValue(16));
                insert.Parameters.AddWithValue("@Remote", reader.GetValue(17));
                insert.Parameters.AddWithValue("@ApplyCount", reader.GetValue(18));
                insert.Parameters.AddWithValue("@RawPaste", reader.IsDBNull(19) ? DBNull.Value : reader.GetValue(19));
                insert.Parameters.AddWithValue("@CreatedAt", reader.GetValue(20));
                insert.Parameters.AddWithValue("@UpdatedAt", reader.GetValue(21));
                insert.ExecuteNonQuery();
            }
        }

        using var swap = connection.CreateCommand();
        swap.CommandText = """
            DROP TABLE Jobs;
            ALTER TABLE Jobs_LinkedInId RENAME TO Jobs;
            """;
        swap.ExecuteNonQuery();
    }

    private static string? ExtractDigits(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        var match = DigitsInViewUrl().Match(value);
        if (match.Success)
            return match.Groups["id"].Value;
        return DigitsOnly().IsMatch(value) ? value : null;
    }

    private static void EnsureColumn(SqliteConnection connection, string columnName, string columnDef)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(Jobs);";
        using var reader = check.ExecuteReader();
        while (reader.Read())
        {
            if (string.Equals(reader.GetString(1), columnName, StringComparison.OrdinalIgnoreCase))
                return;
        }

        reader.Close();
        using var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE Jobs ADD COLUMN {columnName} {columnDef};";
        alter.ExecuteNonQuery();
    }

    private static async Task<JobDto?> GetOnConnectionAsync(SqliteConnection connection, string linkedInJobId)
    {
        await using var read = connection.CreateCommand();
        read.CommandText = $"""
            SELECT {JobSelectColumns}
            FROM Jobs
            WHERE LinkedInJobId = @LinkedInJobId
            LIMIT 1;
            """;
        read.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);
        await using var reader = await read.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
            return null;
        return MapJobDto(reader);
    }

    private static void BindCommon(
        SqliteCommand command,
        string linkedInJobId,
        string title,
        string company,
        string? location,
        JobDto job,
        string applyUrl,
        bool applied,
        bool ignored,
        int? rating,
        string now,
        string? appliedAt = null,
        string? ignoredAt = null,
        int? importBatchId = null)
    {
        command.Parameters.AddWithValue("@LinkedInJobId", linkedInJobId);
        command.Parameters.AddWithValue("@JobTitle", title);
        command.Parameters.AddWithValue("@Company", company);
        command.Parameters.AddWithValue("@Location", (object?)location ?? DBNull.Value);
        command.Parameters.AddWithValue("@Viewed", job.Viewed ? 1 : 0);
        command.Parameters.AddWithValue("@PostedDateText", (object?)job.PostedDateText ?? DBNull.Value);
        command.Parameters.AddWithValue("@PostedDate", (object?)job.PostedDate ?? DBNull.Value);
        command.Parameters.AddWithValue("@IsTopApplicant", job.IsTopApplicant ? 1 : 0);
        command.Parameters.AddWithValue("@ApplyUrl", applyUrl);
        command.Parameters.AddWithValue("@CompensationText", (object?)job.CompensationText ?? DBNull.Value);
        command.Parameters.AddWithValue("@CompSpecified", (object?)job.CompSpecified ?? DBNull.Value);
        command.Parameters.AddWithValue("@CompMin", (object?)job.CompMin ?? DBNull.Value);
        command.Parameters.AddWithValue("@CompMax", (object?)job.CompMax ?? DBNull.Value);
        command.Parameters.AddWithValue("@ResumeUsed", (object?)job.ResumeUsed ?? DBNull.Value);
        command.Parameters.AddWithValue("@Applied", applied ? 1 : 0);
        command.Parameters.AddWithValue("@AppliedAt", applied
            ? (object?)(appliedAt ?? (string.IsNullOrWhiteSpace(job.AppliedAt) ? now : job.AppliedAt))
            : DBNull.Value);
        command.Parameters.AddWithValue("@Ignored", ignored ? 1 : 0);
        command.Parameters.AddWithValue("@IgnoredAt", ignored
            ? (object?)(ignoredAt ?? (string.IsNullOrWhiteSpace(job.IgnoredAt) ? now : job.IgnoredAt))
            : DBNull.Value);
        command.Parameters.AddWithValue("@Rating", (object?)rating ?? DBNull.Value);
        var cmScore = job.CmScore is >= 1 and <= 100 ? job.CmScore : null;
        command.Parameters.AddWithValue("@CmScore", (object?)cmScore ?? DBNull.Value);
        command.Parameters.AddWithValue("@Remote", job.Remote ? 1 : 0);
        command.Parameters.AddWithValue("@ApplyCount", job.ApplyCount < 0 ? 0 : job.ApplyCount);
        var hasDescription = !string.IsNullOrWhiteSpace(job.JobDescription);
        command.Parameters.AddWithValue("@JobDescription", hasDescription ? job.JobDescription! : DBNull.Value);
        command.Parameters.AddWithValue(
            "@JobDescriptionRaw",
            string.IsNullOrWhiteSpace(job.JobDescriptionRaw) ? DBNull.Value : job.JobDescriptionRaw);
        command.Parameters.AddWithValue("@JobDescriptionCapturedAt", hasDescription ? now : DBNull.Value);
        command.Parameters.AddWithValue("@RawPaste", (object?)job.RawPaste ?? DBNull.Value);
        command.Parameters.AddWithValue("@RawPasteJd", (object?)job.RawPasteJd ?? DBNull.Value);
        command.Parameters.AddWithValue("@ImportBatchId", (object?)importBatchId ?? DBNull.Value);
        command.Parameters.AddWithValue("@Now", now);
    }

    public static JobDto MapJobDto(SqliteDataReader reader)
    {
        DateTime? ParseDto(object? value)
        {
            if (value is null || value is DBNull) return null;
            return DateTime.TryParse(Convert.ToString(value), out var dt) ? dt : null;
        }

        bool ReadBool(string column)
        {
            var ordinal = reader.GetOrdinal(column);
            return !reader.IsDBNull(ordinal) && Convert.ToInt64(reader.GetValue(ordinal)) != 0;
        }

        int? ReadNullableInt(string column)
        {
            var ordinal = reader.GetOrdinal(column);
            if (reader.IsDBNull(ordinal)) return null;
            return Convert.ToInt32(reader.GetValue(ordinal));
        }

        return new JobDto
        {
            LinkedInJobId = reader["LinkedInJobId"]?.ToString(),
            JobTitle = reader["JobTitle"]?.ToString(),
            Company = reader["Company"]?.ToString(),
            Location = reader["Location"] is DBNull ? null : reader["Location"]?.ToString(),
            Viewed = Convert.ToInt64(reader["Viewed"]) != 0,
            PostedDateText = reader["PostedDateText"] is DBNull ? null : reader["PostedDateText"]?.ToString(),
            PostedDate = reader["PostedDate"] is DBNull ? null : reader["PostedDate"]?.ToString(),
            IsTopApplicant = Convert.ToInt64(reader["IsTopApplicant"]) != 0,
            ApplyUrl = reader["ApplyUrl"] is DBNull ? null : reader["ApplyUrl"]?.ToString(),
            CompensationText = reader["CompensationText"] is DBNull ? null : reader["CompensationText"]?.ToString(),
            CompSpecified = reader["CompSpecified"] is DBNull ? null : reader["CompSpecified"]?.ToString(),
            CompMin = ReadNullableInt("CompMin"),
            CompMax = ReadNullableInt("CompMax"),
            ResumeUsed = reader["ResumeUsed"] is DBNull ? null : reader["ResumeUsed"]?.ToString(),
            Applied = ReadBool("Applied"),
            AppliedAt = ParseDto(reader["AppliedAt"])?.ToString("o"),
            Ignored = ReadBool("Ignored"),
            IgnoredAt = ParseDto(reader["IgnoredAt"])?.ToString("o"),
            IgnoredReason = reader["IgnoredReason"] is DBNull ? null : reader["IgnoredReason"]?.ToString(),
            IgnoredBy = reader["IgnoredBy"] is DBNull ? null : reader["IgnoredBy"]?.ToString(),
            Rating = ReadNullableInt("Rating"),
            CmScore = ReadNullableInt("CmScore"),
            Remote = ReadBool("Remote"),
            ApplyCount = ReadNullableInt("ApplyCount") ?? 0,
            JobDescription = reader["JobDescription"] is DBNull ? null : reader["JobDescription"]?.ToString(),
            JobDescriptionRaw = reader["JobDescriptionRaw"] is DBNull ? null : reader["JobDescriptionRaw"]?.ToString(),
            JobDescriptionCapturedAt = ParseDto(reader["JobDescriptionCapturedAt"])?.ToString("o"),
            CreatedAt = ParseDto(reader["CreatedAt"])?.ToString("o"),
            RawPaste = reader["RawPaste"] is DBNull ? null : reader["RawPaste"]?.ToString(),
            RawPasteJd = reader["RawPasteJd"] is DBNull ? null : reader["RawPasteJd"]?.ToString(),
            ImportBatchId = ReadNullableInt("ImportBatchId"),
        };
    }

    public static JobDto MapTriageDto(SqliteDataReader reader) => new()
    {
        LinkedInJobId = reader["LinkedInJobId"]?.ToString(),
        JobTitle = reader["JobTitle"]?.ToString(),
        ApplyCount = reader["ApplyCount"] is DBNull ? 0 : Convert.ToInt32(reader["ApplyCount"]),
    };

    public static JobDto MapSlimRatingDto(SqliteDataReader reader)
    {
        int? ReadNullableInt(string column)
        {
            var ordinal = reader.GetOrdinal(column);
            if (reader.IsDBNull(ordinal)) return null;
            return Convert.ToInt32(reader.GetValue(ordinal));
        }

        bool ReadBool(string column)
        {
            var ordinal = reader.GetOrdinal(column);
            return !reader.IsDBNull(ordinal) && Convert.ToInt64(reader.GetValue(ordinal)) != 0;
        }

        DateTime? ParseDto(object? value)
        {
            if (value is null or DBNull) return null;
            return DateTime.TryParse(
                value.ToString(),
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.RoundtripKind,
                out var dt)
                ? dt
                : null;
        }

        return new JobDto
        {
            LinkedInJobId = reader["LinkedInJobId"]?.ToString(),
            JobTitle = reader["JobTitle"]?.ToString(),
            Company = reader["Company"]?.ToString(),
            Location = reader["Location"] is DBNull ? null : reader["Location"]?.ToString(),
            JobDescription = reader["JobDescription"] is DBNull ? null : reader["JobDescription"]?.ToString(),
            JobDescriptionCapturedAt = ParseDto(reader["JobDescriptionCapturedAt"])?.ToString("o"),
            PostedDate = reader["PostedDate"] is DBNull ? null : reader["PostedDate"]?.ToString(),
            IsTopApplicant = ReadBool("IsTopApplicant"),
            ApplyCount = ReadNullableInt("ApplyCount") ?? 0,
            CompMin = ReadNullableInt("CompMin"),
            CompMax = ReadNullableInt("CompMax"),
            Remote = ReadBool("Remote"),
            ResumeUsed = reader["ResumeUsed"] is DBNull ? null : reader["ResumeUsed"]?.ToString(),
            Rating = ReadNullableInt("Rating"),
        };
    }

    public static JobDto FromRecord(CjmApply.Core.Models.JobRecord job) => new()
    {
        LinkedInJobId = job.LinkedInJobId,
        JobTitle = job.JobTitle,
        Company = job.Company,
        Location = job.Location,
        Viewed = job.Viewed,
        PostedDateText = job.PostedDateText,
        PostedDate = job.PostedDate?.ToString("yyyy-MM-dd"),
        IsTopApplicant = job.IsTopApplicant,
        ApplyUrl = job.ApplyUrl,
        CompensationText = job.CompensationText,
        CompSpecified = job.CompSpecified,
        CompMin = job.CompMin,
        CompMax = job.CompMax,
        ResumeUsed = job.ResumeUsed,
        Applied = job.Applied,
        AppliedAt = job.AppliedAt?.ToString("o"),
        Ignored = job.Ignored,
        IgnoredAt = job.IgnoredAt?.ToString("o"),
        IgnoredReason = job.IgnoredReason,
        IgnoredBy = job.IgnoredBy,
        Rating = job.Rating,
        CmScore = job.CmScore,
        Remote = job.Remote,
        ApplyCount = job.ApplyCount,
        JobDescription = job.JobDescription,
        JobDescriptionRaw = job.JobDescriptionRaw,
        JobDescriptionCapturedAt = job.JobDescriptionCapturedAt?.ToString("o"),
        CreatedAt = job.CreatedAt == default ? null : job.CreatedAt.ToString("o"),
        RawPaste = job.RawPaste,
        RawPasteJd = job.RawPasteJd,
        ImportBatchId = job.ImportBatchId,
    };

    [GeneratedRegex(@"linkedin\.com/jobs/view/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DigitsInViewUrl();

    [GeneratedRegex(@"^\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex DigitsOnly();
}

public sealed class JobListQuery
{
    public int Take { get; set; } = 500;
    public bool UnratedOnly { get; set; }
    public bool HasDescriptionOnly { get; set; }
    /// <summary>When true, only rows with null/empty/whitespace JobDescription.</summary>
    public bool MissingDescriptionOnly { get; set; }
    public bool ExcludeIgnored { get; set; }
    public bool SlimRatingFields { get; set; }
    public bool TriageFields { get; set; }
    /// <summary>When true, <see cref="Ids"/> was present on the request (even if empty).</summary>
    public bool IdsSpecified { get; set; }
    public List<string>? Ids { get; set; }
}

public sealed class JobDto
{
    public string? LinkedInJobId { get; set; }
    public string? JobTitle { get; set; }
    public string? Company { get; set; }
    public string? Location { get; set; }
    public bool Viewed { get; set; }
    public string? PostedDateText { get; set; }
    public string? PostedDate { get; set; }
    public bool IsTopApplicant { get; set; }
    public string? ApplyUrl { get; set; }
    public string? CompensationText { get; set; }
    public string? CompSpecified { get; set; }
    public int? CompMin { get; set; }
    public int? CompMax { get; set; }
    public string? ResumeUsed { get; set; }
    public bool Applied { get; set; }
    public string? AppliedAt { get; set; }
    public bool Ignored { get; set; }
    public string? IgnoredAt { get; set; }
    public string? IgnoredReason { get; set; }
    public string? IgnoredBy { get; set; }
    public int? Rating { get; set; }
    public int? CmScore { get; set; }
    public bool Remote { get; set; }
    public int ApplyCount { get; set; }
    public string? JobDescription { get; set; }
    public string? JobDescriptionRaw { get; set; }
    public string? JobDescriptionCapturedAt { get; set; }
    public string? CreatedAt { get; set; }
    public string? RawPaste { get; set; }
    public string? RawPasteJd { get; set; }
    public int? ImportBatchId { get; set; }
}

public sealed class BulkIgnoreRequest
{
    public List<string>? Ids { get; set; }
    public string? Reason { get; set; }
    public string? IgnoredBy { get; set; }
}

public sealed class JobUpdateRequest
{
    public bool? Applied { get; set; }
    public bool? Ignored { get; set; }
    public bool? Remote { get; set; }
    public int? ApplyCount { get; set; }
    public JsonElement Rating { get; set; }
    public JsonElement CmScore { get; set; }
    public JsonElement IgnoredReason { get; set; }
    public JsonElement IgnoredBy { get; set; }
    public JsonElement JobDescription { get; set; }
    public JsonElement PostedDateText { get; set; }
    public JsonElement ResumeUsed { get; set; }
    public JsonElement JobTitle { get; set; }
    public JsonElement Company { get; set; }
    public JsonElement Location { get; set; }
    public JsonElement CompensationText { get; set; }
    public JsonElement RawPaste { get; set; }
    public JsonElement RawPasteJd { get; set; }
}
