namespace TicketShop.Api.Models
{
    public class AdminDashboardResponse
    {
        public int Stock { get; set; }
        public int TotalUsers { get; set; }
        public int QueueCount { get; set; }
        public int ReservedCount { get; set; }
        public int PurchasedCount { get; set; }

        public List<UserAccountDto> Users { get; set; } = new();
        public List<QueueUserDto> QueueUsers { get; set; } = new();
        public List<ReservedUserDto> ReservedUsers { get; set; } = new();
        public List<PurchasedUserDto> PurchasedUsers { get; set; } = new();
    }

    public class UserAccountDto
    {
        public string Username { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string Status { get; set; } = "idle";
    }

    public class QueueUserDto
    {
        public string Username { get; set; } = string.Empty;
        public int Position { get; set; }
    }

    public class ReservedUserDto
    {
        public string Username { get; set; } = string.Empty;
        public long ExpiresIn { get; set; }
    }

    public class PurchasedUserDto
    {
        public string Username { get; set; } = string.Empty;
        public string PurchasedAt { get; set; } = string.Empty;
    }
}