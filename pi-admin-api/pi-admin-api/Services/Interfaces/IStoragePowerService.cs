using pi_admin_api.Models.Storage;

namespace pi_admin_api.Services.Interfaces;

public interface IStoragePowerService
{
    Task<StoragePowerSettingsDto> GetAsync(string uuid, CancellationToken cancellationToken = default);

    Task<StoragePowerSettingsDto> UpdateAsync(string uuid, UpdateStoragePowerSettingsRequest request, CancellationToken cancellationToken = default);

    Task<StoragePowerSettingsDto> StandbyAsync(string uuid, CancellationToken cancellationToken = default);
}