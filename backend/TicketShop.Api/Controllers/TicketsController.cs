using Microsoft.AspNetCore.Mvc;
using TicketShop.Api.Models;
using TicketShop.Api.Services;

namespace TicketShop.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class TicketsController : ControllerBase
    {
        private readonly TicketService _ticketService;

        public TicketsController(TicketService ticketService)
        {
            _ticketService = ticketService;
        }

        [HttpGet("status/{username}")]
        public async Task<IActionResult> GetStatus(string username)
        {
            var result = await _ticketService.GetStatusAsync(username);
            return Ok(result);
        }

        [HttpPost("reserve")]
        public async Task<IActionResult> Reserve([FromBody] ReserveTicketRequest request)
        {
            var result = await _ticketService.ReserveAsync(request.Username);

            if (!result.Success && result.Status != "already_reserved" && result.Status != "already_queued")
                return BadRequest(result);

            return Ok(result);
        }

        [HttpPost("purchase")]
        public async Task<IActionResult> Purchase([FromBody] PurchaseTicketRequest request)
        {
            var result = await _ticketService.PurchaseAsync(request.Username);

            if (!result.Success)
                return BadRequest(result);

            return Ok(result);
        }
    }
}