using StackExchange.Redis;
using TicketShop.Api.Models;
using Microsoft.AspNetCore.SignalR;
using TicketShop.Api.Hubs;

namespace TicketShop.Api.Services
{
    public class TicketService
    {
        private const int ReservationTtlSeconds = 15;

        private const string ReserveTicketLua = @"
local stockKey = KEYS[1]
local queueKey = KEYS[2]
local queueCounterKey = KEYS[3]
local purchaseKey = KEYS[4]
local reservationKey = KEYS[5]

local username = ARGV[1]
local ttlSeconds = tonumber(ARGV[2])
local now = ARGV[3]
local expiresAt = ARGV[4]

if redis.call('EXISTS', purchaseKey) == 1 then
    local stock = tonumber(redis.call('GET', stockKey) or '0')
    return { 'already_purchased', stock, 0, 0 }
end

if redis.call('EXISTS', reservationKey) == 1 then
    local ttl = redis.call('TTL', reservationKey)
    local stock = tonumber(redis.call('GET', stockKey) or '0')
    return { 'already_reserved', stock, ttl, 0 }
end

local rank = redis.call('ZRANK', queueKey, username)
if rank then
    local stock = tonumber(redis.call('GET', stockKey) or '0')
    return { 'already_queued', stock, 0, rank + 1 }
end

local stock = tonumber(redis.call('GET', stockKey) or '0')

if stock > 0 then
    local newStock = redis.call('DECR', stockKey)

    redis.call('HSET', reservationKey,
        'username', username,
        'concertId', 'pitbull',
        'status', 'reserved',
        'reservedAt', now,
        'expiresAt', expiresAt
    )

    redis.call('EXPIRE', reservationKey, ttlSeconds)

    return { 'reserved', newStock, ttlSeconds, 0 }
else
    local queueScore = redis.call('INCR', queueCounterKey)
    redis.call('ZADD', queueKey, queueScore, username)

    local queueRank = redis.call('ZRANK', queueKey, username)
    return { 'queued', 0, 0, queueRank + 1 }
end
";

        private const string PromotionLockKey = "concert:pitbull:promotion:lock";
        private const string PromotionLockValue = "locked";

        private readonly IConnectionMultiplexer _redis;
        private readonly IDatabase _db;
        private readonly IHubContext<TicketHub> _hubContext;

        private const string StockKey = "concert:pitbull:stock";
        private const string QueueKey = "concert:pitbull:queue";
        private const string QueueCounterKey = "concert:pitbull:queue:counter";

        public TicketService(IConnectionMultiplexer redis, IHubContext<TicketHub> hubContext)
        {
            _redis = redis;
            _db = redis.GetDatabase();
            _hubContext = hubContext;
        }

        public async Task SeedStockIfMissingAsync()
        {
            if (!await _db.KeyExistsAsync(StockKey))
            {
                await _db.StringSetAsync(StockKey, 20);
            }
        }

        public async Task<int> GetStockAsync()
        {
            var value = await _db.StringGetAsync(StockKey);
            return value.HasValue ? (int)value : 0;
        }

        public async Task SetStockAsync(int stock)
        {
            await _db.StringSetAsync(StockKey, stock);
        }

        public async Task<int> AddStockAsync(int amount)
        {
            if (amount <= 0)
                throw new ArgumentException("Amount mora biti veći od 0.");

            var newStock = await _db.StringIncrementAsync(StockKey, amount);
            return (int)newStock;
        }

