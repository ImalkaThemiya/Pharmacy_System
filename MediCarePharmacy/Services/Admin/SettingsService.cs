using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MediCarePharmacy.Models;
using MediCarePharmacy.Services.Auth;

namespace MediCarePharmacy.Services.Admin;

/// <summary>
/// JSON-backed workstation settings service storing non-sensitive preferences under
/// <c>%LOCALAPPDATA%\MediCarePharmacy\settings.json</c> with atomic writes and RBAC checks.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    private static readonly Lazy<SettingsService> SharedInstance =
        new(() => new SettingsService(GetDefaultSettingsFilePath(), AuthorizationService.Shared));

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    private static readonly string[] ForbiddenCredentialKeys =
    [
        "password",
        "passwordHash",
        "password_hash",
        "connectionString",
        "connection_string",
        "medicaredbpassword"
    ];

    private readonly Lock _syncLock = new();
    private readonly IAuthorizationService _authorizationService;
    private ApplicationSettings _currentSettings = ApplicationSettings.CreateDefault();

    public SettingsService(string settingsFilePath, IAuthorizationService authorizationService)
    {
        if (string.IsNullOrWhiteSpace(settingsFilePath))
        {
            throw new ArgumentException("Settings file path cannot be empty.", nameof(settingsFilePath));
        }

        SettingsFilePath = settingsFilePath;
        _authorizationService = authorizationService ?? throw new ArgumentNullException(nameof(authorizationService));
    }

    public static SettingsService Shared => SharedInstance.Value;

    public string SettingsFilePath { get; }

    public ApplicationSettings CurrentSettings
    {
        get
        {
            lock (_syncLock)
            {
                return _currentSettings;
            }
        }
    }

    public bool LastLoadRecoveredFromCorruption { get; private set; }

    public string LastLoadMessage { get; private set; } = "Default settings active.";

    public event EventHandler<ApplicationSettings>? SettingsChanged;

    public static string GetDefaultSettingsFilePath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "MediCarePharmacy", "settings.json");
    }

    public ApplicationSettings GetCurrentSettings() => CurrentSettings;

    public UserDisplayPreferences GetUserPreferences()
    {
        ApplicationSettings current = CurrentSettings;
        return new UserDisplayPreferences
        {
            DateFormat = current.DateFormat,
            DefaultExportDirectory = current.DefaultExportDirectory,
            ShowDashboardOperationalTips = current.ShowDashboardOperationalTips
        };
    }

    public WorkstationAdminSettings GetWorkstationAdminSettings()
    {
        ApplicationSettings current = CurrentSettings;
        return new WorkstationAdminSettings
        {
            PharmacyName = current.PharmacyName,
            PharmacyAddress = current.PharmacyAddress,
            PharmacyPhone = current.PharmacyPhone,
            PharmacyEmail = current.PharmacyEmail,
            InactivityTimeoutMinutes = current.InactivityTimeoutMinutes
        };
    }

    public async Task<SettingsLoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(SettingsFilePath))
        {
            ApplicationSettings defaults = ApplicationSettings.CreateDefault();
            SetCurrentSettings(defaults, recoveredFromCorruption: false, "No local settings file found; using default preferences.");
            return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: false, LastLoadMessage);
        }

        try
        {
            string json = await File.ReadAllTextAsync(SettingsFilePath, cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                ApplicationSettings defaults = ApplicationSettings.CreateDefault();
                SetCurrentSettings(defaults, recoveredFromCorruption: true, "Local settings file was empty; restored default settings.");
                return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: true, LastLoadMessage);
            }

            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object || ContainsForbiddenSecretProperties(document.RootElement))
            {
                ApplicationSettings defaults = ApplicationSettings.CreateDefault();
                SetCurrentSettings(defaults, recoveredFromCorruption: true, "Local settings file contained invalid or unsupported fields; restored default settings.");
                return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: true, LastLoadMessage);
            }

            PersistedSettingsDto? dto = JsonSerializer.Deserialize<PersistedSettingsDto>(json, JsonOptions);
            if (dto is null)
            {
                ApplicationSettings defaults = ApplicationSettings.CreateDefault();
                SetCurrentSettings(defaults, recoveredFromCorruption: true, "Local settings file could not be read; restored default settings.");
                return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: true, LastLoadMessage);
            }

            ApplicationSettings sanitized = SanitizeLoadedSettings(dto);
            SetCurrentSettings(sanitized, recoveredFromCorruption: false, "Local settings loaded successfully.");
            return new SettingsLoadResult(sanitized, loadedFromFile: true, recoveredFromCorruption: false, LastLoadMessage);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (JsonException)
        {
            ApplicationSettings defaults = ApplicationSettings.CreateDefault();
            SetCurrentSettings(defaults, recoveredFromCorruption: true, "Local settings file was corrupted; restored default settings safely.");
            return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: true, LastLoadMessage);
        }
        catch (UnauthorizedAccessException)
        {
            ApplicationSettings defaults = ApplicationSettings.CreateDefault();
            SetCurrentSettings(defaults, recoveredFromCorruption: false, "Permission denied reading local settings file; using default settings.");
            return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: false, LastLoadMessage);
        }
        catch (IOException)
        {
            ApplicationSettings defaults = ApplicationSettings.CreateDefault();
            SetCurrentSettings(defaults, recoveredFromCorruption: false, "Unable to read local settings file; using default settings.");
            return new SettingsLoadResult(defaults, loadedFromFile: false, recoveredFromCorruption: false, LastLoadMessage);
        }
    }

    public IReadOnlyDictionary<string, string> ValidateSettings(ApplicationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Dictionary<string, string> errors = new(StringComparer.Ordinal);

        if (!SupportedDateFormats.IsSupported(settings.DateFormat))
        {
            errors[nameof(ApplicationSettings.DateFormat)] = "Select a supported date display format.";
        }

        string exportDir = settings.DefaultExportDirectory?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(exportDir))
        {
            errors[nameof(ApplicationSettings.DefaultExportDirectory)] = "Default report export location is required.";
        }
        else if (!IsValidDirectoryPath(exportDir))
        {
            errors[nameof(ApplicationSettings.DefaultExportDirectory)] = "Enter a valid local folder path for report exports.";
        }

        string pharmacyName = settings.PharmacyName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(pharmacyName))
        {
            errors[nameof(ApplicationSettings.PharmacyName)] = "Pharmacy name is required.";
        }
        else if (pharmacyName.Length > 120)
        {
            errors[nameof(ApplicationSettings.PharmacyName)] = "Pharmacy name must not exceed 120 characters.";
        }

        string address = settings.PharmacyAddress?.Trim() ?? string.Empty;
        if (address.Length > 255)
        {
            errors[nameof(ApplicationSettings.PharmacyAddress)] = "Pharmacy address must not exceed 255 characters.";
        }

        string? phone = UserInputValidator.NormalizeOptional(settings.PharmacyPhone);
        if (phone is not null)
        {
            if (phone.Length > 25)
            {
                errors[nameof(ApplicationSettings.PharmacyPhone)] = "Contact number must not exceed 25 characters.";
            }
            else if (!UserInputValidator.IsValidPhone(phone))
            {
                errors[nameof(ApplicationSettings.PharmacyPhone)] =
                    "Contact number must contain 7 to 25 valid phone characters.";
            }
        }

        string? email = UserInputValidator.NormalizeOptional(settings.PharmacyEmail);
        if (email is not null)
        {
            if (email.Length > 150)
            {
                errors[nameof(ApplicationSettings.PharmacyEmail)] = "Email address must not exceed 150 characters.";
            }
            else if (!UserInputValidator.IsValidEmail(email))
            {
                errors[nameof(ApplicationSettings.PharmacyEmail)] = "Enter a valid email address.";
            }
        }

        if (settings.InactivityTimeoutMinutes < ApplicationSettings.MinInactivityTimeoutMinutes
            || settings.InactivityTimeoutMinutes > ApplicationSettings.MaxInactivityTimeoutMinutes)
        {
            errors[nameof(ApplicationSettings.InactivityTimeoutMinutes)] =
                $"Inactivity timeout must be between {ApplicationSettings.MinInactivityTimeoutMinutes} and {ApplicationSettings.MaxInactivityTimeoutMinutes} minutes.";
        }

        return errors;
    }

    public async Task<SettingsSaveResult> SaveSettingsAsync(
        ApplicationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);

        try
        {
            await _authorizationService
                .RequirePermissionAsync(Permission.ManageApplicationSettings, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return SettingsSaveResult.Failed(ex.Message);
        }

        IReadOnlyDictionary<string, string> fieldErrors = ValidateSettings(settings);
        if (fieldErrors.Count > 0)
        {
            return SettingsSaveResult.Failed(
                "Please correct the highlighted settings fields before saving.",
                fieldErrors);
        }

        ApplicationSettings normalized = new()
        {
            DateFormat = settings.DateFormat.Trim(),
            DefaultExportDirectory = Path.GetFullPath(settings.DefaultExportDirectory.Trim()),
            ShowDashboardOperationalTips = settings.ShowDashboardOperationalTips,
            PharmacyName = settings.PharmacyName.Trim(),
            PharmacyAddress = settings.PharmacyAddress?.Trim() ?? string.Empty,
            PharmacyPhone = UserInputValidator.NormalizeOptional(settings.PharmacyPhone) ?? string.Empty,
            PharmacyEmail = UserInputValidator.NormalizeOptional(settings.PharmacyEmail) ?? string.Empty,
            InactivityTimeoutMinutes = settings.InactivityTimeoutMinutes
        };

        return await WriteAtomicAsync(normalized, "Application settings saved locally for this workstation.", cancellationToken)
            .ConfigureAwait(false);
    }

    public async Task<SettingsSaveResult> ResetToDefaultsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _authorizationService
                .RequirePermissionAsync(Permission.ManageApplicationSettings, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (AuthorizationDeniedException ex)
        {
            return SettingsSaveResult.Failed(ex.Message);
        }

        ApplicationSettings defaults = ApplicationSettings.CreateDefault();
        return await WriteAtomicAsync(defaults, "Application settings reset to workstation defaults.", cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<SettingsSaveResult> WriteAtomicAsync(
        ApplicationSettings settings,
        string successMessage,
        CancellationToken cancellationToken)
    {
        string? tempFilePath = null;

        try
        {
            string? directory = Path.GetDirectoryName(SettingsFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            PersistedSettingsDto dto = PersistedSettingsDto.FromModel(settings);
            string json = JsonSerializer.Serialize(dto, JsonOptions);

            tempFilePath = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(tempFilePath, json, cancellationToken).ConfigureAwait(false);
            File.Move(tempFilePath, SettingsFilePath, overwrite: true);
            tempFilePath = null;

            SetCurrentSettings(settings, recoveredFromCorruption: false, successMessage);
            SettingsChanged?.Invoke(this, settings);

            return SettingsSaveResult.Succeeded(settings, successMessage);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            return SettingsSaveResult.Failed(
                "Permission denied while writing local application settings. Verify folder write permissions and try again.");
        }
        catch (IOException)
        {
            return SettingsSaveResult.Failed(
                "Unable to save local application settings due to a file I/O error. Close any program locking the settings file and retry.");
        }
        catch (Exception)
        {
            return SettingsSaveResult.Failed(
                "An unexpected error occurred while saving application settings.");
        }
        finally
        {
            if (tempFilePath is not null && File.Exists(tempFilePath))
            {
                try
                {
                    File.Delete(tempFilePath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    private void SetCurrentSettings(
        ApplicationSettings settings,
        bool recoveredFromCorruption,
        string statusMessage)
    {
        lock (_syncLock)
        {
            _currentSettings = settings;
        }

        LastLoadRecoveredFromCorruption = recoveredFromCorruption;
        LastLoadMessage = statusMessage;
    }

    private static bool ContainsForbiddenSecretProperties(JsonElement element)
    {
        foreach (JsonProperty prop in element.EnumerateObject())
        {
            foreach (string forbidden in ForbiddenCredentialKeys)
            {
                if (prop.Name.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (prop.Value.ValueKind == JsonValueKind.Object && ContainsForbiddenSecretProperties(prop.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static ApplicationSettings SanitizeLoadedSettings(PersistedSettingsDto dto)
    {
        ApplicationSettings defaults = ApplicationSettings.CreateDefault();

        string dateFormat = SupportedDateFormats.IsSupported(dto.UserPreferences?.DateFormat)
            ? dto.UserPreferences!.DateFormat!.Trim()
            : defaults.DateFormat;

        string exportDir = dto.UserPreferences?.DefaultExportDirectory?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(exportDir) || !IsValidDirectoryPath(exportDir))
        {
            exportDir = defaults.DefaultExportDirectory;
        }

        bool showTips = dto.UserPreferences?.ShowDashboardOperationalTips ?? defaults.ShowDashboardOperationalTips;

        string pharmacyName = dto.WorkstationAdmin?.PharmacyName?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(pharmacyName) || pharmacyName.Length > 120)
        {
            pharmacyName = defaults.PharmacyName;
        }

        string address = dto.WorkstationAdmin?.PharmacyAddress?.Trim() ?? string.Empty;
        if (address.Length > 255)
        {
            address = address[..255];
        }

        string? phone = UserInputValidator.NormalizeOptional(dto.WorkstationAdmin?.PharmacyPhone);
        if (phone is not null && (phone.Length > 25 || !UserInputValidator.IsValidPhone(phone)))
        {
            phone = string.Empty;
        }

        string? email = UserInputValidator.NormalizeOptional(dto.WorkstationAdmin?.PharmacyEmail);
        if (email is not null && (email.Length > 150 || !UserInputValidator.IsValidEmail(email)))
        {
            email = string.Empty;
        }

        int timeout = dto.WorkstationAdmin?.InactivityTimeoutMinutes ?? defaults.InactivityTimeoutMinutes;
        if (timeout < ApplicationSettings.MinInactivityTimeoutMinutes
            || timeout > ApplicationSettings.MaxInactivityTimeoutMinutes)
        {
            timeout = defaults.InactivityTimeoutMinutes;
        }

        return new ApplicationSettings
        {
            DateFormat = dateFormat,
            DefaultExportDirectory = exportDir,
            ShowDashboardOperationalTips = showTips,
            PharmacyName = pharmacyName,
            PharmacyAddress = address,
            PharmacyPhone = phone ?? string.Empty,
            PharmacyEmail = email ?? string.Empty,
            InactivityTimeoutMinutes = timeout
        };
    }

    private static bool IsValidDirectoryPath(string path)
    {
        try
        {
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }

            string fullPath = Path.GetFullPath(path);
            return Path.IsPathRooted(fullPath);
        }
        catch
        {
            return false;
        }
    }

    private sealed class PersistedSettingsDto
    {
        public int SchemaVersion { get; set; } = 1;

        public UserPreferencesDto? UserPreferences { get; set; }

        public WorkstationAdminDto? WorkstationAdmin { get; set; }

        public static PersistedSettingsDto FromModel(ApplicationSettings settings) => new()
        {
            SchemaVersion = 1,
            UserPreferences = new UserPreferencesDto
            {
                DateFormat = settings.DateFormat,
                DefaultExportDirectory = settings.DefaultExportDirectory,
                ShowDashboardOperationalTips = settings.ShowDashboardOperationalTips
            },
            WorkstationAdmin = new WorkstationAdminDto
            {
                PharmacyName = settings.PharmacyName,
                PharmacyAddress = settings.PharmacyAddress,
                PharmacyPhone = settings.PharmacyPhone,
                PharmacyEmail = settings.PharmacyEmail,
                InactivityTimeoutMinutes = settings.InactivityTimeoutMinutes
            }
        };
    }

    private sealed class UserPreferencesDto
    {
        public string? DateFormat { get; set; }

        public string? DefaultExportDirectory { get; set; }

        public bool? ShowDashboardOperationalTips { get; set; }
    }

    private sealed class WorkstationAdminDto
    {
        public string? PharmacyName { get; set; }

        public string? PharmacyAddress { get; set; }

        public string? PharmacyPhone { get; set; }

        public string? PharmacyEmail { get; set; }

        public int? InactivityTimeoutMinutes { get; set; }
    }
}
