using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers.Organizer
{
    [ApiController]
    [Route("api/organizer/events")]
    [RequireAuth("Organizer", "Admin")]
    public class OrganizerEventsController : ControllerBase
    {
        private readonly OrganizerEventService _events;
        private readonly EventService _eventService;
        private readonly RefundPolicyService _policies;
        private readonly IWebHostEnvironment _environment;

        public OrganizerEventsController(OrganizerEventService events, EventService eventService,
            RefundPolicyService policies, IWebHostEnvironment environment)
        {
            _events = events;
            _eventService = eventService;
            _policies = policies;
            _environment = environment;
        }

        [HttpGet]
        public async Task<IActionResult> Mine()
        {
            return Ok(await _events.GetMineAsync(HttpContext.RequireUser()));
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> Get(int id)
        {
            var detail = await _events.GetForOwnerAsync(id, HttpContext.RequireUser());
            if (detail is null) return NotFound(new { error = "Event not found." });
            return Ok(detail);
        }

        [HttpPost]
        public async Task<IActionResult> Create([FromForm] EventUpsertRequest request)
        {
            var user = HttpContext.RequireUser();
            var banner = await FileStorage.SaveEventBannerAsync(request.Banner, _environment);
            var detail = await _events.CreateAsync(user, request, string.IsNullOrEmpty(banner) ? null : banner);
            return StatusCode(StatusCodes.Status201Created, detail);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromForm] EventUpsertRequest request)
        {
            var user = HttpContext.RequireUser();
            var banner = await FileStorage.SaveEventBannerAsync(request.Banner, _environment);
            var detail = await _events.UpdateAsync(id, user, request, string.IsNullOrEmpty(banner) ? null : banner);
            return Ok(detail);
        }

        [HttpPost("{id:int}/publish")]
        public async Task<IActionResult> Publish(int id) =>
            Ok(await _events.PublishAsync(id, HttpContext.RequireUser(), true));

        [HttpPost("{id:int}/unpublish")]
        public async Task<IActionResult> Unpublish(int id) =>
            Ok(await _events.PublishAsync(id, HttpContext.RequireUser(), false));

        [HttpPost("{id:int}/postpone")]
        public async Task<IActionResult> Postpone(int id, [FromBody] PostponeRequest request) =>
            Ok(await _events.PostponeAsync(id, HttpContext.RequireUser(), request));

        [HttpPost("{id:int}/cancel")]
        public async Task<IActionResult> Cancel(int id, [FromBody] EventCancelRequest request) =>
            Ok(await _events.CancelAsync(id, HttpContext.RequireUser(), request.Reason));

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id, [FromQuery] bool force = false) =>
            Ok(await _events.DeleteAsync(id, HttpContext.RequireUser(), force));

        [HttpGet("{id:int}/refund-policy")]
        public async Task<IActionResult> GetPolicy(int id)
        {
            await _events.GetForOwnerAsync(id, HttpContext.RequireUser());
            return Ok(await _policies.GetPolicyAsync(id));
        }

        [HttpPut("{id:int}/refund-policy")]
        public async Task<IActionResult> SetPolicy(int id, [FromBody] PolicyUpsertRequest request)
        {
            await _events.GetForOwnerAsync(id, HttpContext.RequireUser());
            return Ok(await _policies.ReplaceEventPolicyAsync(id, request));
        }

        [HttpPost("{id:int}/refund-policy/reset")]
        public async Task<IActionResult> ResetPolicy(int id)
        {
            await _events.GetForOwnerAsync(id, HttpContext.RequireUser());
            return Ok(await _policies.ResetEventPolicyAsync(id));
        }

        [HttpGet("{id:int}/sections")]
        public async Task<IActionResult> Sections(int id)
        {
            var eventRow = await _eventService.GetEventAsync(id)
                ?? throw new ApiException("Event not found.", 404, "EVENT_NOT_FOUND");
            return Ok(await _eventService.GetSectionsAsync(id, eventRow.TicketPrice));
        }
    }
}
