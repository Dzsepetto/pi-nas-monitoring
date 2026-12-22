using System.Globalization;
using System.Text.Json;
using pi_admin_api.Data;
using pi_admin_api.Models.HDSentinel;
using pi_admin_api.Repositories.Interfaces;

namespace pi_admin_api.Repositories
{
    public sealed class DiskDiagnosticsRepository 
        : IDiskDiagnosticsRepository
    {
        private readonly StorageDatabase _database;

        public DiskDiagnosticsRepository(StorageDatabase database)
        {
            _database = database;
        }

        public void Save(
            HdSentinelStatusResponse data,
            DateTimeOffset scannedAt,
            DateTimeOffset startedAt)
        {
            ArgumentNullException.ThrowIfNull(data);

            if (data.Disks == null || data.Disks.Count == 0)
            {
                throw new InvalidOperationException(
                    "Cannot save empty diagnostics data.");
            }

            var dataJson = JsonSerializer.Serialize(data);

            using var connection = _database.CreateConnection();

            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                insert into disk_diagnostics (
                    scanned_at,
                    started_at,
                    data_json
                )
                values (
                    $scannedAt,
                    $startedAt,
                    $dataJson
                );
                """;

            command.Parameters.AddWithValue(
                "$scannedAt",
                scannedAt.ToUniversalTime().ToString("O"));

            command.Parameters.AddWithValue(
                "$startedAt",
                startedAt.ToUniversalTime().ToString("O"));

            command.Parameters.AddWithValue(
                "$dataJson",
                dataJson);

            command.ExecuteNonQuery();
        }

        public DiskDiagnosticsSnapshot GetLatest()
        {
            using var connection = _database.CreateConnection();

            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select
                    scanned_at,
                    started_at,
                    data_json
                from disk_diagnostics
                order by id desc
                limit 1;
                """;

            using var reader = command.ExecuteReader();

            if (!reader.Read())
            {
                return new DiskDiagnosticsSnapshot();
            }

            var scannedAt = DateTimeOffset.ParseExact(
                reader.GetString(0),
                "O",
                CultureInfo.InvariantCulture);

            var startedAt = DateTimeOffset.ParseExact(
                reader.GetString(1),
                "O",
                CultureInfo.InvariantCulture);

            var data = JsonSerializer
                .Deserialize<HdSentinelStatusResponse>(
                    reader.GetString(2));

            if (data == null ||
                data.Disks == null ||
                data.Disks.Count == 0)
            {
                throw new InvalidDataException(
                    "Invalid stored diagnostics data.");
            }

            return new DiskDiagnosticsSnapshot
            {
                Data = data,
                LastUpdated = scannedAt,
                LastAttempt = startedAt,
                LastError = null
            };
        }
    }
}