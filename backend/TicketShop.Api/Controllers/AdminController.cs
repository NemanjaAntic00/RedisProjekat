using Microsoft.AspNetCore.Mvc;
using TicketShop.Api.Models;
using TicketShop.Api.Services;

namespace TicketShop.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AdminController : ControllerBase
    {
        private readonly AdminService _adminService;

        public AdminController(AdminService adminService)
        {
            _adminService = adminService;
        }

        [HttpGet("dashboard")]
        public async Task<IActionResult> GetDashboard()
        {
            var result = await _adminService.GetDashboardAsync();
            return Ok(result);
        }

        [HttpPost("stock/add")]
        public async Task<IActionResult> AddStock([FromBody] AddStockRequest request)
        {
            if (request.Amount <= 0)
            {
                return BadRequest(new { message = "Količina mora biti veća od 0." });
            }

            await _adminService.AddStockAsync(request.Amount);
            return Ok(new { message = $"Uspešno je dodato {request.Amount} karata." });
        }

        [HttpDelete("users/{username}")]
        public async Task<IActionResult> DeleteUser(string username)
        {
            await _adminService.DeleteUserAsync(username);
            return Ok(new { message = $"Korisnik {username} je obrisan." });
        }
    }
}