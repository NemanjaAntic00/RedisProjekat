using Microsoft.AspNetCore.SignalR;
using TicketShop.Api.Hubs;
using StackExchange.Redis;
using TicketShop.Api.Models;

namespace TicketShop.Api.Services
{
    public class AuthService
    {
        private readonly IHubContext<TicketHub> _hubContext;
        private readonly IConnectionMultiplexer _redis;
        private readonly IDatabase _db;

        public AuthService(IConnectionMultiplexer redis, IHubContext<TicketHub> hubContext)
        {
            _redis = redis;
            _db = redis.GetDatabase();
            _hubContext = hubContext;
        }

        public async Task SeedDefaultUserAsync()
        {
            await _db.KeyDeleteAsync("user:admin");

            await _db.HashSetAsync("user:admin", new HashEntry[]
            {
        new HashEntry("username", "admin"),
        new HashEntry("password", "admin123"),
        new HashEntry("role", "admin")
            });

            await BroadcastUserStateChangedAsync();
        }

        public async Task<LoginResponse> LoginAsync(LoginRequest request)
        {
            var key = $"user:{request.Username}";

            if (!await _db.KeyExistsAsync(key))
            {
                return new LoginResponse
                {
                    Success = false,
                    Message = "Korisnik ne postoji."
                };
            }

            var userData = await _db.HashGetAllAsync(key);

            var password = userData.FirstOrDefault(x => x.Name == "password").Value.ToString();
            var role = userData.FirstOrDefault(x => x.Name == "role").Value.ToString();

            if (password != request.Password)
            {
                return new LoginResponse
                {
                    Success = false,
                    Message = "Pogrešna lozinka."
                };
            }

            return new LoginResponse
            {
                Success = true,
                Message = "Uspešna prijava.",
                Username = request.Username,
                Role = role
            };
        }

        public async Task<LoginResponse> RegisterAsync(RegisterRequest request)
        {
            var key = $"user:{request.Username}";

            if (await _db.KeyExistsAsync(key))
            {
                return new LoginResponse
                {
                    Success = false,
                    Message = "Korisničko ime već postoji."
                };
            }

            await _db.HashSetAsync(key, new HashEntry[]
            {
        new HashEntry("username", request.Username),
        new HashEntry("password", request.Password),
        new HashEntry("role", "user")
            });

            await BroadcastUserStateChangedAsync();

            return new LoginResponse
            {
                Success = true,
                Message = "Nalog je uspešno kreiran.",
                Username = request.Username,
                Role = "user"
            };
        }


        //SignalR
        private async Task BroadcastUserStateChangedAsync()
        {
            await _hubContext.Clients.All.SendAsync("SystemStateChanged");
        }
    }
}