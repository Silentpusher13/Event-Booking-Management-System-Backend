using System.Data;
using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;

namespace EventBookingManagementSystem.Services
{
    /// <summary>
    /// QR check-in. The ticket payload is HMAC-signed, so a typed or forged code is rejected
    /// before any database lookup. Attendance is recorded once per booking; every additional scan
    /// returns DUPLICATE and is written to the scan log (useful evidence at the gate).
    /// </summary>
    public class CheckInService
    {
        private readonly DapperContext _context;
        private readonly TicketCodeService _tickets;

        public CheckInService(DapperContext context, TicketCodeService tickets)
        {
            _context = context;
            _tickets = tickets;
        }

        public async Task<ScanResultDto> ScanAsync(CurrentUser scanner, ScanRequest request)
        {
            var scannedAt = DateTime.Now;
            var code = request.TicketCode?.Trim() ?? "";

            if (string.IsNullOrWhiteSpace(code))
                return await RecordAsync(scanner.Id, null, null, request.Gate, "Invalid", "No ticket code supplied.", scannedAt, code);

            if (!_tickets.TryParse(code, out var bookingId, out var ticketEventId))
                return await RecordAsync(scanner.Id, null, null, request.Gate, "Invalid", "This is not a valid ticket signature.", scannedAt, code);

            using var connection = await _context.OpenAsync();
            var booking = await connection.QueryFirstOrDefaultAsync<BookingRow>(@"
                SELECT b.*, e.EventName, e.OrganizerId, e.EventDate, e.Location AS EventLocation,
                       u.FullName AS CustomerName, u.Email AS CustomerEmail, u.Phone AS CustomerPhone
                FROM EventBooking b
                INNER JOIN Events e ON e.EventId = b.EventId
                INNER JOIN userinfo u ON u.Id = b.UserId
                WHERE b.Id = @Id", new { Id = bookingId });

            if (booking is null)
                return await RecordAsync(scanner.Id, bookingId, ticketEventId, request.Gate, "Invalid",
                    "Ticket does not exist.", scannedAt, code);

            if (!scanner.IsAdmin && booking.OrganizerId != scanner.Id)
                throw new ApiException("This ticket belongs to another organizer's event.", 403, "FORBIDDEN");

            if (request.EventId.HasValue && request.EventId.Value != booking.EventId)
                return await RecordAsync(scanner.Id, booking.Id, booking.EventId, request.Gate, "WrongEvent",
                    $"Ticket is for a different event ({booking.EventName}).", scannedAt, code);

            if (booking.Status == "Cancelled" || booking.Status == "Refunded" || booking.Status == "Expired")
                return await RecordAsync(scanner.Id, booking.Id, booking.EventId, request.Gate, "Cancelled",
                    $"This booking is {booking.Status.ToLowerInvariant()}.", scannedAt, code);

            if (booking.Status != "Confirmed")
                return await RecordAsync(scanner.Id, booking.Id, booking.EventId, request.Gate, "Invalid",
                    $"This booking is not confirmed ({booking.Status}).", scannedAt, code);

            if (booking.CheckedInAt.HasValue)
                return await RecordAsync(scanner.Id, booking.Id, booking.EventId, request.Gate, "Duplicate",
                    $"Ticket already scanned at {booking.CheckedInAt:hh:mm tt} ({booking.CheckedInGate ?? "unknown gate"}).",
                    scannedAt, code);

            var affected = await connection.ExecuteAsync(@"
                UPDATE EventBooking SET CheckedInAt = GETDATE(), CheckedInGate = @Gate
                WHERE Id = @Id AND CheckedInAt IS NULL;",
                new { Gate = request.Gate, Id = booking.Id });

            if (affected == 0)
                return await RecordAsync(scanner.Id, booking.Id, booking.EventId, request.Gate, "Duplicate",
                    "Ticket was scanned by another gate at the same moment.", scannedAt, code);

            await RecordScanAsync(connection, scanner.Id, booking.Id, booking.EventId, request.Gate,
                "Valid", $"Checked in {booking.NumberOfSeats} seat(s).", scannedAt, code);

            return new ScanResultDto("Valid",
                $"Welcome, {booking.CustomerName}! {booking.NumberOfSeats} seat(s) checked in ({booking.SeatList}).",
                code, booking.Id, booking.EventId, booking.EventName, booking.CustomerName, booking.NumberOfSeats,
                booking.SeatList, scannedAt, request.Gate, scannedAt);
        }

        private async Task<ScanResultDto> RecordAsync(int scannerId, int? bookingId, int? eventId, string? gate,
            string result, string message, DateTime scannedAt, string? code)
        {
            using var connection = await _context.OpenAsync();
            await RecordScanAsync(connection, scannerId, bookingId, eventId, gate, result, message, scannedAt, code);

            return new ScanResultDto(result, message, code, bookingId, eventId, null, null, null, null,
                null, gate, scannedAt);
        }

        private static async Task RecordScanAsync(IDbConnection connection, int scannerId, int? bookingId,
            int? eventId, string? gate, string result, string message, DateTime scannedAt, string? code)
        {
            await connection.ExecuteAsync(@"
                INSERT INTO ScanLogs (BookingId, EventId, TicketCode, Result, Message, Gate, ScannedBy, ScannedAt)
                VALUES (@BookingId, @EventId, @Code, @Result, @Message, @Gate, @ScannedBy, @ScannedAt);",
                new
                {
                    BookingId = bookingId, EventId = eventId, Code = code, Result = result,
                    Message = message, Gate = gate, ScannedBy = scannerId, ScannedAt = scannedAt
                });
        }

        public async Task<List<AttendeeDto>> GetAttendeesAsync(int eventId, CurrentUser viewer)
        {
            using var connection = await _context.OpenAsync();
            await EnsureEventAccessAsync(connection, eventId, viewer);

            var rows = await connection.QueryAsync<AttendeeRow>(@"
                SELECT b.Id AS BookingId, b.BookingCode, u.FullName AS CustomerName, u.Email AS CustomerEmail,
                       u.Phone AS CustomerPhone, b.NumberOfSeats, b.SeatList,
                       CASE WHEN b.CheckedInAt IS NULL THEN CAST(0 AS BIT) ELSE CAST(1 AS BIT) END AS CheckedIn,
                       b.CheckedInAt, b.Status, b.AmountPaid
                FROM EventBooking b
                INNER JOIN userinfo u ON u.Id = b.UserId
                WHERE b.EventId = @EventId AND b.Status = 'Confirmed'
                ORDER BY b.CheckedInAt DESC, b.BookingCode;", new { EventId = eventId });

            return rows.Select(r => new AttendeeDto(r.BookingId, r.BookingCode, r.CustomerName, r.CustomerEmail,
                r.CustomerPhone, r.NumberOfSeats, r.SeatList ?? "", r.CheckedIn, r.CheckedInAt, r.Status, r.AmountPaid)).ToList();
        }

        public async Task<List<ScanResultDto>> GetScanLogsAsync(int eventId, CurrentUser viewer, int limit = 100)
        {
            using var connection = await _context.OpenAsync();
            await EnsureEventAccessAsync(connection, eventId, viewer);

            var rows = await connection.QueryAsync<ScanLogRow>(@"
                SELECT TOP (@Limit) s.Result, ISNULL(s.Message, '') AS Message, s.TicketCode, s.BookingId,
                       s.EventId, e.EventName, s.Gate, s.ScannedAt
                FROM ScanLogs s
                LEFT JOIN Events e ON e.EventId = s.EventId
                WHERE s.EventId = @EventId
                ORDER BY s.ScannedAt DESC;", new { EventId = eventId, Limit = Math.Clamp(limit, 1, 500) });

            return rows.Select(r => new ScanResultDto(r.Result, r.Message, r.TicketCode, r.BookingId, r.EventId,
                r.EventName, null, null, null, null, r.Gate, r.ScannedAt)).ToList();
        }

        private static async Task EnsureEventAccessAsync(IDbConnection connection, int eventId, CurrentUser viewer)
        {
            var organizerId = await connection.ExecuteScalarAsync<int?>(
                "SELECT OrganizerId FROM Events WHERE EventId = @EventId", new { EventId = eventId });
            if (organizerId is null) throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            if (!viewer.IsAdmin && organizerId != viewer.Id)
                throw new ApiException("You can only view attendance for your own events.", 403, "FORBIDDEN");
        }
    }
}
