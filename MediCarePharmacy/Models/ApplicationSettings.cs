using System.IO;

namespace MediCarePharmacy.Models;

/// <summary>
/// Supported date display formats for UI and report formatting.
/// </summary>
public static class SupportedDateFormats
{
    public const string IsoDate = "yyyy-MM-dd";
    public const string DayMonthYearSlash = "dd/MM/yyyy";
    public const string DayMonthNameYear = "dd-MMM-yyyy";

    public static IReadOnlyList<string> All { get; } =
    [
        IsoDate,
        DayMonthYearSlash,
        DayMonthNameYear
    ];

    public static bool IsSupported(string? format) =>
        !string.IsNullOrWhiteSpace(format)
        && All.Contains(format.Trim(), StringComparer.Ordinal);
}

/// <summary>
/// Non-sensitive workstation-local preferences and pharmacy display metadata stored in
/// <c>%LOCALAPPDATA%\MediCarePharmacy\settings.json</c>.
/// Never contains database credentials, user passwords, or password hashes.
/// </summary>
public sealed class ApplicationSettings
{
    public const string FixedCurrencyCode = "LKR";
    public const string FixedApplicationLanguage = "English";
    public const int DefaultInactivityTimeoutMinutes = 15;
    public const int MinInactivityTimeoutMinutes = 5;
    public const int MaxInactivityTimeoutMinutes = 30;
    public const int DefaultInactivityWarningSeconds = 60;

    // General Preferences (User/Display)
    public string DateFormat { get; init; } = SupportedDateFormats.IsoDate;

    public string DefaultExportDirectory { get; init; } = GetDefaultExportDirectoryPath();

    public bool ShowDashboardOperationalTips { get; init; } = true;

    // Pharmacy Information (Workstation-local administrative metadata)
    public string PharmacyName { get; init; } = "MediCarePharmacy";

    public string PharmacyAddress { get; init; } = string.Empty;

    public string PharmacyPhone { get; init; } = string.Empty;

    public string PharmacyEmail { get; init; } = string.Empty;

    // Security Settings (Workstation-local administrative policy)
    public int InactivityTimeoutMinutes { get; init; } = DefaultInactivityTimeoutMinutes;

    public static string GetDefaultExportDirectoryPath()
    {
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrWhiteSpace(documents)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediCarePharmacy", "Exports")
            : Path.Combine(documents, "MediCarePharmacy", "Exports");
    }

    public static ApplicationSettings CreateDefault() => new();
}

/// <summary>
/// Non-sensitive display preferences section (separated from workstation-level administrative settings).
/// </summary>
public sealed class UserDisplayPreferences
{
    public string DateFormat { get; init; } = SupportedDateFormats.IsoDate;

    public string DefaultExportDirectory { get; init; } = ApplicationSettings.GetDefaultExportDirectoryPath();

    public bool ShowDashboardOperationalTips { get; init; } = true;
}

/// <summary>
/// Workstation-level administrative settings (pharmacy identity and session timeout policy).
/// </summary>
public sealed class WorkstationAdminSettings
{
    public string PharmacyName { get; init; } = "MediCarePharmacy";

    public string PharmacyAddress { get; init; } = string.Empty;

    public string PharmacyPhone { get; init; } = string.Empty;

    public string PharmacyEmail { get; init; } = string.Empty;

    public int InactivityTimeoutMinutes { get; init; } = ApplicationSettings.DefaultInactivityTimeoutMinutes;
}

/// <summary>
/// Result of loading local settings from disk.
/// </summary>
public sealed class SettingsLoadResult
{
    public SettingsLoadResult(
        ApplicationSettings settings,
        bool loadedFromFile,
        bool recoveredFromCorruption,
        string statusMessage)
    {
        Settings = settings;
        LoadedFromFile = loadedFromFile;
        RecoveredFromCorruption = recoveredFromCorruption;
        StatusMessage = statusMessage;
    }

    public ApplicationSettings Settings { get; }

    public bool LoadedFromFile { get; }

    public bool RecoveredFromCorruption { get; }

    public string StatusMessage { get; }
}

/// <summary>
/// Result of validating and saving settings.
/// </summary>
public sealed class SettingsSaveResult
{
    private SettingsSaveResult(
        bool isSuccess,
        string message,
        ApplicationSettings? savedSettings,
        IReadOnlyDictionary<string, string> fieldErrors)
    {
        IsSuccess = isSuccess;
        Message = message;
        SavedSettings = savedSettings;
        FieldErrors = fieldErrors;
    }

    public bool IsSuccess { get; }

    public string Message { get; }

    public ApplicationSettings? SavedSettings { get; }

    public IReadOnlyDictionary<string, string> FieldErrors { get; }

    public static SettingsSaveResult Succeeded(ApplicationSettings savedSettings, string message) =>
        new(true, message, savedSettings, new Dictionary<string, string>());

    public static SettingsSaveResult Failed(
        string message,
        IReadOnlyDictionary<string, string>? fieldErrors = null) =>
        new(false, message, null, fieldErrors ?? new Dictionary<string, string>());
}
