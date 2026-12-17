using MediCarePharmacy.Models;

namespace MediCarePharmacy.ViewModels.Admin;

/// <summary>
/// Read-only ViewModel for inspecting non-sensitive user account details.
/// Never exposes passwords or password hashes.
/// </summary>
public sealed class UserDetailsViewModel : BaseViewModel
{
    public UserDetailsViewModel(User user)
    {
        ArgumentNullException.ThrowIfNull(user);

        PageTitle = user.FullName;
        PageSubtitle = $"Account details for @{user.Username}";

        UserId = user.UserId;
        FullName = user.FullName;
        Username = user.Username;
        EmailDisplay = string.IsNullOrWhiteSpace(user.Email) ? "Not provided" : user.Email;
        PhoneDisplay = string.IsNullOrWhiteSpace(user.Phone) ? "Not provided" : user.Phone;
        RoleName = user.RoleName;
        StatusLabel = user.IsActive ? "Active" : "Inactive";
        StatusBadgeType = user.IsActive ? "Success" : "Neutral";
        CreatedAtDisplay = user.CreatedAt.ToString("yyyy-MM-dd HH:mm");
        UpdatedAtDisplay = user.UpdatedAt.ToString("yyyy-MM-dd HH:mm");
        LastLoginDisplay = user.LastLoginAt.HasValue
            ? user.LastLoginAt.Value.ToString("yyyy-MM-dd HH:mm")
            : "Never signed in";
    }

    public uint UserId { get; }

    public string FullName { get; }

    public string Username { get; }

    public string EmailDisplay { get; }

    public string PhoneDisplay { get; }

    public string RoleName { get; }

    public string StatusLabel { get; }

    public string StatusBadgeType { get; }

    public string CreatedAtDisplay { get; }

    public string UpdatedAtDisplay { get; }

    public string LastLoginDisplay { get; }
}
