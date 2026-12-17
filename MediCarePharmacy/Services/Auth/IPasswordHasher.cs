namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Provides salted cryptographic password hashing and constant-time verification.
/// </summary>
public interface IPasswordHasher
{
    /// <summary>
    /// Generates a salted versioned PBKDF2-SHA256 encoded password hash.
    /// </summary>
    string HashPassword(string password);

    /// <summary>
    /// Verifies a candidate password against an encoded stored hash.
    /// Returns <c>false</c> safely if the stored hash is invalid or malformed.
    /// </summary>
    bool VerifyPassword(string password, string storedHash);

    /// <summary>
    /// Verifies a candidate password against an encoded stored hash and indicates
    /// whether the stored hash should be upgraded to the current algorithm parameters.
    /// </summary>
    bool VerifyPassword(string password, string storedHash, out bool needsRehash);

    /// <summary>
    /// Checks whether a stored hash uses older version or weaker iteration parameters
    /// and should be re-hashed on next successful sign-in.
    /// </summary>
    bool NeedsRehash(string storedHash);
}
