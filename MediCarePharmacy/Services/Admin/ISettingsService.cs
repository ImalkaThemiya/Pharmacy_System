using MediCarePharmacy.Models;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// Manages loading, validation, and atomic JSON persistence of non-sensitive local application settings.
/// </summary>
public interface ISettingsService
{
    string SettingsFilePath { get; }

    ApplicationSettings CurrentSettings { get; }

    bool LastLoadRecoveredFromCorruption { get; }

    string LastLoadMessage { get; }

    event EventHandler<ApplicationSettings>? SettingsChanged;

    ApplicationSettings GetCurrentSettings();

    UserDisplayPreferences GetUserPreferences();

    WorkstationAdminSettings GetWorkstationAdminSettings();

    Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default);

    IReadOnlyDictionary<string, string> ValidateSettings(ApplicationSettings settings);

    Task<SettingsSaveResult> SaveSettingsAsync(
        ApplicationSettings settings,
        CancellationToken cancellationToken = default);

    Task<SettingsSaveResult> ResetToDefaultsAsync(CancellationToken cancellationToken = default);
}
