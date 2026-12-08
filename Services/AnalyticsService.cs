using System.Data;
using System.Globalization;
using System.Text;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    public class AnalyticsService
    {
        private readonly DapperContext _context;
        private readonly EventService _events;

        public AnalyticsService(DapperContext context, EventService events)
        {
            _context = context;
            _events = events;
        }

        private class DashboardAggregate
        {
            public int TotalEvents { get; set; }
            public int PublishedEvents { get; set; }
            public int TotalCapacity { get; set; }
            public int TicketsSold { get; set; }
            public decimal Revenue { get; set; }
            public int PendingBookings { get; set; }
            public int ConfirmedBookings { get; set; }
            public int TotalBookings { get; set; }
            public int CancelledBookings { get; set; }
            public int PendingCancellations { get; set; }
            public int PendingRefunds { get; set; }
            public decimal PendingRefundAmount { get; set; }
            public decimal RefundedAmount { get; set; }
            public int WaitlistCount { get; set; }
        }

        public async Task<OrganizerDashboardDto> GetDashboardAsync(CurrentUser user)
        {
            var organizerId = user.IsAdmin ? null : (int?)user.Id;

            using var connection = await _context.OpenAsync();

            var aggregate = await connection.QueryFirstAsync<DashboardAggregate>(@"
                SELECT
                    (SELECT COUNT(*) FROM Events e WHERE e.IsDeleted = 0 AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)) AS TotalEvents,
                    (SELECT COUNT(*) FROM Events e WHERE e.IsDeleted = 0 AND e.Status = 'Published' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)) AS PublishedEvents,
                    ISNULL((SELECT SUM(e.TotalSeats) FROM Events e WHERE e.IsDeleted = 0 AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS TotalCapacity,
                    ISNULL((SELECT SUM(b.NumberOfSeats) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE b.Status = 'Confirmed' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS TicketsSold,
                    ISNULL((SELECT SUM(b.AmountPaid) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE b.Status IN ('Confirmed','Refunded') AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS Revenue,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE b.Status IN ('PendingApproval','PendingPayment') AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS PendingBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE b.Status = 'Confirmed' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS ConfirmedBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS TotalBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b INNER JOIN Events e ON e.EventId = b.EventId
                            WHERE b.Status IN ('Cancelled','Refunded') AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS CancelledBookings,
                    ISNULL((SELECT COUNT(*) FROM CancellationRequests cr INNER JOIN Events e ON e.EventId = cr.EventId
                            WHERE cr.Status = 'Pending' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS PendingCancellations,
                    ISNULL((SELECT COUNT(*) FROM Refunds r INNER JOIN Events e ON e.EventId = r.EventId
                            WHERE r.Status IN ('Pending','Approved','Processing') AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS PendingRefunds,
                    ISNULL((SELECT SUM(r.RefundAmount) FROM Refunds r INNER JOIN Events e ON e.EventId = r.EventId
                            WHERE r.Status IN ('Pending','Approved','Processing') AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS PendingRefundAmount,
                    ISNULL((SELECT SUM(r.RefundAmount) FROM Refunds r INNER JOIN Events e ON e.EventId = r.EventId
                            WHERE r.Status = 'Processed' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS RefundedAmount,
                    ISNULL((SELECT COUNT(*) FROM WaitlistEntries w INNER JOIN Events e ON e.EventId = w.EventId
                            WHERE w.Status = 'Waiting' AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)), 0) AS WaitlistCount;",
                new { OrganizerId = organizerId });

            var trend = await GetTrendAsync(connection, organizerId, null, 14);
            var upcoming = await _events.GetEventsAsync(organizerId: organizerId, includeUnpublished: false, limit: 5);

            var occupancy = aggregate.TotalCapacity == 0
                ? 0
                : Math.Round(aggregate.TicketsSold * 100m / aggregate.TotalCapacity, 1);
            var cancellationRate = aggregate.TotalBookings == 0
                ? 0
                : Math.Round(aggregate.CancelledBookings * 100m / aggregate.TotalBookings, 1);

            return new OrganizerDashboardDto(
                aggregate.TotalEvents, aggregate.PublishedEvents, aggregate.TicketsSold, aggregate.Revenue,
                aggregate.PendingBookings, aggregate.PendingCancellations, aggregate.PendingRefunds,
                aggregate.WaitlistCount, occupancy, cancellationRate, aggregate.RefundedAmount,
                upcoming.Select(EventService.MapSummary).ToList(), trend);
        }

        public async Task<EventAnalyticsDto> GetEventAnalyticsAsync(int eventId, CurrentUser user)
        {
            using var connection = await _context.OpenAsync();
            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");

            if (!user.IsAdmin && eventRow.OrganizerId != user.Id)
                throw new ApiException("You can only view analytics for your own events.", 403, "FORBIDDEN");

            var stats = await connection.QueryFirstAsync<EventStats>(@"
                SELECT
                    ISNULL((SELECT SUM(b.NumberOfSeats) FROM EventBooking b WHERE b.EventId = @EventId AND b.Status = 'Confirmed'), 0) AS TicketsSold,
                    ISNULL((SELECT SUM(b.AmountPaid) FROM EventBooking b WHERE b.EventId = @EventId AND b.Status IN ('Confirmed','Refunded')), 0) AS GrossRevenue,
                    ISNULL((SELECT SUM(r.RefundAmount) FROM Refunds r WHERE r.EventId = @EventId AND r.Status = 'Processed'), 0) AS RefundedAmount,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b WHERE b.EventId = @EventId AND b.Status = 'Confirmed'), 0) AS ConfirmedBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b WHERE b.EventId = @EventId AND b.Status IN ('PendingPayment','PendingApproval')), 0) AS PendingBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b WHERE b.EventId = @EventId AND b.Status IN ('Cancelled','Refunded')), 0) AS CancelledBookings,
                    ISNULL((SELECT COUNT(*) FROM EventBooking b WHERE b.EventId = @EventId AND b.CheckedInAt IS NOT NULL), 0) AS CheckedIn,
                    ISNULL((SELECT COUNT(*) FROM WaitlistEntries w WHERE w.EventId = @EventId AND w.Status = 'Waiting'), 0) AS WaitlistWaiting,
                    ISNULL((SELECT COUNT(*) FROM WaitlistEntries w WHERE w.EventId = @EventId AND w.Status = 'Notified'), 0) AS WaitlistNotified,
                    ISNULL((SELECT COUNT(*) FROM Seats s WHERE s.EventId = @EventId AND s.Status = 'Available'), 0) AS AvailableSeats;",
                new { EventId = eventId });

            var trend = await GetTrendAsync(connection, null, eventId, 14);
            var policy = await connection.QueryFirstOrDefaultAsync<int?>(
                "SELECT RefundPolicyId FROM Events WHERE EventId = @EventId", new { EventId = eventId });
            var refundPolicy = await GetPolicyTiersAsync(connection, eventId);

            var totalBookings = stats.ConfirmedBookings + stats.CancelledBookings + stats.PendingBookings;
            var occupancy = eventRow.TotalSeats == 0
                ? 0
                : Math.Round(stats.TicketsSold * 100m / eventRow.TotalSeats, 1);
            var cancellationRate = totalBookings == 0
                ? 0
                : Math.Round(stats.CancelledBookings * 100m / totalBookings, 1);
            var attendanceRate = stats.ConfirmedBookings == 0
                ? 0
                : Math.Round(stats.CheckedIn * 100m / stats.ConfirmedBookings, 1);

            return new EventAnalyticsDto(
                eventRow.EventId, eventRow.EventName, eventRow.EventDate, eventRow.Status, eventRow.TotalSeats,
                stats.TicketsSold, stats.AvailableSeats, occupancy, stats.GrossRevenue,
                stats.GrossRevenue - stats.RefundedAmount, stats.RefundedAmount, stats.ConfirmedBookings,
                stats.PendingBookings, stats.CancelledBookings, cancellationRate, stats.CheckedIn, attendanceRate,
                stats.WaitlistWaiting, stats.WaitlistNotified, trend, refundPolicy);
        }

        private class EventStats
        {
            public int TicketsSold { get; set; }
            public decimal GrossRevenue { get; set; }
            public decimal RefundedAmount { get; set; }
            public int ConfirmedBookings { get; set; }
            public int PendingBookings { get; set; }
            public int CancelledBookings { get; set; }
            public int CheckedIn { get; set; }
            public int WaitlistWaiting { get; set; }
            public int WaitlistNotified { get; set; }
            public int AvailableSeats { get; set; }
        }

        private class TrendRow
        {
            public DateTime Date { get; set; }
            public int Bookings { get; set; }
            public int Tickets { get; set; }
            public decimal Revenue { get; set; }
        }

        private static async Task<List<BookingTrendPointDto>> GetTrendAsync(IDbConnection connection,
            int? organizerId, int? eventId, int days)
        {
            var rows = (await connection.QueryAsync<TrendRow>(@"
                SELECT CAST(b.BookingDate AS DATE) AS Date, COUNT(*) AS Bookings,
                       SUM(b.NumberOfSeats) AS Tickets, SUM(b.AmountPaid) AS Revenue
                FROM EventBooking b
                INNER JOIN Events e ON e.EventId = b.EventId
                WHERE b.BookingDate >= DATEADD(DAY, -@Days, CAST(GETDATE() AS DATE))
                  AND b.Status IN ('Confirmed','Refunded')
                  AND (@OrganizerId IS NULL OR e.OrganizerId = @OrganizerId)
                  AND (@EventId IS NULL OR b.EventId = @EventId)
                GROUP BY CAST(b.BookingDate AS DATE)
                ORDER BY CAST(b.BookingDate AS DATE);",
                new { Days = days - 1, OrganizerId = organizerId, EventId = eventId })).ToList();

            var byDate = rows.ToDictionary(r => r.Date.Date);
            var result = new List<BookingTrendPointDto>();
            var today = DateTime.Today;

            for (var i = days - 1; i >= 0; i--)
            {
                var date = today.AddDays(-i);
                var row = byDate.TryGetValue(date, out var found) ? found : null;
                result.Add(new BookingTrendPointDto(date.ToString("yyyy-MM-dd"),
                    row?.Bookings ?? 0, row?.Tickets ?? 0, row?.Revenue ?? 0));
            }

            return result;
        }

        private static async Task<List<RefundTierDto>> GetPolicyTiersAsync(IDbConnection connection, int eventId)
        {
            var rows = await connection.QueryAsync<RefundTierRow>(@"
                SELECT t.MinHoursBeforeEvent, t.RefundPercent
                FROM RefundPolicyTiers t
                INNER JOIN RefundPolicies p ON p.PolicyId = t.PolicyId
                WHERE p.IsActive = 1 AND (p.EventId = @EventId OR p.EventId IS NULL)
                  AND p.PolicyId = (SELECT TOP 1 PolicyId FROM RefundPolicies
                                    WHERE IsActive = 1 AND (EventId = @EventId OR EventId IS NULL)
                                    ORDER BY CASE WHEN EventId = @EventId THEN 0 ELSE 1 END, PolicyId DESC)
                ORDER BY t.MinHoursBeforeEvent DESC;", new { EventId = eventId });

            return rows.Select(r => new RefundTierDto(r.MinHoursBeforeEvent, r.RefundPercent)).ToList();
        }

        /* ------------------------------- exports ---------------------------- */

        public async Task<string> ExportEventsCsvAsync(CurrentUser user)
        {
            var rows = await _events.GetEventsAsync(organizerId: user.IsAdmin ? null : user.Id,
                includeUnpublished: true, limit: 1000);

            var csv = new StringBuilder();
            csv.AppendLine("EventId,Event,Status,Date,Location,Seats,Available,TicketPrice,Organizer");
            foreach (var e in rows)
            {
                csv.AppendLine(string.Join(",",
                    e.EventId, Csv(e.EventName), e.Status, e.EventDate.ToString("yyyy-MM-dd HH:mm"),
                    Csv(e.Location), e.TotalSeats, e.AvailableSeats,
                    e.TicketPrice.ToString(CultureInfo.InvariantCulture), Csv(e.OrganizerName)));
            }

            return csv.ToString();
        }

        public async Task<string> ExportBookingsCsvAsync(int eventId, CurrentUser user)
        {
            using var connection = await _context.OpenAsync();
            await EnsureEventAccessAsync(connection, eventId, user);

            var rows = await connection.QueryAsync(@"
                SELECT b.BookingCode, u.FullName, u.Email, u.Phone, b.NumberOfSeats, b.SeatList, b.Status,
                       b.TotalAmount, b.AmountPaid, b.AmountDue, b.BookingDate, b.CheckedInAt, b.TicketCode
                FROM EventBooking b
                INNER JOIN userinfo u ON u.Id = b.UserId
                WHERE b.EventId = @EventId
                ORDER BY b.Id;", new { EventId = eventId });

            var csv = new StringBuilder();
            csv.AppendLine("BookingCode,Customer,Email,Phone,Seats,SeatList,Status,Total,Paid,Due,BookedAt,CheckedInAt,TicketCode");
            foreach (var r in rows)
            {
                var d = (IDictionary<string, object>)r;
                csv.AppendLine(string.Join(",",
                    d["BookingCode"], Csv(d["FullName"]?.ToString()), Csv(d["Email"]?.ToString()),
                    Csv(d["Phone"]?.ToString()), d["NumberOfSeats"], Csv(d["SeatList"]?.ToString()),
                    d["Status"], d["TotalAmount"], d["AmountPaid"], d["AmountDue"],
                    Convert.ToDateTime(d["BookingDate"]).ToString("yyyy-MM-dd HH:mm"),
                    d["CheckedInAt"] is null ? "" : Convert.ToDateTime(d["CheckedInAt"]).ToString("yyyy-MM-dd HH:mm"),
                    d["TicketCode"]));
            }

            return csv.ToString();
        }

        public async Task<string> ExportAttendanceCsvAsync(int eventId, CurrentUser user)
        {
            using var connection = await _context.OpenAsync();
            await EnsureEventAccessAsync(connection, eventId, user);

            var rows = await connection.QueryAsync(@"
                SELECT b.BookingCode, u.FullName, u.Email, b.NumberOfSeats, b.SeatList, b.CheckedInAt, b.CheckedInGate
                FROM EventBooking b
                INNER JOIN userinfo u ON u.Id = b.UserId
                WHERE b.EventId = @EventId AND b.Status = 'Confirmed'
                ORDER BY CASE WHEN b.CheckedInAt IS NULL THEN 1 ELSE 0 END, b.CheckedInAt, b.BookingCode;",
                new { EventId = eventId });

            var csv = new StringBuilder();
            csv.AppendLine("BookingCode,Customer,Email,Seats,SeatList,CheckedIn,CheckedInAt,Gate");
            foreach (var r in rows)
            {
                var d = (IDictionary<string, object>)r;
                csv.AppendLine(string.Join(",",
                    d["BookingCode"], Csv(d["FullName"]?.ToString()), Csv(d["Email"]?.ToString()),
                    d["NumberOfSeats"], Csv(d["SeatList"]?.ToString()),
                    d["CheckedInAt"] is null ? "No" : "Yes",
                    d["CheckedInAt"] is null ? "" : Convert.ToDateTime(d["CheckedInAt"]).ToString("yyyy-MM-dd HH:mm"),
                    Csv(d["CheckedInGate"]?.ToString())));
            }

            return csv.ToString();
        }

        private static async Task EnsureEventAccessAsync(IDbConnection connection, int eventId, CurrentUser user)
        {
            var organizerId = await connection.ExecuteScalarAsync<int?>(
                "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { EventId = eventId });
            if (organizerId is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            if (!user.IsAdmin && organizerId != user.Id)
                throw new ApiException("You can only export data for your own events.", 403, "FORBIDDEN");
        }

        public static string Csv(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
