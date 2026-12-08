using System.Security.Cryptography;

namespace EventBookingManagementSystem.Infrastructure.Security
{
    /// <summary>PBKDF2-SHA256 password hashing with transparent upgrade of legacy plaintext rows.</summary>
    public static class PasswordHasher
    {
        private const int Iterations = 120_000;
        private const int SaltSize = 16;
        private const int KeySize = 32;
        private const string Prefix = "pbkdf2";

        public static string Hash(string password)
        {
            var salt = RandomNumberGenerator.GetBytes(SaltSize);
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, KeySize);
            return $"{Prefix}${Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
        }

        /// <summary>
        /// Verifies a password. When the stored value is legacy plaintext the comparison still
        /// succeeds and <paramref name="needsUpgrade"/> is set so the caller can re-hash it.
        /// </summary>
        public static bool Verify(string? stored, string password, out bool needsUpgrade)
        {
            needsUpgrade = false;
            if (string.IsNullOrEmpty(stored)) return false;

            if (!stored.StartsWith(Prefix + "$", StringComparison.Ordinal))
            {
                // Legacy rows created by the original project stored plaintext passwords.
                needsUpgrade = true;
                return string.Equals(stored, password, StringComparison.Ordinal);
            }

            var parts = stored.Split('$');
            if (parts.Length != 4 || !int.TryParse(parts[1], out var iterations)) return false;

            try
            {
                var salt = Convert.FromBase64String(parts[2]);
                var expected = Convert.FromBase64String(parts[3]);
                var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, expected.Length);
                if (!CryptographicOperations.FixedTimeEquals(actual, expected)) return false;
                needsUpgrade = iterations < Iterations;
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
        }
    }
}
