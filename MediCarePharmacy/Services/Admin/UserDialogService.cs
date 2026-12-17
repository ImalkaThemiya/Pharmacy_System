using System.Windows;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;
using MediCarePharmacy.ViewModels.Admin;
using MediCarePharmacy.Views.Admin;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// WPF implementation of <see cref="IUserDialogService"/>.
/// </summary>
public sealed class UserDialogService : IUserDialogService
{
    private readonly IUserManagementService _userManagementService;
    private readonly IUserProfileService _userProfileService;

    public UserDialogService()
        : this(new UserManagementService(), new UserProfileService())
    {
    }

    public UserDialogService(
        IUserManagementService userManagementService,
        IUserProfileService? userProfileService = null)
    {
        _userManagementService = userManagementService ?? throw new ArgumentNullException(nameof(userManagementService));
        _userProfileService = userProfileService ?? new UserProfileService();
    }

    public User? ShowAddUserDialog(IReadOnlyList<Role> activeRoles)
    {
        AddUserViewModel viewModel = new(_userManagementService, activeRoles);
        AddUserWindow dialog = new(viewModel);
        AttachOwner(dialog);

        return dialog.ShowDialog() == true ? viewModel.CreatedUser : null;
    }

    public User? ShowEditUserDialog(User user, IReadOnlyList<Role> activeRoles)
    {
        EditUserViewModel viewModel = new(_userManagementService, user, activeRoles);
        EditUserWindow dialog = new(viewModel);
        AttachOwner(dialog);

        return dialog.ShowDialog() == true ? viewModel.UpdatedUser : null;
    }

    public void ShowUserDetailsDialog(User user)
    {
        UserDetailsViewModel viewModel = new(user);
        UserDetailsWindow dialog = new(viewModel);
        AttachOwner(dialog);

        dialog.ShowDialog();
    }

    public bool ShowResetPasswordDialog(User targetUser)
    {
        ResetPasswordViewModel viewModel = new(_userManagementService, targetUser);
        ResetPasswordWindow dialog = new(viewModel);
        AttachOwner(dialog);

        return dialog.ShowDialog() == true && viewModel.ResetSucceeded;
    }

    public bool ShowChangePasswordDialog()
    {
        ChangePasswordViewModel viewModel = new(_userProfileService, new PasswordValidator(), SessionService.Shared);
        ChangePasswordWindow dialog = new(viewModel);
        AttachOwner(dialog);

        return dialog.ShowDialog() == true && viewModel.PasswordChanged;
    }

    private static void AttachOwner(Window dialog)
    {
        Window? owner = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive)
            ?? Application.Current?.MainWindow;

        if (owner is not null && owner != dialog)
        {
            dialog.Owner = owner;
        }
    }
}
