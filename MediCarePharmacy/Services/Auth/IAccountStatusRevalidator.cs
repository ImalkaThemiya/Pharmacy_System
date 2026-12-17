using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Result of revalidating an authenticated user's live account and role state from persistence.
/// </summary>
internal enum AccountRevalidationOutcome
{
    Valid = 0,
    AccountOrRoleInactiveOrMissing = 1,
    VerificationUnavailable = 2
}

internal sealed record AccountRevalidationResult(
    AccountRevalidationOutcome Outcome,
    User? CurrentUser = null);

/// <summary>
/// Revalidates that an authenticated user and assigned role remain active before sensitive operations.
/// </summary>
internal interface IAccountStatusRevalidator
{
    Task<AccountRevalidationResult> RevalidateAsync(
        uint userId,
        CancellationToken cancellationToken = default);
}
