using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class AdministratorController : ControllerBase
    {
        private readonly IAdministrator _administrator;

        public AdministratorController(IAdministrator administrator)
        {
            _administrator = administrator;
        }

        // -------- Login --------
        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginVM login)
        {
            if (await _administrator.LoginAsync(login) == null)
                return Unauthorized("Invalid credentials");

            return Ok("Login successful");
        }

        // -------- Events --------
        [HttpPost("events")]
        public async Task<IActionResult> CreateEvent(EventsVM eventVm)
        {
            var id = await _administrator.CreateEventAsync(eventVm);
            eventVm.EventId = id;
            return Ok(eventVm);
        }

        [HttpGet("events")]
        public async Task<IActionResult> GetEvents()
        {
            return Ok(await _administrator.GetAllEventsAsync());
        }

        [HttpPut("events/{eventid}")]
        public async Task<IActionResult> UpdateEvent(int eventid,[FromBody] EventsVM eventVm)
        {
            var success = await _administrator.UpdateEventAsync(eventid, eventVm);
            if (!success) return NotFound();

            return Ok("Event updated successfully");
        }

        [HttpDelete("events/{eventid}")]
        public async Task<IActionResult> DeleteEvent(int eventid)
        {
            var success = await _administrator.DeleteEventAsync(eventid);
            if (!success) return NotFound();

            return NoContent();
        }

        // -------- Users --------
        [HttpGet("users")]
        public async Task<IActionResult> GetUsers()
        {
            return Ok(await _administrator.GetAllUsersAsync());
        }

        [HttpPut("users/{id}")]
        public async Task<IActionResult> UpdateUser(int id, UsersVM userVm)
        {
            var success = await _administrator.UpdateUserAsync(id, userVm);
            if (!success) return NotFound();

            return Ok("User updated successfully");
        }

        [HttpDelete("users/{id}")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            var success = await _administrator.DeleteUserAsync(id);
            if (!success) return NotFound();

            return NoContent();
        }
    }
}
