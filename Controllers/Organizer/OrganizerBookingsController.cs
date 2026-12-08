using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers.Organizer
{
    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerBookingsController : ControllerBase
    {
        private readonly BookingService _bookings;
        private readonly ManualBookingService _manual;
        private readonly DapperContext _context;

        public OrganizerBookingsController(BookingService bookings, ManualBookingService manual, DapperContext context)
        {
            _bookings = bookings;
            _manual = manual;
            _context = context;
        }

        [HttpGet("bookings")]
        public async Task<IActionResult> Bookings([FromQuery] int? eventId, [FromQuery] string? status)
        {
            var user = HttpContext.RequireUser();
            var bookings = await _bookings.GetAsync(eventId: eventId, status: status,
                organizerId: user.IsAdmin ? null : user.Id);
            return Ok(bookings);
        }

        [HttpGet("bookings/{id:int}")]
        public async Task<IActionResult> Booking(int id)
        {
            var user = HttpContext.RequireUser();
            var booking = await _bookings.GetByIdAsync(id, user);
            if (booking is null) return NotFound(new { error = "Booking not found for your events." });
            return Ok(booking);
        }

        [HttpPost("bookings/manual")]
        public async Task<IActionResult> CreateManual([FromBody] ManualBookingRequest request)
        {
            var user = HttpContext.RequireUser();
            return StatusCode(StatusCodes.Status201Created, await _manual.CreateAsync(user, request));
        }

        [HttpPost("bookings/{id:int}/approve")]
        public async Task<IActionResult> Approve(int id, [FromQuery] bool markPaid = false,
            [FromBody] ReviewRequest? request = null)
        {
            var user = HttpContext.RequireUser();
            return Ok(await _manual.ReviewAsync(id, user, true, markPaid, request?.Notes));
        }

        [HttpPost("bookings/{id:int}/reject")]
        public async Task<IActionResult> Reject(int id, [FromBody] ReviewRequest? request = null)
        {
            var user = HttpContext.RequireUser();
            return Ok(await _manual.ReviewAsync(id, user, false, false, request?.Notes));
        }

        /// <summary>Seat inventory monitoring: per-section counts plus individual seat states.</summary>
        [HttpGet("events/{eventId:int}/seats")]
        public async Task<IActionResult> SeatMonitor(int eventId)
        {
            var user = HttpContext.RequireUser();
            using var connection = await _context.OpenAsync();

            var eventRow = await connection.QueryFirstOrDefaultAsync<EventRow>(
                "SELECT * FROM Events WHERE EventId = @EventId AND IsDeleted = 0", new { EventId = eventId })
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            if (!user.IsAdmin && eventRow.OrganizerId != user.Id)
                throw new ApiException("You can only monitor your own events.", 403, "FORBIDDEN");

            var sections = await connection.QueryAsync(@"
                SELECT Section, COUNT(*) AS Total,
                       SUM(CASE WHEN Status = 'Available' THEN 1 ELSE 0 END) AS Available,
                       SUM(CASE WHEN Status = 'Held' THEN 1 ELSE 0 END) AS Held,
                       SUM(CASE WHEN Status = 'Booked' THEN 1 ELSE 0 END) AS Booked,
                       SUM(CASE WHEN Status = 'Blocked' THEN 1 ELSE 0 END) AS Blocked
                FROM Seats WHERE EventId = @EventId
                GROUP BY Section ORDER BY MIN(RowIndex);", new { EventId = eventId });

            var seats = await connection.QueryAsync(@"
                SELECT s.SeatId, s.Section, s.RowLabel, s.SeatNumber, s.Status, s.HeldUntil,
                       b.BookingCode, u.FullName AS CustomerName
                FROM Seats s
                LEFT JOIN EventBooking b ON b.Id = s.BookingId
                LEFT JOIN userinfo u ON u.Id = b.UserId
                WHERE s.EventId = @EventId
                ORDER BY s.RowIndex, s.SeatIndex;", new { EventId = eventId });

            return Ok(new
            {
                eventId,
                totalSeats = eventRow.TotalSeats,
                sections,
                seats
            });
        }
    }
}
