using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using EventBookingManagementSystem.Services.Payments;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers.Organizer
{
    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerWaitlistController : ControllerBase
    {
        private readonly WaitlistService _waitlist;

        public OrganizerWaitlistController(WaitlistService waitlist) => _waitlist = waitlist;

        [HttpGet("events/{eventId:int}/waitlist")]
        public async Task<IActionResult> Get(int eventId)
        {
            return Ok(await _waitlist.GetForEventAsync(eventId, HttpContext.RequireUser()));
        }

        [HttpPost("waitlist/{id:int}/notify")]
        public async Task<IActionResult> Notify(int id)
        {
            return Ok(await _waitlist.NotifySpecificAsync(id, HttpContext.RequireUser()));
        }

        [HttpPost("waitlist/{id:int}/prioritize")]
        public async Task<IActionResult> Prioritize(int id)
        {
            return Ok(await _waitlist.PrioritizeAsync(id, HttpContext.RequireUser()));
        }

        [HttpDelete("waitlist/{id:int}")]
        public async Task<IActionResult> Remove(int id, [FromQuery] string? reason)
        {
            await _waitlist.RemoveAsync(id, HttpContext.RequireUser(), reason);
            return Ok(new ApiMessageDto("Waiting list entry removed."));
        }
    }

    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerRefundsController : ControllerBase
    {
        private readonly CancellationService _cancellations;

        public OrganizerRefundsController(CancellationService cancellations) => _cancellations = cancellations;

        private int? ScopeOrganizerId => HttpContext.RequireUser().IsAdmin ? null : HttpContext.RequireUser().Id;

        [HttpGet("cancellations")]
        public async Task<IActionResult> Cancellations([FromQuery] int? eventId, [FromQuery] string? status)
        {
            return Ok(await _cancellations.GetRequestsAsync(ScopeOrganizerId, eventId, status));
        }

        [HttpPost("cancellations/{id:int}/approve")]
        public async Task<IActionResult> Approve(int id, [FromBody] ReviewRequest? request)
        {
            return Ok(await _cancellations.ApproveAsync(id, HttpContext.RequireUser(), request?.Notes));
        }

        [HttpPost("cancellations/{id:int}/reject")]
        public async Task<IActionResult> Reject(int id, [FromBody] ReviewRequest? request)
        {
            return Ok(await _cancellations.RejectAsync(id, HttpContext.RequireUser(), request?.Notes));
        }

        [HttpGet("refunds")]
        public async Task<IActionResult> Refunds([FromQuery] int? eventId, [FromQuery] string? status)
        {
            return Ok(await _cancellations.GetRefundsAsync(ScopeOrganizerId, eventId, status));
        }

        [HttpPost("refunds/{id:int}/process")]
        public async Task<IActionResult> Process(int id, [FromBody] RefundProcessRequest? request = null)
        {
            return Ok(await _cancellations.ProcessRefundAsync(id, HttpContext.RequireUser(), request));
        }

        /// <summary>The payout channels an organizer can choose for a refund.</summary>
        [HttpGet("refund-methods")]
        public IActionResult RefundMethods() => Ok(new[]
        {
            new RefundMethodOption("original", "Original payment method", false),
            new RefundMethodOption("bkash", "bKash wallet", true),
            new RefundMethodOption("nagad", "Nagad wallet", true),
            new RefundMethodOption("rocket", "Rocket wallet", true),
            new RefundMethodOption("card", "Card (last 4 digits)", true),
            new RefundMethodOption("bank", "Bank account", true),
            new RefundMethodOption("cash", "Cash at counter", false)
        });
    }

    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerCommunicationsController : ControllerBase
    {
        private readonly NotificationService _notifications;
        private readonly SupportService _support;
        private readonly OrganizerEventService _events;

        public OrganizerCommunicationsController(NotificationService notifications, SupportService support,
            OrganizerEventService events)
        {
            _notifications = notifications;
            _support = support;
            _events = events;
        }

        [HttpPost("events/{eventId:int}/announcements")]
        public async Task<IActionResult> Announce(int eventId, [FromBody] AnnouncementRequest request)
        {
            var user = HttpContext.RequireUser();
            await _events.GetForOwnerAsync(eventId, user);
            var result = await _notifications.AnnounceAsync(eventId, user.Id, request);
            return Ok(new { recipients = result.Recipients, notifications = result.Created });
        }

        [HttpGet("events/{eventId:int}/notifications")]
        public async Task<IActionResult> EventNotifications(int eventId)
        {
            await _events.GetForOwnerAsync(eventId, HttpContext.RequireUser());
            return Ok(await _notifications.GetForEventAsync(eventId));
        }

        [HttpGet("support")]
        public async Task<IActionResult> Support([FromQuery] int? eventId)
        {
            return Ok(await _support.GetForOrganizerAsync(HttpContext.RequireUser(), eventId));
        }

        [HttpPost("support/{id:int}/reply")]
        public async Task<IActionResult> Reply(int id, [FromBody] SupportReplyRequest request)
        {
            return Ok(await _support.ReplyAsync(id, HttpContext.RequireUser(), request.Answer));
        }
    }

    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerAnalyticsController : ControllerBase
    {
        private readonly AnalyticsService _analytics;

        public OrganizerAnalyticsController(AnalyticsService analytics) => _analytics = analytics;

        [HttpGet("dashboard")]
        public async Task<IActionResult> Dashboard()
        {
            return Ok(await _analytics.GetDashboardAsync(HttpContext.RequireUser()));
        }

        [HttpGet("events/{id:int}/analytics")]
        public async Task<IActionResult> EventAnalytics(int id)
        {
            return Ok(await _analytics.GetEventAnalyticsAsync(id, HttpContext.RequireUser()));
        }

        [HttpGet("export/events.csv")]
        public async Task<IActionResult> ExportEvents()
        {
            var csv = await _analytics.ExportEventsCsvAsync(HttpContext.RequireUser());
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"events-{DateTime.Now:yyyyMMdd}.csv");
        }

        [HttpGet("events/{id:int}/export/bookings.csv")]
        public async Task<IActionResult> ExportBookings(int id)
        {
            var csv = await _analytics.ExportBookingsCsvAsync(id, HttpContext.RequireUser());
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"bookings-event-{id}.csv");
        }

        [HttpGet("events/{id:int}/export/attendance.csv")]
        public async Task<IActionResult> ExportAttendance(int id)
        {
            var csv = await _analytics.ExportAttendanceCsvAsync(id, HttpContext.RequireUser());
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"attendance-event-{id}.csv");
        }
    }

    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerPaymentsController : ControllerBase
    {
        private readonly PaymentGatewayResolver _gateways;

        public OrganizerPaymentsController(PaymentGatewayResolver gateways) => _gateways = gateways;

        /// <summary>Shows environment for the payment/refund gateway so the demo is verifiable.</summary>
        [HttpGet("payments/gateway-status")]
        public async Task<IActionResult> Status()
        {
            var active = _gateways.ConfiguredName;
            var all = await _gateways.GetAllStatusAsync();
            return Ok(new
            {
                configured = active,
                gateway = _gateways.Active.Name,
                live = _gateways.Active.IsLive,
                gateways = all.Select(g => new GatewayStatusDto(
                    g.ActiveGateway, g.Mode,
                    string.Equals(g.ActiveGateway, _gateways.Active.Name, StringComparison.OrdinalIgnoreCase),
                    g.LiveConfigured, g.Reachable, g.Message))
            });
        }
    }

    [ApiController]
    [Route("api/organizer")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerCheckInController : ControllerBase
    {
        private readonly CheckInService _checkIn;
        private readonly AnalyticsService _analytics;

        public OrganizerCheckInController(CheckInService checkIn, AnalyticsService analytics)
        {
            _checkIn = checkIn;
            _analytics = analytics;
        }

        [HttpPost("checkin/scan")]
        public async Task<IActionResult> Scan([FromBody] ScanRequest request)
        {
            return Ok(await _checkIn.ScanAsync(HttpContext.RequireUser(), request));
        }

        [HttpGet("events/{id:int}/attendees")]
        public async Task<IActionResult> Attendees(int id)
        {
            return Ok(await _checkIn.GetAttendeesAsync(id, HttpContext.RequireUser()));
        }

        [HttpGet("events/{id:int}/scans")]
        public async Task<IActionResult> Scans(int id, [FromQuery] int limit = 100)
        {
            return Ok(await _checkIn.GetScanLogsAsync(id, HttpContext.RequireUser(), limit));
        }

        [HttpGet("events/{id:int}/attendance.csv")]
        public async Task<IActionResult> AttendanceCsv(int id)
        {
            var csv = await _analytics.ExportAttendanceCsvAsync(id, HttpContext.RequireUser());
            return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv", $"attendance-event-{id}.csv");
        }
    }
}
