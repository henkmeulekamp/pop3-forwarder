using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using System.IO.Compression;

namespace pop3_forwarder;

public record SpamRecord(
    long Id,
    DateTime ReceivedAt,
    string? FromEmail,
    string? FromName,
    string? ToEmail,
    string? Subject,
    decimal SpamScore);

public class SpamRepository
{
    private readonly string _connectionString;
    private readonly ILogger<SpamRepository> _logger;

    public SpamRepository(IConfiguration configuration, ILogger<SpamRepository> logger)
    {
        _logger = logger;
        var dataPath = configuration["DataSettings:Path"] ?? "/data";
        Directory.CreateDirectory(dataPath);
        var dbPath = Path.Combine(dataPath, "spam.db");
        _connectionString = $"Data Source={dbPath}";
        _logger.LogInformation("Spam database path: {DbPath}", dbPath);
    }

    public async Task InitializeAsync()
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS SpamEmails (
                Id         INTEGER PRIMARY KEY AUTOINCREMENT,
                ReceivedAt TEXT    NOT NULL,
                FromEmail  TEXT,
                FromName   TEXT,
                ToEmail    TEXT,
                Subject    TEXT,
                SpamScore  REAL    NOT NULL,
                BodyGzip   BLOB    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_SpamEmails_ReceivedAt ON SpamEmails (ReceivedAt);
            """;
        await cmd.ExecuteNonQueryAsync();
        _logger.LogInformation("Spam database initialized");
    }

    public async Task SaveAsync(
        string? fromEmail, string? fromName, string? toEmail,
        string? subject, decimal spamScore, string rawBody)
    {
        var bodyGzip = Compress(rawBody);

        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO SpamEmails (ReceivedAt, FromEmail, FromName, ToEmail, Subject, SpamScore, BodyGzip)
            VALUES ($receivedAt, $fromEmail, $fromName, $toEmail, $subject, $spamScore, $bodyGzip);
            """;
        cmd.Parameters.AddWithValue("$receivedAt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("$fromEmail", (object?)fromEmail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fromName", (object?)fromName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$toEmail", (object?)toEmail ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$subject", (object?)subject ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$spamScore", (double)spamScore);
        cmd.Parameters.AddWithValue("$bodyGzip", bodyGzip);
        await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<SpamRecord>> GetSinceAsync(DateTime since)
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT Id, ReceivedAt, FromEmail, FromName, ToEmail, Subject, SpamScore
            FROM SpamEmails
            WHERE ReceivedAt >= $since
            ORDER BY ReceivedAt DESC;
            """;
        cmd.Parameters.AddWithValue("$since", since.ToString("O"));

        var results = new List<SpamRecord>();
        using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            results.Add(new SpamRecord(
                reader.GetInt64(0),
                DateTime.Parse(reader.GetString(1)),
                reader.IsDBNull(2) ? null : reader.GetString(2),
                reader.IsDBNull(3) ? null : reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                (decimal)reader.GetDouble(6)));
        }
        return results;
    }

    public async Task<int> DeleteOlderThanAsync(DateTime cutoff)
    {
        using var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM SpamEmails WHERE ReceivedAt < $cutoff;";
        cmd.Parameters.AddWithValue("$cutoff", cutoff.ToString("O"));
        return await cmd.ExecuteNonQueryAsync();
    }

    private static byte[] Compress(string text)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(text);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal))
            gzip.Write(bytes, 0, bytes.Length);
        return output.ToArray();
    }
}