        public async Task<TicketStatusResponse> GetStatusAsync(string username)
        {
            await SeedStockIfMissingAsync();

            var stock = await GetStockAsync();
            var purchaseKey = $"purchase:{username}";
            var reservationKey = $"reservation:{username}";

            if (await _db.KeyExistsAsync(purchaseKey))
            {
                return new TicketStatusResponse
                {
                    Stock = stock,
                    UserStatus = "purchased",
                    CanReserve = false,
                    CanPurchase = false,
                    Message = "Već ste kupili kartu za ovaj koncert."
                };
            }

            if (await _db.KeyExistsAsync(reservationKey))
            {
                var ttl = await _db.KeyTimeToLiveAsync(reservationKey);
                var promotedFlagKey = $"reservation_promoted:{username}";
                var wasPromoted = await _db.KeyExistsAsync(promotedFlagKey);

                if (wasPromoted)
                {
                    await _db.KeyDeleteAsync(promotedFlagKey);
                }

                return new TicketStatusResponse
                {
                    Stock = stock,
                    UserStatus = "reserved",
                    TtlSeconds = ttl?.TotalSeconds != null ? Math.Max(0, (long)Math.Ceiling(ttl.Value.TotalSeconds)) : null,
                    CanReserve = false,
                    CanPurchase = true,
                    Message = wasPromoted
                        ? "Više niste u redu čekanja. Karta vam je rezervisana. Požurite sa kupovinom."
                        : "Karta je rezervisana. Završite kupovinu na vreme."
                };
            }

            var rank = await _db.SortedSetRankAsync(QueueKey, username, Order.Ascending);

            if (rank.HasValue)
            {
                return new TicketStatusResponse
                {
                    Stock = stock,
                    UserStatus = "queued",
                    QueuePosition = (int)rank.Value + 1,
                    CanReserve = false,
                    CanPurchase = false,
                    Message = $"Trenutno nema slobodnih karata. Dodati ste u red čekanja. Vaša pozicija u redu je: {(int)rank.Value + 1}"
                };
            }

            return new TicketStatusResponse
            {
                Stock = stock,
                UserStatus = "none",
                CanReserve = stock > 0,
                CanPurchase = false,
                Message = stock > 0
                    ? "Karte su trenutno dostupne."
                    : "Trenutno nema slobodnih karata."
            };
        }

        public async Task<ActionResponse> ReserveAsync(string username)
        {
            await SeedStockIfMissingAsync();

            var result = await ExecuteReserveScriptAsync(username);

            if (result.Length < 4)
            {
                return new ActionResponse
                {
                    Success = false,
                    Status = "error",
                    Message = "Došlo je do greške prilikom rezervacije.",
                    Stock = await GetStockAsync()
                };
            }

            var status = result[0].ToString();
            var stock = (int)result[1];
            var ttlSeconds = (int)result[2];
            var queuePosition = (int)result[3];

            switch (status)
            {
                case "already_purchased":
                    return new ActionResponse
                    {
                        Success = false,
                        Status = "already_purchased",
                        Message = "Već ste kupili kartu.",
                        Stock = stock
                    };

                case "already_reserved":
                    return new ActionResponse
                    {
                        Success = false,
                        Status = "already_reserved",
                        Message = "Već imate aktivnu rezervaciju.",
                        Stock = stock,
                        TtlSeconds = ttlSeconds > 0 ? ttlSeconds : null
                    };

                case "already_queued":
                    return new ActionResponse
                    {
                        Success = false,
                        Status = "already_queued",
                        Message = $"Već ste u redu čekanja. Vaša pozicija u redu je: {queuePosition}",
                        Stock = stock,
                        QueuePosition = queuePosition > 0 ? queuePosition : null
                    };

                case "reserved":
                    await BroadcastSystemStateAsync();

                    return new ActionResponse
                    {
                        Success = true,
                        Status = "reserved",
                        Message = $"Karta je uspešno rezervisana. Imate {ReservationTtlSeconds} sekundi da završite kupovinu.",
                        Stock = stock,
                        TtlSeconds = ttlSeconds > 0 ? ttlSeconds : ReservationTtlSeconds
                    };

                case "queued":
                    await BroadcastSystemStateAsync();

                    return new ActionResponse
                    {
                        Success = true,
                        Status = "queued",
                        Message = $"Trenutno nema slobodnih karata. Dodati ste u red čekanja. Vaša pozicija u redu je: {queuePosition}",
                        Stock = stock,
                        QueuePosition = queuePosition > 0 ? queuePosition : null
                    };

                default:
                    return new ActionResponse
                    {
                        Success = false,
                        Status = "error",
                        Message = "Nepoznat odgovor Redis skripte.",
                        Stock = await GetStockAsync()
                    };
            }
        }

