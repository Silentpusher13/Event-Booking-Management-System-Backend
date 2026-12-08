using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class PaymentController : ControllerBase
    {
        private readonly IPayment _paymentRepo;

        public PaymentController(IPayment paymentRepo)
        {
            _paymentRepo = paymentRepo;
        }

        // GET: api/Payment
        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var payments = await _paymentRepo.GetAllAsync();
            return Ok(payments);
        }

        // GET: api/Payment/5
        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var payment = await _paymentRepo.GetByIdAsync(id);
            if (payment == null) return NotFound();
            return Ok(payment);
        }

        // GET: api/Payment/User/5
        [HttpGet("User/{userId:int}")]
        public async Task<IActionResult> GetByUserId(int userId)
        {
            var payments = await _paymentRepo.GetByUserIdAsync(userId);
            if (payments == null || !payments.Any())
                return NotFound($"No payments found for UserId {userId}");

            return Ok(payments);
        }


        // POST: api/Payment
        [HttpPost]
        public async Task<IActionResult> Create([FromBody] PaymentVM payment)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);

            var success = await _paymentRepo.CreateAsync(payment);
            if (!success) return StatusCode(500, "Failed to create payment");

            return Ok("Payment created successfully");
        }

        // PUT: api/Payment/5
        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, [FromBody] PaymentVM payment)
        {
            if (!ModelState.IsValid) return BadRequest(ModelState);
            if (payment.Id != 0 && payment.Id != id) return BadRequest("ID mismatch");

            var success = await _paymentRepo.UpdateAsync(id, payment);
            if (!success) return NotFound();

            return Ok("Payment updated successfully");
        }

        // DELETE: api/Payment/5
        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var success = await _paymentRepo.DeleteAsync(id);
            if (!success) return NotFound();

            return Ok("Payment deleted successfully");
        }
    }
}
