using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class EventBookingController : ControllerBase
    {
        private readonly IEventBooking _eventBooking;

        public EventBookingController(IEventBooking eventBooking)
        {
            _eventBooking = eventBooking;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var bookings = await _eventBooking.GetAllAsync();
            return Ok(bookings);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var booking = await _eventBooking.GetByIdAsync(id);
            if (booking == null) return NotFound();

            return Ok(booking);
        }

        [HttpPost]
        public async Task<IActionResult> Create(EventBookingVM booking)
        {
            var id = await _eventBooking.CreateAsync(booking);
            booking.Id = id;

            return Ok(booking);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, PaymentMethodVM booking)
        {
            var success = await _eventBooking.UpdateAsync(id, booking);
            if (!success) return NotFound();

            return Ok(booking);

        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var success = await _eventBooking.DeleteAsync(id);
            if (!success) return NotFound();

            return NoContent();
        }

        [HttpGet("user/{userId:int}")]
        public async Task<IActionResult> GetByUserId(int userId)
        {
            var bookings = await _eventBooking.GetByUserIdAsync(userId);

            if (bookings == null || !bookings.Any())
                return NotFound("No bookings found for this user");

            return Ok(bookings);
        }

    }
}
