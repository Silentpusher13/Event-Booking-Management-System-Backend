using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    /// <summary>
    /// Backwards-compatible read routes for the original admin/customer screens. New code should
    /// use /api/bookings (customer) and /api/organizer/bookings (organizer).
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [RequireAuth]
    public class EventBookingController : ControllerBase
    {
        private readonly BookingService _bookings;

        public EventBookingController(BookingService bookings) => _bookings = bookings;

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var user = HttpContext.RequireUser();
            if (user.IsAdmin) return Ok(await _bookings.GetAsync());
            if (user.IsOrganizer) return Ok(await _bookings.GetAsync(organizerId: user.Id));
            return Ok(await _bookings.GetAsync(userId: user.Id));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var booking = await _bookings.GetByIdAsync(id, HttpContext.RequireUser());
            return booking is null ? NotFound(new { error = "Booking not found." }) : Ok(booking);
        }

        [HttpGet("user/{userId:int}")]
        public async Task<IActionResult> GetByUserId(int userId)
        {
            var user = HttpContext.RequireUser();
            if (!user.IsAdmin && user.Id != userId) return Forbid();

            var bookings = await _bookings.GetAsync(userId: userId);
            return Ok(bookings);
        }

        [HttpPost]
        public IActionResult Create() => StatusCode(StatusCodes.Status410Gone, new
        {
            code = "ENDPOINT_MOVED",
            error = "Create bookings with POST /api/bookings/hold followed by POST /api/bookings/{id}/pay."
        });

        [HttpDelete("{id:int}")]
        [RequireAuth("Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            var booking = await _bookings.GetByIdAsync(id, HttpContext.RequireUser());
            if (booking is null) return NotFound(new { error = "Booking not found." });
            if (booking.Status == "Confirmed")
                return Conflict(new
                {
                    code = "BOOKING_CONFIRMED",
                    error = "A confirmed booking must be cancelled and refunded, not deleted."
                });

            return StatusCode(StatusCodes.Status405MethodNotAllowed, new
            {
                code = "USE_CANCELLATION",
                error = "Use the cancellation workflow so refunds and notifications stay consistent."
            });
        }
    }
}
