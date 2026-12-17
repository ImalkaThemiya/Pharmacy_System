using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Dialog abstraction for User Management, Change Password, and Reset Password modals.
/// </summary>
public interface IUserDialogService
{
    User? ShowAddUserDialog(IReadOnlyList<Role> activeRoles);

    User? ShowEditUserDialog(User user, IReadOnlyList<Role> activeRoles);

    void ShowUserDetailsDialog(User user);

    bool ShowResetPasswordDialog(User targetUser);

    bool ShowChangePasswordDialog();
}
