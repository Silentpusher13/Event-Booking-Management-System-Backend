using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.ViewModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EventDetailsController : ControllerBase
    {
        private readonly IEventDetail _eventDetails;

        public EventDetailsController(IEventDetail eventDetails)
        {
            _eventDetails = eventDetails;
        }

        // POST: api/EventDetails/Create
        [HttpPost("Create")]
        public async Task<IActionResult> Create([FromBody] EventDetailsVM model)
        {
            if (model == null || model.EventId == null || string.IsNullOrWhiteSpace(model.AttendeeName))
                return BadRequest("EventId and AttendeeName are required");

            await _eventDetails.CreateEventDetailAsync(model);
            return Ok(new { msg = "Event detail created successfully" });
        }

        // GET: api/EventDetails/GetAll
        [HttpGet("GetAll")]
        public async Task<IActionResult> GetAll()
        {
            var details = await _eventDetails.GetAllEventDetailsAsync();
            return Ok(details);
        }

        // GET: api/EventDetails/GetById/5
        [HttpGet("GetById/{id}")]
        public async Task<IActionResult> GetById(int id)
        {
            var detail = await _eventDetails.GetEventDetailByIdAsync(id);
            if (detail == null) return NotFound("Event detail not found");
            return Ok(detail);
        }

        // PUT: api/EventDetails/Update/5
        [HttpPut("Update/{id}")]
        public async Task<IActionResult> Update(int id, [FromBody] EventDetailsVM model)
        {
            var exists = await _eventDetails.EventDetailExistsAsync(id);
            if (!exists) return NotFound("Event detail not found");

            var rows = await _eventDetails.UpdateEventDetailAsync(id, model);
            return Ok(new { msg = "Event detail updated successfully", rowsAffected = rows });
        }

        // DELETE: api/EventDetails/Delete/5
        [HttpDelete("Delete/{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            var exists = await _eventDetails.EventDetailExistsAsync(id);
            if (!exists) return NotFound("Event detail not found");

            var rows = await _eventDetails.DeleteEventDetailAsync(id);
            return Ok(new { msg = "Event detail deleted successfully", rowsAffected = rows });
        }
    }
}
