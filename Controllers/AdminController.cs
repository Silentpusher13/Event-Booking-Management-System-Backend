using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Services
{
    public class AdminService
    {
        private readonly DapperContext _context;
        private readonly SessionService _sessions;

        public AdminService(DapperContext context, SessionService sessions)
        {
            _context = context;
            _sessions = sessions;
        }

        public async Task<List<AdminUserDto>> GetUsersAsync(string? role = null, string? search = null)
        {
            var where = new List<string> { "1 = 1" };
            if (!string.IsNullOrWhiteSpace(role)) where.Add("u.usertype = @Role");
            if (!string.IsNullOrWhiteSpace(search))
                where.Add("(u.FullName LIKE @Search OR u.Email LIKE @Search OR u.Phone LIKE @Search)");

            var sql = $@"
                SELECT u.Id, u.FullName, u.Email, u.usertype AS Role, u.Phone, u.OrganizationName,
                       u.IsActive, u.CreatedAt,
                       (SELECT COUNT(*) FROM Events e WHERE e.OrganizerId = u.Id AND e.IsDeleted = 0) AS Events,
                       (SELECT COUNT(*) FROM EventBooking b WHERE b.UserId = u.Id) AS Bookings
                FROM userinfo u
                WHERE {string.Join(" AND ", where)}
                ORDER BY CASE u.usertype WHEN 'Admin' THEN 0 WHEN 'Organizer' THEN 1 ELSE 2 END, u.Id;";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<AdminUserRow>(sql, new
            {
                Role = role, Search = $"%{search?.Trim()}%"
            });
            return rows.Select(MapUser).ToList();
        }

        public async Task<AdminUserDto> ChangeRoleAsync(int userId, string role, CurrentUser actor)
        {
            role = MasterRole(role);
            using var connection = await _context.OpenAsync();
            var exists = await connection.ExecuteScalarAsync<int?>("SELECT Id FROM userinfo WHERE Id = @Id", new { Id = userId });
            if (exists is null) throw new ApiException("User not found.", 404, "USER_NOT_FOUND");
            if (userId == actor.Id && !role.Equals("Admin", StringComparison.OrdinalIgnoreCase))
                throw new ApiException("You cannot remove your own administrator role.", 409, "SELF_DEMOTION");

            await connection.ExecuteAsync("UPDATE userinfo SET usertype = @Role WHERE Id = @Id", new { Role = role, Id = userId });

            if (!role.Equals("Organizer", StringComparison.OrdinalIgnoreCase) && userId != actor.Id)
            {
                await connection.ExecuteAsync(@"
                    UPDATE Events SET Status = 'Unpublished', UpdatedAt = GETDATE()
                    WHERE OrganizerId = @Id AND Status = 'Published';", new { Id = userId });
            }

            await BookingService.AuditAsync(connection, null, actor.Id, "USER_ROLE_CHANGED", "User",
                userId.ToString(), $"New role: {role}");
            return (await GetUsersAsync()).First(u => u.Id == userId);
        }

        public async Task<AdminUserDto> SetActiveAsync(int userId, bool isActive, CurrentUser actor)
        {
            using var connection = await _context.OpenAsync();
            if (userId == actor.Id && !isActive)
                throw new ApiException("You cannot suspend your own account.", 409, "SELF_SUSPEND");

            var rows = await connection.ExecuteAsync("UPDATE userinfo SET IsActive = @IsActive WHERE Id = @Id",
                new { IsActive = isActive, Id = userId });
            if (rows == 0) throw new ApiException("User not found.", 404, "USER_NOT_FOUND");

            if (!isActive) await _sessions.RevokeAllAsync(userId);

            await BookingService.AuditAsync(connection, null, actor.Id, isActive ? "USER_ACTIVATED" : "USER_SUSPENDED",
                "User", userId.ToString(), null);

            return (await GetUsersAsync()).First(u => u.Id == userId);
        }

        public async Task<AdminStatsDto> GetStatsAsync()
        {
            using var connection = await _context.OpenAsync();
            return await connection.QueryFirstAsync<AdminStatsDto>(@"
                SELECT
                    (SELECT COUNT(*) FROM userinfo) AS TotalUsers,
                    (SELECT COUNT(*) FROM userinfo WHERE usertype = 'Customer') AS Customers,
                    (SELECT COUNT(*) FROM userinfo WHERE usertype = 'Organizer') AS Organizers,
                    (SELECT COUNT(*) FROM userinfo WHERE usertype = 'Admin') AS Admins,
                    (SELECT COUNT(*) FROM Events WHERE IsDeleted = 0) AS TotalEvents,
                    (SELECT COUNT(*) FROM Events WHERE Status = 'Published' AND IsDeleted = 0) AS PublishedEvents,
                    (SELECT COUNT(*) FROM EventBooking) AS TotalBookings,
                    (SELECT COUNT(*) FROM EventBooking WHERE Status = 'Confirmed') AS ConfirmedBookings,
                    ISNULL((SELECT SUM(AmountPaid) FROM EventBooking WHERE Status IN ('Confirmed','Refunded')), 0) AS GrossRevenue,
                    (SELECT COUNT(*) FROM Refunds WHERE Status IN ('Pending','Approved','Processing')) AS PendingRefunds,
                    ISNULL((SELECT SUM(RefundAmount) FROM Refunds WHERE Status IN ('Pending','Approved','Processing')), 0) AS PendingRefundAmount,
                    ISNULL((SELECT SUM(RefundAmount) FROM Refunds WHERE Status = 'Processed'), 0) AS ProcessedRefundAmount,
                    (SELECT COUNT(*) FROM WaitlistEntries WHERE Status IN ('Waiting','Notified')) AS WaitlistEntries;");
        }

        public async Task<List<AuditRow>> GetAuditAsync(int limit = 100)
        {
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<AuditRow>(@"
                SELECT TOP (@Limit) a.Id, a.Action, a.Entity, a.EntityId, a.Details, a.CreatedAt,
                       ISNULL(u.FullName, 'system') AS Actor
                FROM AuditLog a LEFT JOIN userinfo u ON u.Id = a.UserId
                ORDER BY a.Id DESC;", new { Limit = Math.Clamp(limit, 1, 500) });
            return rows.ToList();
        }

        private static AdminUserDto MapUser(AdminUserRow r) => new(
            r.Id, r.FullName, r.Email, r.Role, r.Phone, r.OrganizationName, r.IsActive, r.CreatedAt,
            r.Events, r.Bookings);

        private static string MasterRole(string role)
        {
            return (role ?? "").Trim().ToLowerInvariant() switch
            {
                "admin" => "Admin",
                "organizer" => "Organizer",
                "customer" => "Customer",
                _ => throw new ApiException("Role must be Admin, Organizer or Customer.", 400, "INVALID_ROLE")
            };
        }
    }

    [ApiController]
    [Route("api/admin")]
    [RequireAuth("Admin")]
    public class AdminController : ControllerBase
    {
        private readonly AdminService _admin;
        private readonly OrganizerEventService _events;
        private readonly AnalyticsService _analytics;

        public AdminController(AdminService admin, OrganizerEventService events, AnalyticsService analytics)
        {
            _admin = admin;
            _events = events;
            _analytics = analytics;
        }

        [HttpGet("users")]
        public async Task<IActionResult> Users([FromQuery] string? role, [FromQuery] string? search) =>
            Ok(await _admin.GetUsersAsync(role, search));

        [HttpPut("users/{id:int}/role")]
        public async Task<IActionResult> ChangeRole(int id, [FromBody] RoleChangeRequest request)
        {
            return Ok(await _admin.ChangeRoleAsync(id, request.Role, HttpContext.RequireUser()));
        }

        [HttpPut("users/{id:int}/status")]
        public async Task<IActionResult> ChangeStatus(int id, [FromBody] StatusChangeRequest request)
        {
            return Ok(await _admin.SetActiveAsync(id, request.IsActive, HttpContext.RequireUser()));
        }

        [HttpGet("organizers")]
        public async Task<IActionResult> Organizers() => Ok(await _admin.GetUsersAsync("Organizer"));

        [HttpGet("stats")]
        public async Task<IActionResult> Stats() => Ok(await _admin.GetStatsAsync());

        [HttpGet("audit")]
        public async Task<IActionResult> Audit([FromQuery] int limit = 100) => Ok(await _admin.GetAuditAsync(limit));

        [HttpGet("events")]
        public async Task<IActionResult> Events()
        {
            var rows = await _events.GetMineAsync(HttpContext.RequireUser());
            return Ok(rows);
        }

        [HttpDelete("events/{id:int}")]
        public async Task<IActionResult> DeleteEvent(int id, [FromQuery] bool force = true)
        {
            return Ok(await _events.DeleteAsync(id, HttpContext.RequireUser(), force));
        }

        [HttpPost("events/{id:int}/cancel")]
        public async Task<IActionResult> CancelEvent(int id, [FromBody] EventCancelRequest request)
        {
            return Ok(await _events.CancelAsync(id, HttpContext.RequireUser(), request.Reason));
        }

        [HttpGet("events/{id:int}/analytics")]
        public async Task<IActionResult> EventAnalytics(int id) =>
            Ok(await _analytics.GetEventAnalyticsAsync(id, HttpContext.RequireUser()));
    }
}
