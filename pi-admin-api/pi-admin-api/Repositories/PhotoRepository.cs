using System.Globalization;
using Microsoft.Data.Sqlite;
using pi_admin_api.Data;
using pi_admin_api.Models.Photos;
using pi_admin_api.Repositories.Interfaces;

namespace pi_admin_api.Repositories
{
    public class PhotoRepository : IPhotoRepository
    {
        private readonly PhotoDatabase _database;

        private const string SelectColumns = """
            id,
            file_name,
            relative_path,
            content_type,
            size_bytes,
            width,
            height,
            taken_at,
            last_modified,
            indexed_at,
            thumbnail_path,
            preview_path,
            preview_last_accessed_at,
            thumbnail_path,
            preview_path,
            preview_last_accessed_at,
            preview_size_bytes
            """;

        private const string UpsertSql = """
            insert into photos (
                id,
                file_name,
                relative_path,
                content_type,
                size_bytes,
                width,
                height,
                taken_at,
                last_modified,
                indexed_at,
                thumbnail_path,
                preview_path,
                preview_last_accessed_at,
                preview_path,
                preview_last_accessed_at,
                preview_size_bytes
            )
            values (
                $id,
                $fileName,
                $relativePath,
                $contentType,
                $sizeBytes,
                $width,
                $height,
                $takenAt,
                $lastModified,
                $indexedAt,
                $thumbnailPath,
                $previewPath,
                $previewLastAccessedAt,
                $previewPath,
                $previewLastAccessedAt,
                $previewSizeBytes
            )
            on conflict(id) do update set
                file_name = excluded.file_name,
                relative_path = excluded.relative_path,
                content_type = excluded.content_type,
                size_bytes = excluded.size_bytes,
                width = excluded.width,
                height = excluded.height,
                taken_at = excluded.taken_at,
                last_modified = excluded.last_modified,
                indexed_at = excluded.indexed_at,
                thumbnail_path = case
                    when photos.last_modified != excluded.last_modified
                      or photos.size_bytes != excluded.size_bytes
                    then excluded.thumbnail_path
                    else coalesce(excluded.thumbnail_path, photos.thumbnail_path)
                end,
                preview_path = case
                    when photos.last_modified != excluded.last_modified
                      or photos.size_bytes != excluded.size_bytes
                    then excluded.preview_path
                    else coalesce(excluded.preview_path, photos.preview_path)
                end,
                preview_last_accessed_at = case
                    when photos.last_modified != excluded.last_modified
                      or photos.size_bytes != excluded.size_bytes
                    then excluded.preview_last_accessed_at
                    else coalesce(excluded.preview_last_accessed_at, photos.preview_last_accessed_at)
                end,
                preview_size_bytes = case
                    when photos.last_modified != excluded.last_modified
                      or photos.size_bytes != excluded.size_bytes
                    then excluded.preview_size_bytes
                    when excluded.preview_path is not null
                      and excluded.preview_path is not photos.preview_path
                    then excluded.preview_size_bytes
                    else coalesce(excluded.preview_size_bytes, photos.preview_size_bytes)
                end;
            """;

        public PhotoRepository(PhotoDatabase database)
        {
            _database = database;
        }

        public PhotoEntity? GetById(string id)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = $"""
                select {SelectColumns}
                from photos
                where id = $id;
                """;

            command.Parameters.AddWithValue("$id", id);

            using var reader = command.ExecuteReader();

            return reader.Read() ? ReadPhoto(reader) : null;
        }

        public PhotoEntity? GetByRelativePath(string relativePath)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = $"""
                select {SelectColumns}
                from photos
                where relative_path = $relativePath;
                """;

            command.Parameters.AddWithValue("$relativePath", relativePath);

            using var reader = command.ExecuteReader();

