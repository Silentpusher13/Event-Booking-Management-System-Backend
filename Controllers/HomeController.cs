using EventBookingManagementSystem.Interfaces;
using EventBookingManagementSystem.ViewModels;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace EventBookingManagementSystem.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class HomeController : ControllerBase
    {
        private readonly IHome _homeService;

        public HomeController(IHome homeService)
        {
            _homeService = homeService;
        }

        [HttpGet]
        public async Task<IActionResult> GetAll()
        {
            var data = await _homeService.GetAllAsync();
            return Ok(data);
        }

        [HttpGet("{id:int}")]
        public async Task<IActionResult> GetById(int id)
        {
            var item = await _homeService.GetByIdAsync(id);
            if (item == null) return NotFound();

            return Ok(item);
        }

        [HttpPost]
        public async Task<IActionResult> Create(HomeVM home)
        {
            var id = await _homeService.CreateAsync(home);
            home.Id = id;

            return CreatedAtAction(nameof(GetById), new { id }, home);
        }

        [HttpPut("{id:int}")]
        public async Task<IActionResult> Update(int id, HomeVM home)
        {
            var success = await _homeService.UpdateAsync(id, home);
            if (!success) return NotFound();

            return Ok("Home data updated successfully");
        }

        [HttpDelete("{id:int}")]
        public async Task<IActionResult> Delete(int id)
        {
            var success = await _homeService.DeleteAsync(id);
            if (!success) return NotFound();

            return NoContent();
        }
    }
}
