namespace ARATDAR.Models
{
    public class AdminCredentialViewModel
    {
        public long Id { get; set; }
        public string NameEn { get; set; } = string.Empty;
        public string? NameBn { get; set; }
        public string? Email { get; set; }
        public string Phone { get; set; } = string.Empty;
        public string RoleCode { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public string? AreaName { get; set; }
        public int IsAuthorized { get; set; }
        public int IsEmailVerified { get; set; }
        public string RoleMode { get; set; } = "STAFF";
    }

    public class DailyMetricPoint
    {
        public string DayLabel { get; set; } = string.Empty;
        public decimal Value { get; set; }
        public int HeightPercent { get; set; }
    }

    public class HorizontalBarMetric
    {
        public string Label { get; set; } = string.Empty;
        public int Count { get; set; }
        public int WidthPercent { get; set; }
    }

    public class WhoOrderedRow
    {
        public long OrderId { get; set; }
        public string OrderCode { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public bool IsVerified { get; set; }
        public string Area { get; set; } = string.Empty;
        public int OrdersCount { get; set; }
        public decimal TotalAmount { get; set; }
    }

    public class CouponItemViewModel
    {
        public long Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public decimal Percent { get; set; }
        public decimal MinOrder { get; set; }
        public int IsActive { get; set; }
    }

    public class SupportTicketItemViewModel
    {
        public long Id { get; set; }
        public long UserId { get; set; }
        public string UserName { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public int IsOpen { get; set; }
    }

    public class AdminDashboardViewModel
    {
        public AdminCredentialViewModel Credential { get; set; } = new();

        public string SelectedPreviewRole { get; set; } = "ADMIN";
        public string RoleCapabilityNote { get; set; } = "All reports, policy, user block/authorize, backup";
        public DateTime? FromDate { get; set; }
        public DateTime? ToDate { get; set; }

        public int TotalOrders { get; set; }
        public decimal Revenue { get; set; }
        public int CustomersCount { get; set; }

        public int TotalUsers { get; set; }
        public int AdminCount { get; set; }
        public int StaffCount { get; set; }
        public int BuyerCount { get; set; }

        public List<DailyMetricPoint> SalesPerDay { get; set; } = new();
        public List<DailyMetricPoint> OrdersPerDay { get; set; } = new();
        public List<HorizontalBarMetric> OrdersByArea { get; set; } = new();
        public List<HorizontalBarMetric> MostClicked { get; set; } = new();
        public List<HorizontalBarMetric> MostOrdered { get; set; } = new();
        public List<WhoOrderedRow> WhoOrdered { get; set; } = new();

        public List<CouponItemViewModel> Coupons { get; set; } = new();
        public List<SupportTicketItemViewModel> SupportTickets { get; set; } = new();
    }
}