using Dapper;
using EventBookingManagementSystem.DBContext;

namespace EventBookingManagementSystem.Infrastructure.Security
{
    public sealed class CurrentUser
    {
        public int Id { get; set; }
        public string FullName { get; set; } = "";
        public string Email { get; set; } = "";
        public string Role { get; set; } = "Customer";
        public string? Phone { get; set; }
        public string? OrganizationName { get; set; }
        public Guid SessionId { get; set; }

        public bool IsInRole(params string[] roles) =>
            roles.Any(r => string.Equals(r, Role, StringComparison.OrdinalIgnoreCase));

        public bool IsOrganizer => IsInRole("Organizer");
        public bool IsAdmin => IsInRole("Admin");
    }

    public sealed record SessionResult(string Token, DateTime ExpiresAt, CurrentUser User);

    public class SessionService
    {
        private readonly DapperContext _context;

        public SessionService(DapperContext context) => _context = context;

        public async Task<SessionResult> CreateAsync(CurrentUser user, string? ip, string? userAgent)
        {
            var token = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))
                .Replace("+", "-").Replace("/", "_").TrimEnd('=');
            var hash = HashToken(token);
            var sessionId = Guid.NewGuid();
            var expiresAt = DateTime.UtcNow.AddHours(12);

            const string sql = @"
                INSERT INTO UserSessions (SessionId, UserId, TokenHash, CreatedAt, ExpiresAt, IpAddress, UserAgent)
                VALUES (@SessionId, @UserId, @TokenHash, GETDATE(), @ExpiresAt, @Ip, @UserAgent);";

            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(sql, new
            {
                SessionId = sessionId,
                UserId = user.Id,
                TokenHash = hash,
                ExpiresAt = expiresAt,
                Ip = ip,
                UserAgent = userAgent
            });

            var current = new CurrentUser
            {
                Id = user.Id,
                FullName = user.FullName,
                Email = user.Email,
                Role = user.Role,
                Phone = user.Phone,
                OrganizationName = user.OrganizationName,
                SessionId = sessionId
            };
            return new SessionResult(token, expiresAt, current);
        }

        public async Task<CurrentUser?> ResolveAsync(string token)
        {
            if (string.IsNullOrWhiteSpace(token)) return null;
            var hash = HashToken(token);

            const string sql = @"
                SELECT TOP 1 u.Id, u.FullName, u.Email, u.usertype AS Role, u.Phone, u.OrganizationName, s.SessionId
                FROM UserSessions s
                INNER JOIN userinfo u ON u.Id = s.UserId
                WHERE s.TokenHash = @TokenHash
                  AND s.RevokedAt IS NULL
                  AND s.ExpiresAt > GETDATE()
                  AND u.IsActive = 1;";

            using var connection = await _context.OpenAsync();
            return await connection.QueryFirstOrDefaultAsync<CurrentUser>(sql, new { TokenHash = hash });
        }

        public async Task RevokeAsync(Guid sessionId)
        {
            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(
                "UPDATE UserSessions SET RevokedAt = GETDATE() WHERE SessionId = @SessionId AND RevokedAt IS NULL",
                new { SessionId = sessionId });
        }

        public async Task RevokeAllAsync(int userId)
        {
            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(
                "UPDATE UserSessions SET RevokedAt = GETDATE() WHERE UserId = @UserId AND RevokedAt IS NULL",
                new { UserId = userId });
        }

        private static string HashToken(string token)
        {
            var bytes = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token));
            return Convert.ToHexString(bytes);
        }
    }
}
