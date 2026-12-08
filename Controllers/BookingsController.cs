using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [ApiController]
    [Route("api/bookings")]
    [RequireAuth]
    public class BookingsController : ControllerBase
    {
        private readonly BookingService _bookings;
        private readonly CancellationService _cancellations;

        public BookingsController(BookingService bookings, CancellationService cancellations)
        {
            _bookings = bookings;
            _cancellations = cancellations;
        }

        [HttpPost("hold")]
        public async Task<IActionResult> Hold([FromBody] HoldRequest request)
        {
            var user = HttpContext.RequireUser();
            var booking = await _bookings.CreateHoldAsync(user.Id, request);
            return StatusCode(StatusCodes.Status201Created, booking);
        }

        [HttpPost("{id:int}/pay")]
        public async Task<IActionResult> Pay(int id, [FromBody] PayRequest request)
        {
            var user = HttpContext.RequireUser();
            var booking = await _bookings.PayAsync(user.Id, id, request);
            return Ok(booking);
        }

        [HttpGet("my")]
        public async Task<IActionResult> MyBookings()
        {
            var user = HttpContext.RequireUser();
            var bookings = await _bookings.GetAsync(userId: user.Id);
            return Ok(bookings);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            var user = HttpContext.RequireUser();
            var booking = await _bookings.GetByIdAsync(id, user);
            if (booking is null) return NotFound(new { error = "Booking not found." });
            return Ok(booking);
        }

        [HttpGet("{id:int}/cancellation-preview")]
        public async Task<IActionResult> CancellationPreview(int id)
        {
            var user = HttpContext.RequireUser();
            return Ok(await _cancellations.PreviewAsync(id, user.Id));
        }

        [HttpPost("{id:int}/cancel")]
        public async Task<IActionResult> Cancel(int id, [FromBody] CancelBookingRequest? request)
        {
            var user = HttpContext.RequireUser();
            var booking = await _cancellations.RequestAsync(id, user.Id, request?.Reason);
            return Ok(booking);
        }

        [HttpPost("{id:int}/postponement-refund")]
        public async Task<IActionResult> PostponementRefund(int id)
        {
            var user = HttpContext.RequireUser();
            var booking = await _cancellations.RequestPostponementRefundAsync(id, user.Id);
            return Ok(booking);
        }
    }

    [ApiController]
    [Route("api/waitlist")]
    [RequireAuth]
    public class WaitlistController : ControllerBase
    {
        private readonly WaitlistService _waitlist;

        public WaitlistController(WaitlistService waitlist) => _waitlist = waitlist;

        [HttpPost("events/{eventId:int}")]
        public async Task<IActionResult> Join(int eventId, [FromBody] WaitlistJoinRequest request)
        {
            var user = HttpContext.RequireUser();
            var entry = await _waitlist.JoinAsync(user.Id, eventId, request);
            return StatusCode(StatusCodes.Status201Created, entry);
        }

        [HttpGet("my")]
        public async Task<IActionResult> MyEntries()
        {
            var user = HttpContext.RequireUser();
            return Ok(await _waitlist.GetMineAsync(user.Id));
        }

        [HttpPost("{id:int}/claim")]
        public async Task<IActionResult> Claim(int id)
        {
            var user = HttpContext.RequireUser();
            var booking = await _waitlist.ClaimAsync(id, user.Id);
            return Ok(booking);
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Leave(int id)
        {
            var user = HttpContext.RequireUser();
            await _waitlist.CancelAsync(id, user.Id);
            return Ok(new ApiMessageDto("You left the waiting list."));
        }
    }

    [ApiController]
    [Route("api/notifications")]
    [RequireAuth]
    public class NotificationsController : ControllerBase
    {
        private readonly NotificationService _notifications;

        public NotificationsController(NotificationService notifications) => _notifications = notifications;

        [HttpGet("my")]
        public async Task<IActionResult> MyNotifications([FromQuery] int limit = 100)
        {
            var user = HttpContext.RequireUser();
            return Ok(await _notifications.GetForUserAsync(user.Id, limit));
        }
    }
}
