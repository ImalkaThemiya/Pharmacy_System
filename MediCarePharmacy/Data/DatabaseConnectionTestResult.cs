namespace MediCarePharmacy.Data;

/// <summary>
/// Represents the outcome of a database connectivity check.
/// </summary>
public sealed record DatabaseConnectionTestResult(
    bool IsSuccess,
    string Message,
    string? ServerVersion = null);
