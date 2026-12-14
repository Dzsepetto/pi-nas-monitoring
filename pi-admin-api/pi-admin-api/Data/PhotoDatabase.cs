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

            if (string.IsNullOrWhiteSpace(_databasePath) || !Path.IsPathFullyQualified(_databasePath))
            {
                throw new InvalidOperationException("Photos:DatabasePath must be an absolute path.");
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

            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                throw new DirectoryNotFoundException($"Photo database directory not found: {directory}");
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
                    preview_size_bytes integer,
                    preview_last_accessed_at text
                );

                create table if not exists photo_library_identity (
                    id integer primary key check (id = 1),
                    storage_uuid text not null,
                    relative_path text not null,
                    registered_at text not null
                );
                create index if not exists idx_photos_preview_lru
                    on photos(preview_last_accessed_at, id)
                    where preview_path is not null;

                create index if not exists idx_photos_taken_at
                    on photos (taken_at desc, id asc);

                create index if not exists idx_photos_preview_access
                    on photos (preview_last_accessed_at)
                    where preview_path is not null;

                create index if not exists idx_photos_relative_path_order
                    on photos (relative_path desc, id asc);

                create table if not exists photo_pending_changes (
                    relative_path text not null primary key,
                    change_type text not null,
                    detected_at text not null,
                    version text not null
                );

                create index if not exists idx_photo_pending_changes_detected_at
                on photo_pending_changes (detected_at);

                create table if not exists photo_sync_state (
                    id integer primary key check (id = 1),
                    requires_full_scan integer not null default 1,
                    full_scan_reason text,
                    full_scan_version integer not null default 0,
                    last_sync_at text,
                    last_full_scan_at text
                );

                insert or ignore into photo_sync_state (
                    id,
                    requires_full_scan,
                    full_scan_reason
                )
                values (1, 1, 'Initial synchronization');
                """;

            command.ExecuteNonQuery();

            EnsurePhotoSyncStateSchema(connection);
            EnsurePreviewSizeSchema(connection);
        }

        private static void EnsurePhotoSyncStateSchema(SqliteConnection connection)
        {
            using var transaction = connection.BeginTransaction();
            bool hasFullScanVersion = false;

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "pragma table_info(photo_sync_state);";

                using var reader = command.ExecuteReader();

                while (reader.Read())
                {
                    if (string.Equals(reader.GetString(1), "full_scan_version", StringComparison.OrdinalIgnoreCase))
                    {
                        hasFullScanVersion = true;
                        break;
                    }
                }
            }

            if (!hasFullScanVersion)
            {
                using var command = connection.CreateCommand();
                command.Transaction = transaction;

                command.CommandText = """
                    alter table photo_sync_state
                    add column full_scan_version integer not null default 0;
                    """;

                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

    private static void EnsurePreviewSizeSchema(SqliteConnection connection)
        {
            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();

            command.Transaction = transaction;
            command.CommandText = "pragma table_info(photos);";

            var columnExists = false;

            using (var reader = command.ExecuteReader())
            {
                while (reader.Read())
                {
                    if (string.Equals(reader.GetString(1), "preview_size_bytes", StringComparison.OrdinalIgnoreCase))
                    {
                        columnExists = true;
                        break;
                    }
                }
            }

            if (!columnExists)
            {
                command.CommandText = "alter table photos add column preview_size_bytes integer;";
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }
}