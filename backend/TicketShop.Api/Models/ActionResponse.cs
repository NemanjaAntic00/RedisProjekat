namespace TicketShop.Api.Models
{
    public class ActionResponse
    {
        public bool Success { get; set; }
        public string Status { get; set; } = string.Empty;
        public string Message { get; set; } = string.Empty;
        public int Stock { get; set; }
        public int? QueuePosition { get; set; }
        public long? TtlSeconds { get; set; }
    }
}