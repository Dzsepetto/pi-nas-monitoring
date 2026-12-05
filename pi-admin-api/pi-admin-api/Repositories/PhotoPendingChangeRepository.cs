using System.Globalization;
using pi_admin_api.Data;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;

namespace pi_admin_api.Repositories
{
    public class PhotoPendingChangeRepository : IPhotoPendingChangeRepository
    {
        private readonly PhotoDatabase _database;

        public PhotoPendingChangeRepository(PhotoDatabase database)
        {
            _database = database;
        }

        public void Upsert(string relativePath, PhotoChangeType changeType)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                insert into photo_pending_changes (
                    relative_path,
                    change_type,
                    detected_at,
                    version
                )
                values (
                    $relativePath,
                    $changeType,
                    $detectedAt,
                    $version
                )
                on conflict(relative_path) do update set
                    change_type = excluded.change_type,
                    detected_at = excluded.detected_at,
                    version = excluded.version;
                """;

            command.Parameters.AddWithValue("$relativePath", relativePath);
            command.Parameters.AddWithValue("$changeType", changeType.ToString());
            command.Parameters.AddWithValue("$detectedAt", FormatDate(DateTime.UtcNow));
            command.Parameters.AddWithValue("$version", Guid.NewGuid().ToString("N"));

            command.ExecuteNonQuery();
        }

        public List<PhotoPendingChange> GetPendingChanges(int limit = 1000)
        {
            limit = Math.Clamp(limit, 1, 10000);

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select
                    relative_path,
                    change_type,
                    detected_at,
                    version
                from photo_pending_changes
                order by detected_at asc, relative_path asc
                limit $limit;
                """;

            command.Parameters.AddWithValue("$limit", limit);

            using var reader = command.ExecuteReader();

            var changes = new List<PhotoPendingChange>();

            while (reader.Read())
            {
                changes.Add(new PhotoPendingChange
                {
                    RelativePath = reader.GetString(0),
                    ChangeType = Enum.Parse<PhotoChangeType>(reader.GetString(1)),
                    DetectedAt = ParseDate(reader.GetString(2)),
                    Version = reader.GetString(3)
                });
            }

            return changes;
        }

        public int GetCount()
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select count(*)
                from photo_pending_changes;
                """;

            return Convert.ToInt32(command.ExecuteScalar());
        }

        public bool Delete(string relativePath, string version)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                delete from photo_pending_changes
                where relative_path = $relativePath
                  and version = $version;
                """;

            command.Parameters.AddWithValue("$relativePath", relativePath);
            command.Parameters.AddWithValue("$version", version);

            return command.ExecuteNonQuery() == 1;
        }

        public PhotoSyncState GetSyncState()
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select
                    requires_full_scan,
                    full_scan_reason,
                    full_scan_version,
                    last_sync_at,
                    last_full_scan_at
                from photo_sync_state
                where id = 1;
                """;

            using var reader = command.ExecuteReader();

            if (!reader.Read())
                throw new InvalidOperationException("Photo synchronization state is missing.");

            return new PhotoSyncState
            {
                RequiresFullScan = reader.GetInt32(0) == 1,
                FullScanReason = reader.IsDBNull(1) ? null : reader.GetString(1),
                FullScanVersion = reader.GetInt64(2),
                LastSyncAt = reader.IsDBNull(3) ? null : ParseDate(reader.GetString(3)),
                LastFullScanAt = reader.IsDBNull(4) ? null : ParseDate(reader.GetString(4))
            };
        }

        public void RequireFullScan(string reason)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photo_sync_state
                set requires_full_scan = 1,
                    full_scan_reason = $reason,
                    full_scan_version = full_scan_version + 1
                where id = 1;
                """;

            command.Parameters.AddWithValue("$reason", reason);

            if (command.ExecuteNonQuery() != 1)
                throw new InvalidOperationException("Photo synchronization state is missing.");
        }

        public bool CompleteQuickSync(long expectedVersion)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photo_sync_state
                set last_sync_at = $completedAt
                where id = 1
                  and requires_full_scan = 0
                  and full_scan_version = $expectedVersion;
                """;

            command.Parameters.AddWithValue("$completedAt", FormatDate(DateTime.UtcNow));
            command.Parameters.AddWithValue("$expectedVersion", expectedVersion);

            return command.ExecuteNonQuery() == 1;
        }

        public bool CompleteFullScan(long expectedVersion)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photo_sync_state
                set requires_full_scan = 0,
                    full_scan_reason = null,
                    last_sync_at = $completedAt,
                    last_full_scan_at = $completedAt
                where id = 1
                  and full_scan_version = $expectedVersion;
                """;

            command.Parameters.AddWithValue("$completedAt", FormatDate(DateTime.UtcNow));
            command.Parameters.AddWithValue("$expectedVersion", expectedVersion);

            return command.ExecuteNonQuery() == 1;
        }

        private static string FormatDate(DateTime date)
        {
            return date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
        }

        private static DateTime ParseDate(string value)
        {
            return DateTime.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
        }
    }
}