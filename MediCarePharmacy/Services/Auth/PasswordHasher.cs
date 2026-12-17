using System.Security.Cryptography;
using System.Text;

namespace MediCarePharmacy.Services.Auth;

/// <summary>
/// Salted PBKDF2-SHA256 password hasher backed by <see cref="Rfc2898DeriveBytes"/>.
/// Encoded format: <c>PBKDF2-SHA256$v1$&lt;iterations&gt;$&lt;base64-salt&gt;$&lt;base64-hash&gt;</c> (~93 chars, fits <c>VARCHAR(255)</c>).
/// </summary>
public sealed class PasswordHasher : IPasswordHasher
{
    public const string AlgorithmIdentifier = "PBKDF2-SHA256";
    public const string CurrentFormatVersion = "v1";
    public const int DefaultIterations = 600_000;
    public const int MinimumAcceptedIterations = 100_000;
    public const int SaltSizeBytes = 16;
    public const int HashSizeBytes = 32;

    private readonly int _iterations;

    public PasswordHasher()
        : this(DefaultIterations)
    {
    }

    public PasswordHasher(int iterations)
    {
        if (iterations < MinimumAcceptedIterations)
        {
            throw new ArgumentOutOfRangeException(
                nameof(iterations),
                iterations,
                $"Iteration count must be at least {MinimumAcceptedIterations}.");
        }

        _iterations = iterations;
    }

    public int Iterations => _iterations;

    public string HashPassword(string password)
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new ArgumentException("Password cannot be empty or whitespace-only.", nameof(password));
        }

        byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] derivedKey = Array.Empty<byte>();

        try
        {
            derivedKey = Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                _iterations,
                HashAlgorithmName.SHA256,
                HashSizeBytes);

            string encoded = string.Create(
                null,
                $"{AlgorithmIdentifier}${CurrentFormatVersion}${_iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derivedKey)}");

            if (encoded.Length > 255)
            {
                throw new InvalidOperationException("Encoded password hash exceeds the 255-character database column limit.");
            }

            return encoded;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(derivedKey);
        }
    }

    public bool VerifyPassword(string password, string storedHash)
    {
        return VerifyPassword(password, storedHash, out _);
    }

    public bool VerifyPassword(string password, string storedHash, out bool needsRehash)
    {
        needsRehash = false;

        if (string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        if (!TryParseEncodedHash(
                storedHash,
                out string version,
                out int iterations,
                out byte[] salt,
                out byte[] expectedHash))
        {
            return false;
        }

        byte[] passwordBytes = Encoding.UTF8.GetBytes(password);
        byte[] candidateHash = Array.Empty<byte>();

        try
        {
            candidateHash = Rfc2898DeriveBytes.Pbkdf2(
                passwordBytes,
                salt,
                iterations,
                HashAlgorithmName.SHA256,
                expectedHash.Length);

            bool isMatch = CryptographicOperations.FixedTimeEquals(candidateHash, expectedHash);
            if (isMatch)
            {
                needsRehash = !string.Equals(version, CurrentFormatVersion, StringComparison.Ordinal)
                    || iterations < _iterations
                    || salt.Length < SaltSizeBytes
                    || expectedHash.Length < HashSizeBytes;
            }

            return isMatch;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
            CryptographicOperations.ZeroMemory(candidateHash);
            CryptographicOperations.ZeroMemory(expectedHash);
        }
    }

    public bool NeedsRehash(string storedHash)
    {
        if (!TryParseEncodedHash(
                storedHash,
                out string version,
                out int iterations,
                out byte[] salt,
                out byte[] hash))
        {
            return false;
        }

        CryptographicOperations.ZeroMemory(hash);

        return !string.Equals(version, CurrentFormatVersion, StringComparison.Ordinal)
            || iterations < _iterations
            || salt.Length < SaltSizeBytes
            || hash.Length < HashSizeBytes;
    }

    private static bool TryParseEncodedHash(
        string storedHash,
        out string version,
        out int iterations,
        out byte[] salt,
        out byte[] hash)
    {
        version = string.Empty;
        iterations = 0;
        salt = Array.Empty<byte>();
        hash = Array.Empty<byte>();

        if (string.IsNullOrWhiteSpace(storedHash) || storedHash.Length > 255)
        {
            return false;
        }

        string[] segments = storedHash.Split('$');
        if (segments.Length != 5)
        {
            return false;
        }

        if (!string.Equals(segments[0], AlgorithmIdentifier, StringComparison.Ordinal))
        {
            return false;
        }

        version = segments[1];
        if (string.IsNullOrWhiteSpace(version) || !version.StartsWith('v'))
        {
            return false;
        }

        if (!int.TryParse(segments[2], out iterations) || iterations < 10_000 || iterations > 10_000_000)
        {
            return false;
        }

        try
        {
            salt = Convert.FromBase64String(segments[3]);
            hash = Convert.FromBase64String(segments[4]);
        }
        catch (FormatException)
        {
            salt = Array.Empty<byte>();
            hash = Array.Empty<byte>();
            return false;
        }

        if (salt.Length < 8 || hash.Length != HashSizeBytes)
        {
            CryptographicOperations.ZeroMemory(hash);
            salt = Array.Empty<byte>();
            hash = Array.Empty<byte>();
            return false;
        }

        return true;
    }
}
