namespace TicketShop.Api.Models
{
    public class TicketStatusResponse
    {
        public string ConcertName { get; set; } = "Pitbull Live Concert";
        public int Stock { get; set; }
        public string UserStatus { get; set; } = "none";
        public int? QueuePosition { get; set; }
        public long? TtlSeconds { get; set; }
        public bool CanReserve { get; set; }
        public bool CanPurchase { get; set; }
        public string Message { get; set; } = string.Empty;
    }
}