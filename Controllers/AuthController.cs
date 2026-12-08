using EventBookingManagementSystem.Infrastructure;
using EventBookingManagementSystem.Infrastructure.Security;
using EventBookingManagementSystem.Models;
using EventBookingManagementSystem.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [ApiController]
    [Route("api/auth")]
    public class AuthController : ControllerBase
    {
        private readonly AuthService _auth;
        private readonly SessionService _sessions;

        public AuthController(AuthService auth, SessionService sessions)
        {
            _auth = auth;
            _sessions = sessions;
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            var result = await _auth.LoginAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Headers.UserAgent.ToString());
            return Ok(result);
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            var result = await _auth.RegisterAsync(request, HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Headers.UserAgent.ToString());
            return StatusCode(StatusCodes.Status201Created, result);
        }

        [HttpGet("me")]
        [RequireAuth]
        public IActionResult Me()
        {
            var user = HttpContext.CurrentUser()!;
            return Ok(new UserDto(user.Id, user.FullName, user.Email, user.Role, user.Phone, user.OrganizationName));
        }

        [HttpPost("logout")]
        [RequireAuth]
        public async Task<IActionResult> Logout()
        {
            var user = HttpContext.CurrentUser()!;
            await _sessions.RevokeAsync(user.SessionId);
            return Ok(new ApiMessageDto("Signed out."));
        }
    }
}