        public async Task<ActionResponse> PurchaseAsync(string username)
        {
            var reservationKey = $"reservation:{username}";
            var purchaseKey = $"purchase:{username}";
            var stock = await GetStockAsync();

            if (!await _db.KeyExistsAsync(reservationKey))
            {
                return new ActionResponse
                {
                    Success = false,
                    Status = "no_reservation",
                    Message = "Nemate aktivnu rezervaciju.",
                    Stock = stock
                };
            }

            await _db.HashSetAsync(purchaseKey, new HashEntry[]
            {
                new("username", username),
                new("concertId", "pitbull"),
                new("status", "purchased"),
                new("purchasedAt", DateTime.UtcNow.ToString("O"))
            });

            await _db.KeyDeleteAsync(reservationKey);

            await BroadcastSystemStateAsync();

            return new ActionResponse
            {
                Success = true,
                Status = "purchased",
                Message = "Kupovina je uspešno završena.",
                Stock = stock
            };
        }

        public async Task<List<QueueUserDto>> GetQueueAsync()
        {
            var entries = await _db.SortedSetRangeByRankWithScoresAsync(QueueKey, 0, -1, Order.Ascending);

            return entries
                .Select((x, i) => new QueueUserDto
                {
                    Username = x.Element.ToString(),
                    Position = i + 1
                })
                .ToList();
        }

        public async Task<List<ReservedUserDto>> GetReservedUsersAsync()
        {
            var endpoints = _redis.GetEndPoints();
            var server = _redis.GetServer(endpoints.First());

            var result = new List<ReservedUserDto>();

            foreach (var key in server.Keys(pattern: "reservation:*"))
            {
                var username = key.ToString().Replace("reservation:", "");
                var ttl = await _db.KeyTimeToLiveAsync(key);

                result.Add(new ReservedUserDto
                {
                    Username = username,
                    ExpiresIn = ttl?.TotalSeconds != null ? Math.Max(0, (long)Math.Ceiling(ttl.Value.TotalSeconds)) : 0
                });
            }

            return result.OrderBy(x => x.ExpiresIn).ToList();
        }

        public async Task<List<PurchasedUserDto>> GetPurchasedUsersAsync()
        {
            var endpoints = _redis.GetEndPoints();
            var server = _redis.GetServer(endpoints.First());

            var result = new List<PurchasedUserDto>();

            foreach (var key in server.Keys(pattern: "purchase:*"))
            {
                var purchasedAt = await _db.HashGetAsync(key, "purchasedAt");
                var username = key.ToString().Replace("purchase:", "");

                result.Add(new PurchasedUserDto
                {
                    Username = username,
                    PurchasedAt = purchasedAt.ToString()
                });
            }

            return result.OrderBy(x => x.Username).ToList();
        }

        public async Task HandleReservationExpiredAsync(string username)
        {
            Console.WriteLine($"Reservation expired for: {username}");

            for (int attempt = 0; attempt < 10; attempt++)
            {
                var lockAcquired = await AcquirePromotionLockAsync();
                if (!lockAcquired)
                {
                    await Task.Delay(100);
                    continue;
                }

                try
                {
                    var stockAfterIncrement = await _db.StringIncrementAsync(StockKey);
                    Console.WriteLine($"Stock after increment for {username}: {stockAfterIncrement}");

                    await PromoteUsersFromQueueInternalAsync();

                    var stockAfterPromotion = await GetStockAsync();
                    Console.WriteLine($"Stock after promotion for {username}: {stockAfterPromotion}");

                    await BroadcastSystemStateAsync();
                    return;
                }
                finally
                {
                    await ReleasePromotionLockAsync();
                }
            }

            Console.WriteLine($"Failed to acquire promotion lock for expired reservation: {username}");
        }

