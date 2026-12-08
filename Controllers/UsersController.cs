using EventBookingManagementSystem.Repository;
using EventBookingManagementSystem.ViewModel;
using Microsoft.AspNetCore.Mvc;
using static System.Object;

namespace SportsHubBackend.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class UsersController : ControllerBase
    {
        private readonly IUsers _users;

        public UsersController(IUsers users)
        {
            _users = users;
        }

        // ================= LOGIN =================
        // POST: api/Users/Login
        [HttpPost("Login")]
        public async Task<IActionResult> Login([FromBody] LoginVM model)
        {
            if (model == null ||
                string.IsNullOrWhiteSpace(model.Email) ||
                string.IsNullOrWhiteSpace(model.Password))
            {
                return BadRequest("Email and Password are required");
            }

            var user = await _users.LoginAsync(model);

            if (user == null)
                return Unauthorized("Invalid Email or Password");

            return Ok(user);
        }

        // ================= REGISTER =================
        // POST: api/Users/Register
        [HttpPost("Register")]
        public async Task<IActionResult> Register([FromBody] UsersVM model)
        {
            if (model == null ||
                string.IsNullOrWhiteSpace(model.FullName) ||
                string.IsNullOrWhiteSpace(model.Email) ||
                string.IsNullOrWhiteSpace(model.Password) ||
                string.IsNullOrWhiteSpace(model.ConfirmPassword))
            {
                return BadRequest("All fields are required");
            }

            if (model.Password != model.ConfirmPassword)
                return BadRequest("Password and Confirm Password do not match");

            var emailExists = await _users.EmailExistsAsync(model.Email);
            if (emailExists)
                return BadRequest("Email already exists");

            await _users.RegisterAsync(model);

            return Ok(new { msg = "Registration successful" });
        }

        // ================= GET ALL USERS =================
        // GET: api/Users/GetAllUser
        [HttpGet("GetAllUser")]
        public async Task<IActionResult> GetAllUser()
        {
            var users = await _users.GetAllUsersAsync();
            return Ok(users);
        }

        // POST: api/Users/CreateUser
        [HttpPost("CreateUser")]
        public async Task<IActionResult> CreateUser([FromBody] UsersVM model)
        {
            if (model == null ||
                string.IsNullOrWhiteSpace(model.FullName) ||
                string.IsNullOrWhiteSpace(model.Email) ||
                string.IsNullOrWhiteSpace(model.Password) ||
                string.IsNullOrWhiteSpace(model.ConfirmPassword) ||
                string.IsNullOrWhiteSpace(model.usertype))
            {
                return BadRequest("All fields are required");
            }

            if (model.Password != model.ConfirmPassword)
                return BadRequest("Password and Confirm Password do not match");

            // Check if email already exists
            var emailExists = await _users.EmailExistsAsync(model.Email);
            if (emailExists)
                return BadRequest("Email already exists");

            // Create user
            await _users.RegisterAsync(model);

            return Ok(new { msg = "User created successfully" });
        }


        // ================= UPDATE USER =================
        // PUT: api/Users/UpdateUser/5
        [HttpPut("UpdateUser/{id}")]
        public async Task<IActionResult> UpdateUser(int id, [FromBody] UsersVM model)
        {
            if (id <= 0)
                return BadRequest("Valid Id is required");

            if (model == null)
                return BadRequest("Body is required");

            var userExists = await _users.UserExistsAsync(id);
            if (!userExists)
                return NotFound("User not found");

            if (!string.IsNullOrWhiteSpace(model.Email))
            {
                var emailExists = await _users.EmailExistsForUpdateAsync(model.Email, id);
                if (emailExists)
                    return BadRequest("Email already exists");
            }

            var rows = await _users.UpdateUserAsync(id, model);

            return Ok(new
            {
                msg = "User updated successfully",
                rowsAffected = rows
            });
        }

        // ================= DELETE USER =================
        // DELETE: api/Users/DeleteUser/5
        [HttpDelete("DeleteUser/{id}")]
        public async Task<IActionResult> DeleteUser(int id)
        {
            if (id <= 0)
                return BadRequest("Valid id is required");

            var userExists = await _users.UserExistsAsync(id);
            if (!userExists)
                return NotFound("User not found");

            var rows = await _users.DeleteUserAsync(id);

            return Ok(new
            {
                msg = "User deleted successfully",
                rowsAffected = rows
            });
        }

        // ================= GET USER BY ID =================
        // GET: api/Users/GetUser/5
        [HttpGet("GetUser/{id}")]
        public async Task<IActionResult> GetUserById(int id)
        {
            if (id <= 0)
                return BadRequest("Valid id is required");

            var user = await _users.GetUserByIdAsync(id);

            if (user == null)
                return NotFound("User not found");

            return Ok(user);
        }

    }
}
