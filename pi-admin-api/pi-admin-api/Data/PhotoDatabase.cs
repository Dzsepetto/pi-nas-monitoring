using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using pi_admin_api.Models.Photos;

namespace pi_admin_api.Data
{
    public class PhotoDatabase
    {
        private readonly string _databasePath;
        private readonly string _connectionString;

        public PhotoDatabase(IOptions<PhotoOptions> options)
        {
            _databasePath = options.Value.DatabasePath;

            if (string.IsNullOrWhiteSpace(_databasePath) ||
                !Path.IsPathFullyQualified(_databasePath))
            {
                throw new InvalidOperationException(
                    "Photos:DatabasePath must be an absolute path.");
            }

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
                    $"Photo database directory not found: {directory}");
            }

            using var connection = CreateConnection();

            connection.Open();

            using var journalCommand = connection.CreateCommand();

            journalCommand.CommandText = "pragma journal_mode = wal;";
            journalCommand.ExecuteScalar();

            using var command = connection.CreateCommand();

            command.CommandText = """
                create table if not exists photos (
                    id text primary key not null,
                    file_name text not null,
                    relative_path text not null unique,
                    content_type text not null,
                    size_bytes integer not null,
                    width integer,
                    height integer,
                    taken_at text not null,
                    last_modified text not null,
                    indexed_at text not null,
                    thumbnail_path text,
                    preview_path text,
                    preview_last_accessed_at text
                );

                create index if not exists idx_photos_taken_at
                on photos (taken_at desc, id asc);

                create index if not exists idx_photos_preview_access
                on photos (preview_last_accessed_at)
                where preview_path is not null;
                """;

            command.ExecuteNonQuery();
        }
    }
}