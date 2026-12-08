using System.Security.Cryptography;
using System.Text;

namespace EventBookingManagementSystem.Infrastructure.Security
{
    /// <summary>
    /// Signs and verifies QR ticket payloads. A ticket is
    /// <c>EBMS.{bookingId}.{eventId}.{nonce}.{signature}</c> where the signature is an
    /// HMAC-SHA256 over the first four segments. A forged or hand-typed payload that does not
    /// match a signed ticket is rejected before it ever touches the database.
    /// </summary>
    public sealed class TicketCodeService
    {
        private readonly byte[] _key;

        public TicketCodeService(IConfiguration configuration)
        {
            var configured = configuration["Tickets:SigningKey"];
            if (string.IsNullOrWhiteSpace(configured))
            {
                configured = "eventhub-dev-ticket-signing-key-change-in-production";
            }
            _key = Encoding.UTF8.GetBytes(configured);
        }

        public string Create(int bookingId, int eventId)
        {
            var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            var payload = $"EBMS.{bookingId}.{eventId}.{nonce}";
            return payload + "." + Sign(payload);
        }

        public bool TryParse(string? code, out int bookingId, out int eventId)
        {
            bookingId = 0;
            eventId = 0;
            if (string.IsNullOrWhiteSpace(code)) return false;

            var parts = code.Trim().Split('.');
            if (parts.Length != 5 || parts[0] != "EBMS") return false;
            if (!int.TryParse(parts[1], out bookingId) || !int.TryParse(parts[2], out eventId)) return false;

            var payload = string.Join('.', parts[0], parts[1], parts[2], parts[3]);
            var expected = Sign(payload);
            return CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(parts[4]));
        }

        private string Sign(string payload)
        {
            using var hmac = new HMACSHA256(_key);
            return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant()[..32];
        }
    }
}
