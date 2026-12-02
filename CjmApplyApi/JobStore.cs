using System.Text.Json;
using System.Text.RegularExpressions;
using CjmApply.Core.Parsing;
using Microsoft.Data.Sqlite;

namespace CjmApplyApi;

public static partial class JobStore
{
    private const string JobSelectColumns = """
        LinkedInJobId, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
        IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, ResumeUsed,
        Applied, AppliedAt, Ignored, IgnoredAt, Rating, Remote, ApplyCount,
        JobDescription, JobDescriptionCapturedAt, RawPaste, RawPasteJd, ImportBatchId,
        CreatedAt, UpdatedAt
        """;

    public static async Task<List<JobDto>> ListAsync(string dbPath, int take)
    {
        await using var connection = new SqliteConnection($"Data Source={dbPath}");
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT {JobSelectColumns}
            FROM Jobs
            ORDER BY datetime(UpdatedAt) DESC
            LIMIT @Take;
            """;
        command.Parameters.AddWithValue("@Take", take);

        var list = new List<JobDto>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            list.Add(MapJobDto(reader));
        return list;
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
        bool hasJobDescription,
        string? jobDescription,
        bool hasPostedDateText = false,
        string? postedDateText = null,
        bool hasResumeUsed = false,
        string? resumeUsed = null,
        bool hasJobTitle = false,
        string? jobTitle = null,
        bool hasLocation = false,
        string? location = null,
        bool hasRawPaste = false,
        string? rawPaste = null,
        bool hasRawPasteJd = false,
        string? rawPasteJd = null)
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
            write.Parameters.AddWithValue("@Ignored", ignored.Value ? 1 : 0);
            write.Parameters.AddWithValue("@IgnoredAt", ignored.Value ? now : DBNull.Value);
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

        if (hasJobDescription)
        {
            sets.Add("JobDescription = @JobDescription");
            sets.Add("JobDescriptionCapturedAt = @JobDescriptionCapturedAt");
            write.Parameters.AddWithValue(
                "@JobDescription",
                string.IsNullOrWhiteSpace(jobDescription) ? DBNull.Value : jobDescription);
            write.Parameters.AddWithValue(
                "@JobDescriptionCapturedAt",
                string.IsNullOrWhiteSpace(jobDescription) ? DBNull.Value : now);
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

        if (hasLocation)
        {
            sets.Add("Location = @Location");
            write.Parameters.AddWithValue(
                "@Location",
                string.IsNullOrWhiteSpace(location) ? DBNull.Value : location.Trim());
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

                if (existing is null)
                {
                    await using var insert = connection.CreateCommand();
                    insert.CommandText = """
                        INSERT INTO Jobs (
                            LinkedInJobId, JobTitle, Company, Location, Viewed, PostedDateText, PostedDate,
                            IsTopApplicant, ApplyUrl, CompensationText, CompSpecified, ResumeUsed,
                            Applied, AppliedAt, Ignored, IgnoredAt, Rating, Remote, ApplyCount,
                            JobDescription, JobDescriptionCapturedAt, RawPaste, RawPasteJd, ImportBatchId,
                            CreatedAt, UpdatedAt
                        ) VALUES (
                            @LinkedInJobId, @JobTitle, @Company, @Location, @Viewed, @PostedDateText, @PostedDate,
                            @IsTopApplicant, @ApplyUrl, @CompensationText, @CompSpecified, @ResumeUsed,
                            @Applied, @AppliedAt, @Ignored, @IgnoredAt, @Rating, @Remote, @ApplyCount,
                            @JobDescription, @JobDescriptionCapturedAt, @RawPaste, @RawPasteJd, @ImportBatchId,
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
                    await insert.ExecuteNonQueryAsync();
                    added++;
                    continue;
                }

                // Never overwrite applied=true with false.
                var applied = existing.Applied || incomingApplied;
                var appliedAt = existing.Applied
                    ? existing.AppliedAt
                    : (incomingApplied
                        ? (string.IsNullOrWhiteSpace(job.AppliedAt) ? now : job.AppliedAt)
                        : null);
                var ignored = incomingIgnored;
                var ignoredAt = ignored
                    ? (string.IsNullOrWhiteSpace(job.IgnoredAt) ? now : job.IgnoredAt)
                    : null;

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
                        ResumeUsed = @ResumeUsed,
                        Applied = @Applied,
                        AppliedAt = @AppliedAt,
                        Ignored = @Ignored,
                        IgnoredAt = @IgnoredAt,
                        Rating = COALESCE(@Rating, Rating),
                        Remote = @Remote,
                        ApplyCount = CASE WHEN @ApplyCount > 0 THEN @ApplyCount ELSE ApplyCount END,
                        JobDescription = COALESCE(@JobDescription, JobDescription),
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
                EnsureColumn(connection, "Rating", "INTEGER NULL");
                EnsureColumn(connection, "Remote", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "ApplyCount", "INTEGER NOT NULL DEFAULT 0");
                EnsureColumn(connection, "JobDescription", "TEXT NULL");
                EnsureColumn(connection, "JobDescriptionCapturedAt", "TEXT NULL");
                EnsureColumn(connection, "RawPasteJd", "TEXT NULL");
                EnsureColumn(connection, "ImportBatchId", "INTEGER NULL");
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
        command.Parameters.AddWithValue("@Remote", job.Remote ? 1 : 0);
        command.Parameters.AddWithValue("@ApplyCount", job.ApplyCount < 0 ? 0 : job.ApplyCount);
        var hasDescription = !string.IsNullOrWhiteSpace(job.JobDescription);
        command.Parameters.AddWithValue("@JobDescription", hasDescription ? job.JobDescription! : DBNull.Value);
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
            ResumeUsed = reader["ResumeUsed"] is DBNull ? null : reader["ResumeUsed"]?.ToString(),
            Applied = ReadBool("Applied"),
            AppliedAt = ParseDto(reader["AppliedAt"])?.ToString("o"),
            Ignored = ReadBool("Ignored"),
            IgnoredAt = ParseDto(reader["IgnoredAt"])?.ToString("o"),
            Rating = ReadNullableInt("Rating"),
            Remote = ReadBool("Remote"),
            ApplyCount = ReadNullableInt("ApplyCount") ?? 0,
            JobDescription = reader["JobDescription"] is DBNull ? null : reader["JobDescription"]?.ToString(),
            JobDescriptionCapturedAt = ParseDto(reader["JobDescriptionCapturedAt"])?.ToString("o"),
            CreatedAt = ParseDto(reader["CreatedAt"])?.ToString("o"),
            RawPaste = reader["RawPaste"] is DBNull ? null : reader["RawPaste"]?.ToString(),
            RawPasteJd = reader["RawPasteJd"] is DBNull ? null : reader["RawPasteJd"]?.ToString(),
            ImportBatchId = ReadNullableInt("ImportBatchId"),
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
        ResumeUsed = job.ResumeUsed,
        Applied = job.Applied,
        AppliedAt = job.AppliedAt?.ToString("o"),
        Ignored = job.Ignored,
        IgnoredAt = job.IgnoredAt?.ToString("o"),
        Rating = job.Rating,
        Remote = job.Remote,
        ApplyCount = job.ApplyCount,
        JobDescription = job.JobDescription,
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
    public string? ResumeUsed { get; set; }
    public bool Applied { get; set; }
    public string? AppliedAt { get; set; }
    public bool Ignored { get; set; }
    public string? IgnoredAt { get; set; }
    public int? Rating { get; set; }
    public bool Remote { get; set; }
    public int ApplyCount { get; set; }
    public string? JobDescription { get; set; }
    public string? JobDescriptionCapturedAt { get; set; }
    public string? CreatedAt { get; set; }
    public string? RawPaste { get; set; }
    public string? RawPasteJd { get; set; }
    public int? ImportBatchId { get; set; }
}

public sealed class JobUpdateRequest
{
    public bool? Applied { get; set; }
    public bool? Ignored { get; set; }
    public bool? Remote { get; set; }
    public int? ApplyCount { get; set; }
    public JsonElement Rating { get; set; }
    public JsonElement JobDescription { get; set; }
    public JsonElement PostedDateText { get; set; }
    public JsonElement ResumeUsed { get; set; }
    public JsonElement JobTitle { get; set; }
    public JsonElement Location { get; set; }
    public JsonElement RawPaste { get; set; }
    public JsonElement RawPasteJd { get; set; }
}