            return reader.Read() ? ReadPhoto(reader) : null;
        }

        public List<PhotoEntity> GetPhotos(int page, int pageSize)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, 200);

            long offset = ((long)page - 1) * pageSize;

            var photos = new List<PhotoEntity>();

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = $"""
                select {SelectColumns}
                from photos
                order by taken_at desc, id asc
                limit $limit
                offset $offset;
                """;

            command.Parameters.AddWithValue("$limit", pageSize);
            command.Parameters.AddWithValue("$offset", offset);

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                photos.Add(ReadPhoto(reader));
            }

            return photos;
        }

        public int GetCount()
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select count(*)
                from photos;
                """;

            return Convert.ToInt32(command.ExecuteScalar());
        }

        public void Upsert(PhotoEntity photo)
        {
            UpsertMany(new[] { photo });
        }

        public void UpsertMany(IEnumerable<PhotoEntity> photos)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var transaction = connection.BeginTransaction();
            using var command = connection.CreateCommand();

            command.Transaction = transaction;
            command.CommandText = UpsertSql;

            CreateUpsertParameters(command);

            command.Prepare();

            foreach (var photo in photos)
            {
                SetUpsertParameters(command, photo);
                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public bool Delete(string id)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                delete from photos
                where id = $id;
                """;

            command.Parameters.AddWithValue("$id", id);

            return command.ExecuteNonQuery() > 0;
        }

        public bool UpdateThumbnail(PhotoEntity expectedPhoto, string? thumbnailPath)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photos
                set thumbnail_path = $thumbnailPath
                where id = $id
                    and relative_path = $relativePath
                    and last_modified = $lastModified
                    and size_bytes = $sizeBytes
                    and indexed_at = $indexedAt;
                """;

            command.Parameters.AddWithValue("$id", expectedPhoto.Id);
            command.Parameters.AddWithValue("$relativePath", expectedPhoto.RelativePath);
            command.Parameters.AddWithValue("$lastModified", FormatDate(expectedPhoto.LastModified));
            command.Parameters.AddWithValue("$sizeBytes", expectedPhoto.SizeBytes);
            command.Parameters.AddWithValue("$indexedAt", FormatDate(expectedPhoto.IndexedAt));
            command.Parameters.AddWithValue("$thumbnailPath", (object?)thumbnailPath ?? DBNull.Value);

            return command.ExecuteNonQuery() > 0;
        }

        public bool UpdatePreview(PhotoEntity expectedPhoto, string? previewPath, DateTime? lastAccessedAt, long? previewSizeBytes = null)
        {
            if (previewSizeBytes.HasValue && previewSizeBytes.Value < 0)
                throw new ArgumentOutOfRangeException(nameof(previewSizeBytes));

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photos
                set
                    preview_path = $previewPath,
                    preview_last_accessed_at = $lastAccessedAt,
                    preview_size_bytes = case
                        when $previewPath is null then null
                        when $previewSizeBytes is not null then $previewSizeBytes
                        when preview_path = $previewPath then preview_size_bytes
                        else null
                    end
                where id = $id
                    and relative_path = $relativePath
                    and last_modified = $lastModified
                    and size_bytes = $sizeBytes
                    and indexed_at = $indexedAt
                    and preview_path is $expectedPreviewPath;
                """;

            command.Parameters.AddWithValue("$id", expectedPhoto.Id);
            command.Parameters.AddWithValue("$relativePath", expectedPhoto.RelativePath);
            command.Parameters.AddWithValue("$lastModified", FormatDate(expectedPhoto.LastModified));
            command.Parameters.AddWithValue("$sizeBytes", expectedPhoto.SizeBytes);
            command.Parameters.AddWithValue("$indexedAt", FormatDate(expectedPhoto.IndexedAt));
            command.Parameters.AddWithValue("$expectedPreviewPath", (object?)expectedPhoto.PreviewPath ?? DBNull.Value);
            command.Parameters.AddWithValue("$previewPath", (object?)previewPath ?? DBNull.Value);
            command.Parameters.AddWithValue("$lastAccessedAt", previewPath != null && lastAccessedAt.HasValue ? (object)FormatDate(lastAccessedAt.Value) : DBNull.Value);
            command.Parameters.AddWithValue("$previewSizeBytes", previewPath != null && previewSizeBytes.HasValue ? (object)previewSizeBytes.Value : DBNull.Value);

            return command.ExecuteNonQuery() > 0;
        }

        public bool UpdatePreviewLastAccessed(PhotoEntity expectedPhoto, DateTime lastAccessedAt)
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                update photos
                set preview_last_accessed_at = $lastAccessedAt
                where id = $id
                    and relative_path = $relativePath
                    and last_modified = $lastModified
                    and size_bytes = $sizeBytes
                    and indexed_at = $indexedAt
                    and preview_path = $expectedPreviewPath;
                """;

            command.Parameters.AddWithValue("$id", expectedPhoto.Id);
            command.Parameters.AddWithValue("$relativePath", expectedPhoto.RelativePath);
            command.Parameters.AddWithValue("$lastModified", FormatDate(expectedPhoto.LastModified));
            command.Parameters.AddWithValue("$sizeBytes", expectedPhoto.SizeBytes);
            command.Parameters.AddWithValue("$indexedAt", FormatDate(expectedPhoto.IndexedAt));
            command.Parameters.AddWithValue("$expectedPreviewPath", (object?)expectedPhoto.PreviewPath ?? DBNull.Value);
            command.Parameters.AddWithValue("$lastAccessedAt", FormatDate(lastAccessedAt));

            return command.ExecuteNonQuery() > 0;
        }

        public List<PhotoEntity> GetOldestPreviews(int limit)
        {
            limit = Math.Clamp(limit, 1, 1000);

            var photos = new List<PhotoEntity>();

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = $"""
                select {SelectColumns}
                from photos
                where preview_path is not null
                order by preview_last_accessed_at asc, id asc
                limit $limit;
                """;

            command.Parameters.AddWithValue("$limit", limit);

            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                photos.Add(ReadPhoto(reader));
            }

            return photos;
        }
        public long GetPreviewCacheSize()
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select coalesce(sum(preview_size_bytes), 0)
                from photos
                where preview_path is not null;
                """;

            return Convert.ToInt64(command.ExecuteScalar());
        }
        public int GetPreviewsWithUnknownSizeCount()
        {
            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select count(*)
                from photos
                where preview_path is not null
                    and preview_size_bytes is null;
                """;

            return Convert.ToInt32(command.ExecuteScalar());
        }

        private static void CreateUpsertParameters(SqliteCommand command)
        {
            command.Parameters.Add("$id", SqliteType.Text);
            command.Parameters.Add("$fileName", SqliteType.Text);
            command.Parameters.Add("$relativePath", SqliteType.Text);
            command.Parameters.Add("$contentType", SqliteType.Text);
            command.Parameters.Add("$sizeBytes", SqliteType.Integer);
            command.Parameters.Add("$width", SqliteType.Integer);
            command.Parameters.Add("$height", SqliteType.Integer);
            command.Parameters.Add("$takenAt", SqliteType.Text);
            command.Parameters.Add("$lastModified", SqliteType.Text);
            command.Parameters.Add("$indexedAt", SqliteType.Text);
            command.Parameters.Add("$thumbnailPath", SqliteType.Text);
            command.Parameters.Add("$previewPath", SqliteType.Text);
            command.Parameters.Add("$previewLastAccessedAt", SqliteType.Text);
            command.Parameters.Add("$previewSizeBytes", SqliteType.Integer);
        }

        private static void SetUpsertParameters(SqliteCommand command, PhotoEntity photo)
        {
            command.Parameters["$id"].Value = photo.Id;
            command.Parameters["$fileName"].Value = photo.FileName;
            command.Parameters["$relativePath"].Value = photo.RelativePath;
            command.Parameters["$contentType"].Value = photo.ContentType;
            command.Parameters["$sizeBytes"].Value = photo.SizeBytes;
            command.Parameters["$width"].Value = (object?)photo.Width ?? DBNull.Value;
            command.Parameters["$height"].Value = (object?)photo.Height ?? DBNull.Value;
            command.Parameters["$takenAt"].Value = FormatDate(photo.TakenAt);
            command.Parameters["$lastModified"].Value = FormatDate(photo.LastModified);
            command.Parameters["$indexedAt"].Value = FormatDate(photo.IndexedAt);
            command.Parameters["$thumbnailPath"].Value = (object?)photo.ThumbnailPath ?? DBNull.Value;
            command.Parameters["$previewPath"].Value = (object?)photo.PreviewPath ?? DBNull.Value;
            command.Parameters["$previewLastAccessedAt"].Value = photo.PreviewPath != null && photo.PreviewLastAccessedAt.HasValue ? (object)FormatDate(photo.PreviewLastAccessedAt.Value) : DBNull.Value;
            command.Parameters["$previewSizeBytes"].Value = photo.PreviewPath != null && photo.PreviewSizeBytes.HasValue ? (object)photo.PreviewSizeBytes.Value : DBNull.Value;
        }

        private static PhotoEntity ReadPhoto(SqliteDataReader reader)
        {
            return new PhotoEntity
            {
                Id = reader.GetString(0),
                FileName = reader.GetString(1),
                RelativePath = reader.GetString(2),
                ContentType = reader.GetString(3),
                SizeBytes = reader.GetInt64(4),
                Width = reader.IsDBNull(5) ? null : reader.GetInt32(5),
                Height = reader.IsDBNull(6) ? null : reader.GetInt32(6),
                TakenAt = ParseDate(reader.GetString(7)),
                LastModified = ParseDate(reader.GetString(8)),
                IndexedAt = ParseDate(reader.GetString(9)),
                ThumbnailPath = reader.IsDBNull(10) ? null : reader.GetString(10),
                PreviewPath = reader.IsDBNull(11) ? null : reader.GetString(11),
                PreviewLastAccessedAt = reader.IsDBNull(12) ? null : ParseDate(reader.GetString(12)),
                PreviewSizeBytes = reader.IsDBNull(13) ? null : reader.GetInt64(13)
            };
        }

        public List<PhotoEntity> GetThumbnailBatch(string? afterId, int batchSize)
        {
            batchSize = Math.Clamp(batchSize, 1, 1000);

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = $"""
                select {SelectColumns}
                from photos
                where id > $afterId
                order by id asc
                limit $batchSize
                """;

            command.Parameters.AddWithValue("$afterId", afterId ?? string.Empty);
            command.Parameters.AddWithValue("$batchSize", batchSize);

            using var reader = command.ExecuteReader();

            var photos = new List<PhotoEntity>();

            while (reader.Read())
            {
                photos.Add(ReadPhoto(reader));
            }

            return photos;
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