        private async Task PromoteUsersFromQueueInternalAsync()
        {
            while (true)
            {
                var stock = await GetStockAsync();

                if (stock <= 0)
                    break;

                var queueEntries = await _db.SortedSetRangeByRankAsync(QueueKey, 0, 0, Order.Ascending);

                if (queueEntries.Length == 0)
                    break;

                var nextUsername = queueEntries[0].ToString();

                if (string.IsNullOrWhiteSpace(nextUsername))
                    break;

                var purchaseKey = $"purchase:{nextUsername}";
                var reservationKey = $"reservation:{nextUsername}";

                if (await _db.KeyExistsAsync(purchaseKey) || await _db.KeyExistsAsync(reservationKey))
                {
                    await _db.SortedSetRemoveAsync(QueueKey, nextUsername);
                    continue;
                }

                var newStock = await _db.StringDecrementAsync(StockKey);

                if (newStock < 0)
                {
                    await _db.StringIncrementAsync(StockKey);
                    break;
                }

                await _db.SortedSetRemoveAsync(QueueKey, nextUsername);
                await CreateReservationAsync(nextUsername);

                var promotedFlagKey = $"reservation_promoted:{nextUsername}";
                await _db.StringSetAsync(promotedFlagKey, "1", TimeSpan.FromSeconds(ReservationTtlSeconds + 2));
            }
        }

        public async Task PromoteUsersFromQueueAsync()
        {
            var lockAcquired = await AcquirePromotionLockAsync();
            if (!lockAcquired)
            {
                return;
            }

            try
            {
                await PromoteUsersFromQueueInternalAsync();
                await BroadcastSystemStateAsync();
            }
            finally
            {
                await ReleasePromotionLockAsync();
            }
        }

        private async Task CreateReservationAsync(string username)
        {
            var reservationKey = $"reservation:{username}";
            var reservedAt = DateTime.UtcNow;
            var expiresAt = reservedAt.AddSeconds(ReservationTtlSeconds);

            await _db.HashSetAsync(reservationKey, new HashEntry[]
            {
                new("username", username),
                new("concertId", "pitbull"),
                new("status", "reserved"),
                new("reservedAt", reservedAt.ToString("O")),
                new("expiresAt", expiresAt.ToString("O"))
            });

            await _db.KeyExpireAsync(reservationKey, TimeSpan.FromSeconds(ReservationTtlSeconds));
        }

        private async Task BroadcastSystemStateAsync()
        {
            var stock = await GetStockAsync();
            var queueUsers = await GetQueueAsync();
            var reservedUsers = await GetReservedUsersAsync();
            var purchasedUsers = await GetPurchasedUsersAsync();

            await _hubContext.Clients.All.SendAsync("StockUpdated", new
            {
                stock
            });

            await _hubContext.Clients.All.SendAsync("QueueUpdated", new
            {
                queueCount = queueUsers.Count,
                queueUsers
            });

            await _hubContext.Clients.All.SendAsync("ReservationsUpdated", new
            {
                reservedCount = reservedUsers.Count,
                reservedUsers
            });

            await _hubContext.Clients.All.SendAsync("PurchasesUpdated", new
            {
                purchasedCount = purchasedUsers.Count,
                purchasedUsers
            });

            await _hubContext.Clients.All.SendAsync("SystemStateChanged");
        }

        private async Task<bool> AcquirePromotionLockAsync()
        {
            return await _db.StringSetAsync(
                PromotionLockKey,
                PromotionLockValue,
                TimeSpan.FromSeconds(5),
                when: When.NotExists);
        }

        private async Task ReleasePromotionLockAsync()
        {
            await _db.KeyDeleteAsync(PromotionLockKey);
        }

        //Lua skripta
        private async Task<RedisResult[]> ExecuteReserveScriptAsync(string username)
        {
            var reservationKey = $"reservation:{username}";
            var purchaseKey = $"purchase:{username}";

            var reservedAt = DateTime.UtcNow;
            var expiresAt = reservedAt.AddSeconds(ReservationTtlSeconds);

            var result = (RedisResult[]?)await _db.ScriptEvaluateAsync(
                ReserveTicketLua,
                new RedisKey[]
                {
            StockKey,
            QueueKey,
            QueueCounterKey,
            purchaseKey,
            reservationKey
                },
                new RedisValue[]
                {
            username,
            ReservationTtlSeconds,
            reservedAt.ToString("O"),
            expiresAt.ToString("O")
                });

            return result ?? Array.Empty<RedisResult>();
        }
    }
}