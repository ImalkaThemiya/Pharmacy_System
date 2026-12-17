using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Self-service profile and password change contract for the currently authenticated user.
/// Always resolves the target user exclusively from the active runtime session.
/// </summary>
public interface IUserProfileService
{
    Task<UserOperationResult> GetCurrentProfileAsync(CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateProfileUpdate(UpdateOwnProfileRequest request);

    Task<UserOperationResult> UpdateOwnProfileAsync(
        UpdateOwnProfileRequest request,
        CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateChangePassword(
        ChangePasswordRequest request,
        string? username = null);

    Task<PasswordOperationResult> ChangeOwnPasswordAsync(
        ChangePasswordRequest request,
        CancellationToken cancellationToken = default);
}
