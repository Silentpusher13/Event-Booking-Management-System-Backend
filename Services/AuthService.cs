using System.Text.RegularExpressions;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using Microsoft.Data.SqlClient;

namespace EventBookingManagementSystem.Services
{
    public class AuthService
    {
        private static readonly Regex EmailPattern =
            new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.Compiled);

        private readonly DapperContext _context;
        private readonly SessionService _sessions;

        public AuthService(DapperContext context, SessionService sessions)
        {
            _context = context;
            _sessions = sessions;
        }

        public async Task<AuthResponse> LoginAsync(LoginRequest request, string? ip, string? userAgent)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                throw new ApiException("Email and password are required.", 400, "INVALID_CREDENTIALS");

            using var connection = await _context.OpenAsync();
            var user = await connection.QueryFirstOrDefaultAsync<UserRow>(@"
                SELECT Id, FullName, Email, Password, usertype, Phone, OrganizationName, IsActive
                FROM userinfo WHERE Email = @Email;", new { Email = request.Email.Trim() });

            if (user is null || !PasswordHasher.Verify(user.Password, request.Password, out var needsUpgrade))
                throw new ApiException("Invalid email or password.", 401, "INVALID_CREDENTIALS");

            if (!user.IsActive)
                throw new ApiException("This account has been suspended. Contact the administrator.", 403, "ACCOUNT_SUSPENDED");

            if (needsUpgrade)
            {
                await connection.ExecuteAsync("UPDATE userinfo SET Password = @Password WHERE Id = @Id",
                    new { Password = PasswordHasher.Hash(request.Password), user.Id });
            }

            var role = NormalizeRole(user.usertype);
            var current = ToCurrentUser(user, role);
            var session = await _sessions.CreateAsync(current, ip, userAgent);

            return new AuthResponse(session.Token, session.ExpiresAt, ToDto(user, role));
        }

        public async Task<AuthResponse> RegisterAsync(RegisterRequest request, string? ip, string? userAgent)
        {
            if (string.IsNullOrWhiteSpace(request.FullName) || request.FullName.Trim().Length < 2)
                throw new ApiException("Please enter your full name.", 400, "INVALID_NAME");
            if (string.IsNullOrWhiteSpace(request.Email) || !EmailPattern.IsMatch(request.Email.Trim()))
                throw new ApiException("Please enter a valid email address.", 400, "INVALID_EMAIL");
            if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8 ||
                !request.Password.Any(char.IsLetter) || !request.Password.Any(char.IsDigit))
                throw new ApiException("Password must be at least 8 characters and include letters and numbers.",
                    400, "WEAK_PASSWORD");
            if (request.Password != request.ConfirmPassword)
                throw new ApiException("Password and confirmation do not match.", 400, "PASSWORD_MISMATCH");

            var role = string.IsNullOrWhiteSpace(request.Role) ? "Customer" : request.Role.Trim();
            if (role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
                throw new ApiException("Administrator accounts cannot be self-registered.", 403, "ROLE_NOT_ALLOWED");
            role = role.Equals("Organizer", StringComparison.OrdinalIgnoreCase) ? "Organizer" : "Customer";

            if (!string.IsNullOrWhiteSpace(request.Phone) &&
                !Regex.IsMatch(request.Phone.Trim(), @"^01[3-9]\d{8}$"))
                throw new ApiException("Please enter a valid 11-digit Bangladeshi mobile number.", 400, "INVALID_PHONE");

            using var connection = await _context.OpenAsync();
            var exists = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM userinfo WHERE Email = @Email", new { Email = request.Email.Trim() });
            if (exists > 0) throw new ApiException("An account with this email already exists.", 409, "EMAIL_EXISTS");

            var id = await connection.ExecuteScalarAsync<int>(@"
                INSERT INTO userinfo (FullName, Email, Password, ConfirmPassword, usertype, Phone, OrganizationName, IsActive, CreatedAt)
                VALUES (@FullName, @Email, @Password, @Password, @Role, @Phone, @Organization, 1, GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new
                {
                    FullName = request.FullName.Trim(),
                    Email = request.Email.Trim().ToLowerInvariant(),
                    Password = PasswordHasher.Hash(request.Password),
                    Role = role,
                    Phone = string.IsNullOrWhiteSpace(request.Phone) ? null : request.Phone.Trim(),
                    Organization = role == "Organizer" ? request.OrganizationName?.Trim() : null
                });

            var user = await GetByIdAsync(id)
                ?? throw new ApiException("Account was created but could not be loaded.", 500, "READ_FAILED");

            var session = await _sessions.CreateAsync(user, ip, userAgent);
            return new AuthResponse(session.Token, session.ExpiresAt, ToDto(user));
        }

        public async Task<CurrentUser?> GetByIdAsync(int userId)
        {
            using var connection = await _context.OpenAsync();
            var row = await connection.QueryFirstOrDefaultAsync<UserRow>(@"
                SELECT Id, FullName, Email, Password, usertype, Phone, OrganizationName, IsActive
                FROM userinfo WHERE Id = @Id;", new { Id = userId });
            if (row is null || !row.IsActive) return null;
            return ToCurrentUser(row, NormalizeRole(row.usertype));
        }

        public async Task<UserDto?> GetDtoAsync(int userId)
        {
            var user = await GetByIdAsync(userId);
            return user is null ? null : new UserDto(user.Id, user.FullName, user.Email, user.Role, user.Phone, user.OrganizationName);
        }

        public static string NormalizeRole(string? usertype)
        {
            var value = (usertype ?? "").Trim();
            if (value.Equals("admin", StringComparison.OrdinalIgnoreCase)) return "Admin";
            if (value.Equals("organizer", StringComparison.OrdinalIgnoreCase)) return "Organizer";
            return "Customer";
        }

        private static CurrentUser ToCurrentUser(UserRow user, string role) => new()
        {
            Id = user.Id,
            FullName = user.FullName,
            Email = user.Email,
            Role = role,
            Phone = user.Phone,
            OrganizationName = user.OrganizationName
        };

        private static UserDto ToDto(UserRow user, string role) =>
            new(user.Id, user.FullName, user.Email, role, user.Phone, user.OrganizationName);

        private static UserDto ToDto(CurrentUser user) =>
            new(user.Id, user.FullName, user.Email, user.Role, user.Phone, user.OrganizationName);

        private class UserRow
        {
            public int Id { get; set; }
            public string FullName { get; set; } = "";
            public string Email { get; set; } = "";
            public string Password { get; set; } = "";
            public string? usertype { get; set; }
            public string? Phone { get; set; }
            public string? OrganizationName { get; set; }
            public bool IsActive { get; set; }
        }
    }
}
