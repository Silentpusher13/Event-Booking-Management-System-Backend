using Dapper;
using EventBookingManagementSystem.DBContext;
using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModel;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    /// <summary>
    /// Legacy route kept so the original admin screens keep working. Everything is admin-only and
    /// delegates to the same services as the new /api/admin endpoints.
    /// </summary>
    [ApiController]
    [Route("api/[controller]")]
    [RequireAuth("Admin")]
    public class AdministratorController : ControllerBase
    {
        private readonly AdminService _admin;
        private readonly OrganizerEventService _events;

        public AdministratorController(AdminService admin, OrganizerEventService events)
        {
            _admin = admin;
            _events = events;
        }

        [HttpGet("users")]
        public async Task<IActionResult> GetUsers() => Ok(await _admin.GetUsersAsync());

        [HttpDelete("users/{id:int}")]
        public async Task<IActionResult> DeleteUser(int id) =>
            Ok(await _admin.SetActiveAsync(id, false, HttpContext.RequireUser()));

        [HttpPut("users/{id:int}")]
        public async Task<IActionResult> UpdateUser(int id, [FromBody] RoleChangeRequest request) =>
            Ok(await _admin.ChangeRoleAsync(id, request.Role, HttpContext.RequireUser()));

        [HttpGet("events")]
        public async Task<IActionResult> GetEvents() => Ok(await _events.GetMineAsync(HttpContext.RequireUser()));
    }

    [ApiController]
    [Route("api/[controller]")]
    public class UsersController : ControllerBase
    {
        private readonly AuthService _auth;
        private readonly AdminService _admin;
        private readonly DapperContext _context;

        public UsersController(AuthService auth, AdminService admin, DapperContext context)
        {
            _auth = auth;
            _admin = admin;
            _context = context;
        }

        [HttpPost("Login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest model)
        {
            var result = await _auth.LoginAsync(model, HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Headers.UserAgent.ToString());
            return Ok(result);
        }

        [HttpPost("Register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest model)
        {
            var result = await _auth.RegisterAsync(model, HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Headers.UserAgent.ToString());
            return Ok(result);
        }

        [HttpGet("GetAllUser")]
        [RequireAuth("Admin")]
        public async Task<IActionResult> GetAllUser() => Ok(await _admin.GetUsersAsync());

        [HttpPost("CreateUser")]
        [RequireAuth("Admin")]
        public async Task<IActionResult> CreateUser([FromBody] RegisterRequest model)
        {
            var result = await _auth.RegisterAsync(model, null, null);
            return Ok(result);
        }

        [HttpGet("GetUser/{id:int}")]
        [RequireAuth]
        public async Task<IActionResult> GetUserById(int id)
        {
            var viewer = HttpContext.RequireUser();
            if (!viewer.IsAdmin && viewer.Id != id) return Forbid();

            var dto = await _auth.GetDtoAsync(id);
            if (dto is null) return NotFound(new { error = "User not found." });
            return Ok(dto);
        }

        [HttpPut("UpdateUser/{id:int}")]
        [RequireAuth]
        public async Task<IActionResult> UpdateUser(int id, [FromBody] UsersVM model)
        {
            var viewer = HttpContext.RequireUser();
            if (!viewer.IsAdmin && viewer.Id != id) return Forbid();

            using var connection = await _context.OpenAsync();
            var exists = await connection.ExecuteScalarAsync<int?>("SELECT Id FROM userinfo WHERE Id = @Id", new { Id = id });
            if (exists is null) return NotFound(new { error = "User not found." });

            await connection.ExecuteAsync(@"
                UPDATE userinfo SET
                    FullName = COALESCE(NULLIF(@FullName,''), FullName),
                    Phone = COALESCE(NULLIF(@Phone,''), Phone),
                    OrganizationName = COALESCE(NULLIF(@OrganizationName,''), OrganizationName)
                WHERE Id = @Id;", new
            {
                Id = id, model.FullName, Phone = model.Phone, OrganizationName = model.OrganizationName
            });

            return Ok(await _auth.GetDtoAsync(id));
        }

        [HttpDelete("DeleteUser/{id:int}")]
        [RequireAuth("Admin")]
        public async Task<IActionResult> DeleteUser(int id) =>
            Ok(await _admin.SetActiveAsync(id, false, HttpContext.RequireUser()));
    }

    [ApiController]
    [Route("api/[controller]")]
    [RequireAuth("Admin")]
    public class PaymentController : ControllerBase
    {
        private readonly IPayment _paymentRepo;

        public PaymentController(IPayment paymentRepo) => _paymentRepo = paymentRepo;

        [HttpGet]
        public async Task<IActionResult> GetAll() => Ok(await _paymentRepo.GetAllAsync());

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var payment = await _paymentRepo.GetByIdAsync(id);
            return payment is null ? NotFound() : Ok(payment);
        }

        [HttpGet("User/{userId:int}")]
        public async Task<IActionResult> GetByUserId(int userId) => Ok(await _paymentRepo.GetByUserIdAsync(userId));
    }
}
