using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    public class EventService
    {
        private readonly DapperContext _context;
        private readonly RefundPolicyService _refundPolicies;

        public EventService(DapperContext context, RefundPolicyService refundPolicies)
        {
            _context = context;
            _refundPolicies = refundPolicies;
        }

        private const string EventSelect = @"
            SELECT e.*, ISNULL(o.FullName, 'EventHub') AS OrganizerName,
                   ISNULL((SELECT COUNT(*) FROM Seats s WHERE s.EventId = e.EventId AND s.Status = 'Available'), 0) AS AvailableSeats,
                   e.TicketPrice AS MinPrice,
                   ISNULL((SELECT COUNT(*) FROM WaitlistEntries w WHERE w.EventId = e.EventId AND w.Status IN ('Waiting','Notified')), 0) AS WaitlistCount
            FROM Events e
            LEFT JOIN userinfo o ON o.Id = e.OrganizerId";

        public async Task<List<EventRow>> GetEventsAsync(string? search = null, string? status = null,
            int? organizerId = null, bool includeUnpublished = false, int limit = 200)
        {
            var where = new List<string> { "e.IsDeleted = 0" };
            if (!includeUnpublished) where.Add("e.Status IN ('Published','Postponed')");
            if (!string.IsNullOrWhiteSpace(status)) { where.Add("e.Status = @Status"); }
            if (organizerId.HasValue) where.Add("e.OrganizerId = @OrganizerId");
            if (!string.IsNullOrWhiteSpace(search))
                where.Add("(e.EventName LIKE @Search OR e.Location LIKE @Search OR e.Description LIKE @Search OR e.Category LIKE @Search)");

            var sql = $"{EventSelect} WHERE {string.Join(" AND ", where)} ORDER BY e.EventDate ASC";

            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<EventRow>(sql, new
            {
                Status = status,
                OrganizerId = organizerId,
                Search = $"%{search?.Trim()}%",
                Limit = Math.Clamp(limit, 1, 500)
            });
            return rows.Take(limit).ToList();
        }

        public async Task<EventRow?> GetEventAsync(int eventId, bool includeDeleted = false)
        {
            var sql = $"{EventSelect} WHERE e.EventId = @EventId" + (includeDeleted ? "" : " AND e.IsDeleted = 0");
            using var connection = await _context.OpenAsync();
            return await connection.QueryFirstOrDefaultAsync<EventRow>(sql, new { EventId = eventId });
        }

        public async Task<EventDetailDto?> GetEventDetailAsync(int eventId)
        {
            var row = await GetEventAsync(eventId);
            if (row is null) return null;

            var sections = await GetSectionsAsync(eventId, row.TicketPrice);
            var policy = await _refundPolicies.GetPolicyAsync(eventId);
            var available = sections.Sum(s => s.Available);
            var canBook = row.Status == "Published" && row.EventDate > DateTime.Now && available > 0;

            return new EventDetailDto(
                row.EventId, row.EventName, row.Description, row.Category, row.EventDate, row.EndDate,
                row.DoorsOpenAt, row.Location, row.Venue, row.Address, row.TicketPrice, row.PhotoPath,
                row.BannerPath, row.Status, row.TotalSeats, available, row.MaxSeatsPerBooking,
                row.ReservationHoldMinutes, row.WaitlistEnabled, row.CancellationDeadlineHours,
                row.OrganizerName, row.PostponedFromDate, sections, policy, row.WaitlistCount, canBook);
        }

        public async Task<List<SectionAvailabilityDto>> GetSectionsAsync(int eventId, decimal basePrice)
        {
            using var connection = await _context.OpenAsync();
            var rows = await connection.QueryAsync<SectionAvailabilityRow>(@"
                SELECT Section, MAX(PriceMultiplier) AS PriceMultiplier, COUNT(*) AS Total,
                       SUM(CASE WHEN Status = 'Available' THEN 1 ELSE 0 END) AS Available
                FROM Seats WHERE EventId = @EventId
                GROUP BY Section
                ORDER BY MIN(RowIndex)", new { EventId = eventId });

            return rows.Select(r => new SectionAvailabilityDto(
                r.Section, r.PriceMultiplier, r.Total, r.Available,
                Math.Round(basePrice * r.PriceMultiplier, 2))).ToList();
        }

        public static EventSummaryDto MapSummary(EventRow row) => new(
            row.EventId, row.EventName, row.Description, row.Category, row.EventDate, row.Location,
            row.Venue, row.TicketPrice, row.PhotoPath, row.Status, row.TotalSeats, row.AvailableSeats,
            row.MinPrice, row.OrganizerName, row.WaitlistEnabled, row.PostponedFromDate);

        /// <summary>Marks future published events whose date has passed as completed.</summary>
        public async Task CompletePastEventsAsync()
        {
            using var connection = await _context.OpenAsync();
            await connection.ExecuteAsync(@"
                UPDATE Events SET Status = 'Completed', UpdatedAt = GETDATE()
                WHERE Status = 'Published' AND EventDate < DATEADD(HOUR, -6, GETDATE()) AND IsDeleted = 0");
        }
    }
}
