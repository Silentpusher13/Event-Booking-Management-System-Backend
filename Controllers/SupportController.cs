using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Services
{
    public class SupportService
    {
        private readonly DapperContext _context;
        private readonly NotificationService _notifications;

        public SupportService(DapperContext context, NotificationService notifications)
        {
            _context = context;
            _notifications = notifications;
        }

        private const string Select = @"
            SELECT s.Id, s.UserId, u.FullName AS CustomerName, u.Email AS CustomerEmail, s.EventId,
                   e.EventName, s.Subject, s.Message, s.Status, s.Answer, s.CreatedAt, s.AnsweredAt
            FROM SupportTickets s
            INNER JOIN userinfo u ON u.Id = s.UserId
            LEFT JOIN Events e ON e.EventId = s.EventId";

        public async Task<SupportTicketDto> CreateAsync(int userId, SupportTicketRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Message))
                throw new ApiException("Subject and message are required.", 400, "INVALID_TICKET");

            using var connection = await _context.OpenAsync();
            var id = await connection.ExecuteScalarAsync<int>(@"
                INSERT INTO SupportTickets (UserId, EventId, Subject, Message, Status, CreatedAt)
                VALUES (@UserId, @EventId, @Subject, @Message, 'Open', GETDATE());
                SELECT CAST(SCOPE_IDENTITY() AS INT);",
                new { UserId = userId, request.EventId, request.Subject, request.Message });

            if (request.EventId.HasValue)
            {
                var organizerId = await connection.ExecuteScalarAsync<int?>(
                    "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { request.EventId });
                if (organizerId.HasValue)
                {
                    await _notifications.SendAsync(organizerId, request.EventId, null, new[] { "InApp", "Email" },
                        "New customer query", $"{request.Subject}: {request.Message}");
                }
            }

            return (await GetAsync(id))!;
        }

        public async Task<SupportTicketDto?> GetAsync(int id)
        {
            using var connection = await _context.OpenAsync();
            var row = await connection.QueryFirstOrDefaultAsync<SupportTicketRow>($"{Select} WHERE s.Id = @Id", new { Id = id });
            return row is null ? null : Map(row);
        }

        private static SupportTicketDto Map(SupportTicketRow r) => new(
            r.Id, r.UserId, r.CustomerName, r.CustomerEmail, r.EventId, r.EventName, r.Subject,
            r.Message, r.Status, r.Answer, r.CreatedAt, r.AnsweredAt);

        public async Task<List<SupportTicketDto>> GetMineAsync(int userId)
        {
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<SupportTicketRow>($"{Select} WHERE s.UserId = @UserId ORDER BY s.Id DESC",
                new { UserId = userId });
            return rows.Select(Map).ToList();
        }

        public async Task<List<SupportTicketDto>> GetForOrganizerAsync(CurrentUser organizer, int? eventId = null)
        {
            var where = new List<string>();
            if (eventId.HasValue) where.Add("s.EventId = @EventId");
            if (!organizer.IsAdmin) where.Add("(e.OrganizerId = @OrganizerId OR s.UserId = @OrganizerId)");

            var sql = $"{Select} {(where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "")} ORDER BY CASE s.Status WHEN 'Open' THEN 0 ELSE 1 END, s.Id DESC";
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<SupportTicketRow>(sql, new
            {
                OrganizerId = organizer.Id, EventId = eventId
            });
            return rows.Select(Map).ToList();
        }

        public async Task<SupportTicketDto> ReplyAsync(int ticketId, CurrentUser organizer, string answer)
        {
            if (string.IsNullOrWhiteSpace(answer))
                throw new ApiException("Answer cannot be empty.", 400, "INVALID_ANSWER");

            using var connection = await _context.OpenAsync();
            var ticketRow = await connection.QueryFirstOrDefaultAsync<SupportTicketRow>(
                $"{Select} WHERE s.Id = @Id", new { Id = ticketId })
                ?? throw new ApiException("Ticket not found.", 404, "TICKET_NOT_FOUND");
            var ticket = Map(ticketRow);

            if (!organizer.IsAdmin && ticket.EventId.HasValue)
            {
                var eventOrganizer = await connection.ExecuteScalarAsync<int?>(
                    "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { ticket.EventId });
                if (eventOrganizer != organizer.Id)
                    throw new ApiException("You can only answer queries for your own events.", 403, "FORBIDDEN");
            }

            await connection.ExecuteAsync(@"
                UPDATE SupportTickets SET Answer = @Answer, AnsweredBy = @By, AnsweredAt = GETDATE(), Status = 'Answered'
                WHERE Id = @Id;", new { Answer = answer, By = organizer.Id, Id = ticketId });

            await _notifications.SendAsync(ticket.UserId, ticket.EventId, null, new[] { "InApp", "Email" },
                $"Re: {ticket.Subject}", answer);

            return (await GetAsync(ticketId))!;
        }
    }

    [ApiController]
    [Route("api/support")]
    [RequireAuth]
    public class SupportController : ControllerBase
    {
        private readonly SupportService _support;

        public SupportController(SupportService support) => _support = support;

        [HttpPost]
        public async Task<IActionResult> Create([FromBody] SupportTicketRequest request)
        {
            var user = HttpContext.RequireUser();
            return StatusCode(StatusCodes.Status201Created, await _support.CreateAsync(user.Id, request));
        }

        [HttpGet("my")]
        public async Task<IActionResult> Mine()
        {
            var user = HttpContext.RequireUser();
            return Ok(await _support.GetMineAsync(user.Id));
        }
    }
}
