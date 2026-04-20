using Microsoft.Extensions.Hosting;
using StackExchange.Redis;

namespace TicketShop.Api.Services
{
    public class RedisExpirationSubscriber : BackgroundService
    {
        private readonly IConnectionMultiplexer _redis;
        private readonly IServiceScopeFactory _scopeFactory;

        public RedisExpirationSubscriber(
            IConnectionMultiplexer redis,
            IServiceScopeFactory scopeFactory)
        {
            _redis = redis;
            _scopeFactory = scopeFactory;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            var subscriber = _redis.GetSubscriber();

            await subscriber.SubscribeAsync(RedisChannel.Literal("__keyevent@0__:expired"), async (channel, value) =>
{
    var expiredKey = value.ToString();

    if (!expiredKey.StartsWith("reservation:"))
        return;

    var username = expiredKey.Replace("reservation:", "");

    using var scope = _scopeFactory.CreateScope();
    var ticketService = scope.ServiceProvider.GetRequiredService<TicketService>();

    await ticketService.HandleReservationExpiredAsync(username);
});
        }
    }
}