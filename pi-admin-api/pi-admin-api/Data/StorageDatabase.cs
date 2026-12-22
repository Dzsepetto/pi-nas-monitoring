using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;

namespace pi_admin_api.Data
{
    public sealed class StorageDatabase
    {
        private readonly string _databasePath;
        private readonly string _connectionString;

        public StorageDatabase(IOptions<PhotoOptions> options)
        {
            var directory = Path.GetDirectoryName(
                options.Value.DatabasePath);

            if (string.IsNullOrWhiteSpace(directory) ||
                !Path.IsPathFullyQualified(directory))
            {
                throw new InvalidOperationException(
                    "Storage database directory must be an absolute path.");
            }

            _databasePath = Path.Combine(directory, "storage.db");

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = _databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = true,
                DefaultTimeout = 30
            };

            _connectionString = builder.ToString();
        }

        public SqliteConnection CreateConnection()
        {
            return new SqliteConnection(_connectionString);
        }

        public void Initialize()
        {
            var directory = Path.GetDirectoryName(_databasePath);

            if (string.IsNullOrWhiteSpace(directory) ||
                !Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException(
                    $"Storage database directory not found: {directory}");
            }

            using var connection = CreateConnection();

            connection.Open();

            using var journalCommand = connection.CreateCommand();

            journalCommand.CommandText = "pragma journal_mode = wal;";
            journalCommand.ExecuteScalar();

            using var command = connection.CreateCommand();

            command.CommandText = """
                create table if not exists disk_diagnostics (
                    id integer primary key autoincrement,
                    scanned_at text not null,
                    started_at text not null,
                    data_json text not null
                );

                create index if not exists idx_disk_diagnostics_scanned_at
                on disk_diagnostics (scanned_at desc);
                """;

            command.ExecuteNonQuery();
        }
    }
}