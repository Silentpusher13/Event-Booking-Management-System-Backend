using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [ApiController]
    [Route("api/events")]
    public class EventsController : ControllerBase
    {
        private readonly EventService _events;
        private readonly DapperContext _context;

        public EventsController(EventService events, DapperContext context)
        {
            _events = events;
            _context = context;
        }

        [HttpGet]
        public async Task<IActionResult> GetEvents([FromQuery] string? search, [FromQuery] string? category,
            [FromQuery] string? when)
        {
            var rows = await _events.GetEventsAsync(search: search);
            if (!string.IsNullOrWhiteSpace(category))
                rows = rows.Where(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)).ToList();
            if (string.Equals(when, "past", StringComparison.OrdinalIgnoreCase))
                rows = rows.Where(e => e.EventDate < DateTime.Now).ToList();
            else if (string.Equals(when, "upcoming", StringComparison.OrdinalIgnoreCase))
                rows = rows.Where(e => e.EventDate >= DateTime.Now).ToList();

            return Ok(rows.Select(EventService.MapSummary));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetEvent(int id)
        {
            var row = await _events.GetEventAsync(id);
            if (row is null) return NotFound(new { error = "Event not found." });

            var viewer = HttpContext.CurrentUser();
            var isDraft = row.Status is "Draft" or "Unpublished";
            if (isDraft && viewer is null) return NotFound(new { error = "Event not found." });
            if (isDraft && !viewer!.IsAdmin && row.OrganizerId != viewer.Id)
                return NotFound(new { error = "Event not found." });

            var detail = await _events.GetEventDetailAsync(id);
            return Ok(detail);
        }

        [HttpGet("{id:int}/seats")]
        public async Task<IActionResult> GetSeats(int id)
        {
            var row = await _events.GetEventAsync(id);
            if (row is null || row.Status is "Draft") return NotFound(new { error = "Event not found." });

            using var connection = await _context.OpenAsync();
            var seats = await connection.QueryAsync<SeatRow>(@"
                SELECT SeatId, Section, RowLabel, RowIndex, SeatNumber, SeatIndex, PriceMultiplier, Status
                FROM Seats WHERE EventId = @EventId
                ORDER BY RowIndex, SeatIndex;", new { EventId = id });

            return Ok(seats.Select(s => new
            {
                s.SeatId, s.Section, s.RowLabel, s.SeatNumber,
                Price = Math.Round(row.TicketPrice * s.PriceMultiplier, 2),
                // Hold/booked seats are shown as unavailable without exposing who owns them.
                s.Status
            }));
        }

        /* --------------- legacy route aliases used by the original UI --------------- */

        [HttpGet("GetAllEvents")]
        public async Task<IActionResult> GetAllEventsLegacy()
        {
            var rows = await _events.GetEventsAsync();
            return Ok(rows.Select(EventService.MapSummary));
        }

        [HttpGet("GetEventById/{eventid:int}")]
        public async Task<IActionResult> GetEventByIdLegacy(int eventid)
        {
            var detail = await _events.GetEventDetailAsync(eventid);
            if (detail is null) return NotFound(new { error = "Event not found." });
            return Ok(detail);
        }
    }
}
