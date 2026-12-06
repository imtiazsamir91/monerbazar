using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ARATDAR.Models
{
    public class CreateOrderViewModel
    {
        [Required(ErrorMessage = "ক্রেতা (User) নির্বাচন করুন।")]
        public long UserId { get; set; }

        [Required(ErrorMessage = "এলাকা (Area) নির্বাচন করুন।")]
        public int AreaId { get; set; }

        [Required(ErrorMessage = "প্রোডাক্ট নির্বাচন করুন।")]
        public long ProductId { get; set; }

        [Range(1, 100000, ErrorMessage = "পরিমাণ অন্তত ১ হতে হবে।")]
        public int Qty { get; set; } = 1;

        [Range(0, 1000000, ErrorMessage = "ডেলিভারি চার্জ ০ বা তার বেশি হতে হবে।")]
        public decimal DeliveryCharge { get; set; } = 0;

        [Range(0, 1000000, ErrorMessage = "ডিসকাউন্ট ০ বা তার বেশি হতে হবে।")]
        public decimal Discount { get; set; } = 0;

        [Range(0, 1000000, ErrorMessage = "ব্যবহৃত পয়েন্ট ০ বা তার বেশি হতে হবে।")]
        public int PointsUsed { get; set; } = 0;

        public long? CouponId { get; set; }

        public List<SelectListItem> Users { get; set; } = new();
        public List<SelectListItem> Areas { get; set; } = new();
        public List<SelectListItem> Products { get; set; } = new();
        public List<SelectListItem> Coupons { get; set; } = new();
    }

    public class OrderItemDetailRow
    {
        public long Id { get; set; }
        public long ProductId { get; set; }
        public string ProductName { get; set; } = string.Empty;
        public int Qty { get; set; }
        public decimal UnitPrice { get; set; }
        public decimal LineTotal => Qty * UnitPrice;
    }

    public class OrderStatusHistoryRow
    {
        public long Id { get; set; }
        public string Status { get; set; } = string.Empty;
        public string? ChangedByName { get; set; }
        public string ChangedAtText { get; set; } = string.Empty;
    }

    public class OrderListRowViewModel
    {
        public long Id { get; set; }
        public string OrderCode { get; set; } = string.Empty;
        public string CustomerName { get; set; } = string.Empty;
        public string CustomerPhone { get; set; } = string.Empty;
        public string AreaName { get; set; } = string.Empty;
        public string Status { get; set; } = "PENDING";
        public decimal Subtotal { get; set; }
        public decimal DeliveryCharge { get; set; }
        public decimal Discount { get; set; }
        public int PointsUsed { get; set; }
        public decimal Total { get; set; }
        public string? CouponCode { get; set; }
        public List<OrderItemDetailRow> Items { get; set; } = new();
        public List<OrderStatusHistoryRow> History { get; set; } = new();
    }

    public class OrdersPageViewModel
    {
        public CreateOrderViewModel NewOrder { get; set; } = new();
        public List<OrderListRowViewModel> Orders { get; set; } = new();
        public long? SelectedOrderId { get; set; }
    }
}