using pi_admin_api.Data;
using pi_admin_api.Services.Interfaces;

namespace pi_admin_api.Services
{
    public class PhotoLibraryIdentityService : IPhotoLibraryIdentityService
    {
        private readonly PhotoDatabase _database;

        public PhotoLibraryIdentityService(PhotoDatabase database)
        {
            _database = database;
        }

        public void Validate(string storageUuid, string relativePath)
        {
            if (string.IsNullOrWhiteSpace(storageUuid) || string.IsNullOrWhiteSpace(relativePath))
                throw new InvalidOperationException("Photo library identity is invalid.");

            using var connection = _database.CreateConnection();
            connection.Open();

            using var command = connection.CreateCommand();

            command.CommandText = """
                select storage_uuid, relative_path
                from photo_library_identity
                where id = 1;
                """;

            using var reader = command.ExecuteReader();

            if (!reader.Read())
                throw new InvalidOperationException("Photo library identity has not been registered.");

            var registeredUuid = reader.GetString(0);
            var registeredPath = reader.GetString(1);

            if (!string.Equals(registeredUuid, storageUuid, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Photo library storage UUID does not match the registered identity.");

            if (!string.Equals(registeredPath, relativePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Photo library relative path does not match the registered identity.");
        }
    }
}