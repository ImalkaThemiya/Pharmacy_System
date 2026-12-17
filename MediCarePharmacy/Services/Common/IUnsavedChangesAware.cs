namespace MediCarePharmacy.Services.Common;

/// <summary>
/// Implemented by module ViewModels that hold uncommitted form edits so logout
/// can warn the user before discarding unsaved work.
/// </summary>
public interface IUnsavedChangesAware
{
    bool HasUnsavedChanges { get; }

    string? UnsavedChangesDescription => null;

    void DiscardUnsavedChanges()
    {
    }
}
