using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.ViewModel;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EventsController : ControllerBase
    {
        private readonly IEvents _events;

        public EventsController(IEvents events)
        {
            _events = events;
        }

        [HttpPost("CreateEvent")]
        public async Task<IActionResult> CreateEvent([FromForm] EventsVM model)
        {
            if (string.IsNullOrWhiteSpace(model.EventName))
                return BadRequest("EventName is required");

            if (string.IsNullOrWhiteSpace(model.Location))
                return BadRequest("Location is required");

            if (model.TicketPrice <= 0)
                return BadRequest("TicketPrice must be greater than 0");

            if (model.Photo != null)
            {
                var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/images/events");
                Directory.CreateDirectory(uploadsFolder);

                var fileName = Guid.NewGuid() + Path.GetExtension(model.Photo.FileName);
                var filePath = Path.Combine(uploadsFolder, fileName);

                using var stream = new FileStream(filePath, FileMode.Create);
                await model.Photo.CopyToAsync(stream);

                model.PhotoPath = "/images/events/" + fileName;
            }

            await _events.CreateEventAsync(model);
            return Ok(new { msg = "Event created successfully" });
        }

        [HttpGet("GetAllEvents")]
        public async Task<IActionResult> GetAllEvents()
        {
            return Ok(await _events.GetAllEventsAsync());
        }

        [HttpGet("GetEventById/{eventid}")]
        public async Task<IActionResult> GetEventById(int eventid)
        {
            var evt = await _events.GetEventByIdAsync(eventid);
            if (evt == null)
                return NotFound("Event not found");

            return Ok(evt);
        }

        [HttpPut("UpdateEvent/{id}")]
        public async Task<IActionResult> UpdateEvent(int id, [FromForm] EventsVM model)
        {
            if (!await _events.EventExistsAsync(id))
                return NotFound("Event not found");

            if (model.Photo != null)
            {
                var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot/images/events");
                Directory.CreateDirectory(uploadsFolder);

                var fileName = Guid.NewGuid() + Path.GetExtension(model.Photo.FileName);
                var filePath = Path.Combine(uploadsFolder, fileName);

                using var stream = new FileStream(filePath, FileMode.Create);
                await model.Photo.CopyToAsync(stream);

                model.PhotoPath = "/images/events/" + fileName;
            }

            await _events.UpdateEventAsync(id, model);
            return Ok(new { msg = "Event updated successfully" });
        }

        [HttpDelete("DeleteEvent/{id}")]
        public async Task<IActionResult> DeleteEvent(int id)
        {
            if (!await _events.EventExistsAsync(id))
                return NotFound("Event not found");

            await _events.DeleteEventAsync(id);
            return Ok(new { msg = "Event deleted successfully" });
        }
    }
}
