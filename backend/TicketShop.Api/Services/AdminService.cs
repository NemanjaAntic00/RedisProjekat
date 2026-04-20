using StackExchange.Redis;
using TicketShop.Api.Models;
using Microsoft.AspNetCore.SignalR;
using TicketShop.Api.Hubs;

namespace TicketShop.Api.Services
{
    public class AdminService
    {
        private readonly IConnectionMultiplexer _redis;
        private readonly IDatabase _db;
        private readonly TicketService _ticketService;

        private readonly IHubContext<TicketHub> _hubContext;

        public AdminService(
    IConnectionMultiplexer redis,
    TicketService ticketService,
    IHubContext<TicketHub> hubContext)
        {
            _redis = redis;
            _db = redis.GetDatabase();
            _ticketService = ticketService;
            _hubContext = hubContext;
        }


        public async Task<AdminDashboardResponse> GetDashboardAsync()
        {
            await _ticketService.SeedStockIfMissingAsync();

            var stock = await _ticketService.GetStockAsync();
            var queueUsers = await _ticketService.GetQueueAsync();
            var reservedUsers = await _ticketService.GetReservedUsersAsync();
            var purchasedUsers = await _ticketService.GetPurchasedUsersAsync();

            var endpoints = _redis.GetEndPoints();
            var server = _redis.GetServer(endpoints.First());

            var users = new List<UserAccountDto>();

            foreach (var key in server.Keys(pattern: "user:*"))
            {
                var username = await _db.HashGetAsync(key, "username");
                var role = await _db.HashGetAsync(key, "role");

                var userStatus = "idle";

                if (await _db.KeyExistsAsync($"purchase:{username}"))
                    userStatus = "purchased";
                else if (await _db.KeyExistsAsync($"reservation:{username}"))
                    userStatus = "reserved";
                else if ((await _db.SortedSetRankAsync("concert:pitbull:queue", username, Order.Ascending)).HasValue)
                    userStatus = "queued";

                users.Add(new UserAccountDto
                {
                    Username = username.ToString(),
                    Role = role.ToString(),
                    Status = userStatus
                });
            }

            return new AdminDashboardResponse
            {
                Stock = stock,
                TotalUsers = users.Count,
                QueueCount = queueUsers.Count,
                ReservedCount = reservedUsers.Count,
                PurchasedCount = purchasedUsers.Count,
                Users = users.OrderBy(x => x.Username).ToList(),
                QueueUsers = queueUsers,
                ReservedUsers = reservedUsers,
                PurchasedUsers = purchasedUsers
            };
        }

        public async Task AddStockAsync(int amount)
        {
            if (amount <= 0)
                return;

            await _ticketService.AddStockAsync(amount);
            await _ticketService.PromoteUsersFromQueueAsync();
            await BroadcastAdminRefreshAsync();
        }


        private async Task BroadcastAdminRefreshAsync()
        {
            await _hubContext.Clients.All.SendAsync("SystemStateChanged");
        }

        public async Task UpdateStockAsync(int stock)
        {
            await _ticketService.SetStockAsync(stock);
            await _ticketService.PromoteUsersFromQueueAsync();
            await BroadcastAdminRefreshAsync();
        }

        public async Task DeleteUserAsync(string username)
        {
            await _db.KeyDeleteAsync($"user:{username}");
            await _db.KeyDeleteAsync($"reservation:{username}");
            await _db.KeyDeleteAsync($"purchase:{username}");
            await _db.SortedSetRemoveAsync("concert:pitbull:queue", username);

            await BroadcastAdminRefreshAsync();
        }
    }
}