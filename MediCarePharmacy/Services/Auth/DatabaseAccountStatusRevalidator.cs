using MediCarePharmacy.Data;
using MediCarePharmacy.Models;
using MediCarePharmacy.Repositories.Admin;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// MySQL-backed revalidator checking live <c>users</c> and <c>roles</c> active status.
/// </summary>
internal sealed class DatabaseAccountStatusRevalidator : IAccountStatusRevalidator
{
    private readonly IUserRepository _userRepository;
    private readonly IRoleRepository _roleRepository;

    public DatabaseAccountStatusRevalidator(DatabaseConnection databaseConnection)
        : this(
            new UserRepository(databaseConnection ?? throw new ArgumentNullException(nameof(databaseConnection))),
            new RoleRepository(databaseConnection))
    {
    }

    public DatabaseAccountStatusRevalidator(
        IUserRepository userRepository,
        IRoleRepository roleRepository)
    {
        _userRepository = userRepository ?? throw new ArgumentNullException(nameof(userRepository));
        _roleRepository = roleRepository ?? throw new ArgumentNullException(nameof(roleRepository));
    }

    public async Task<AccountRevalidationResult> RevalidateAsync(
        uint userId,
        CancellationToken cancellationToken = default)
    {
        if (userId == 0)
        {
            return new AccountRevalidationResult(AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing);
        }

        try
        {
            User? liveUser = await _userRepository
                .GetByIdAsync(userId, cancellationToken)
                .ConfigureAwait(false);

            if (liveUser is null || !liveUser.IsActive)
            {
                return new AccountRevalidationResult(AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing);
            }

            Role? liveRole = await _roleRepository
                .GetByIdAsync(liveUser.RoleId, cancellationToken)
                .ConfigureAwait(false);

            if (liveRole is null
                || !liveRole.IsActive
                || !liveUser.IsRoleActive
                || !SystemRoleNames.TryParse(liveRole.RoleName, out _))
            {
                return new AccountRevalidationResult(AccountRevalidationOutcome.AccountOrRoleInactiveOrMissing);
            }

            return new AccountRevalidationResult(AccountRevalidationOutcome.Valid, liveUser);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return new AccountRevalidationResult(AccountRevalidationOutcome.VerificationUnavailable);
        }
    }
}
