using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Dialog abstraction for launching Add User, Edit User, and User Details modals from <c>UsersViewModel</c>.
/// </summary>
public interface IUserDialogService
{
    User? ShowAddUserDialog(IReadOnlyList<Role> activeRoles);

    User? ShowEditUserDialog(User user, IReadOnlyList<Role> activeRoles);

    void ShowUserDetailsDialog(User user);
}
