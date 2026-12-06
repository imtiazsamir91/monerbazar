using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ARATDAR.Models
{
    public class UnitItemViewModel
    {
        public int Id { get; set; }
        public string NameBn { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;
    }

    public class CreateProductViewModel
    {
        [Required(ErrorMessage = "বাংলা নাম আবশ্যক।")]
        public string NameBn { get; set; } = string.Empty;

        [Required(ErrorMessage = "English name is required.")]
        public string NameEn { get; set; } = string.Empty;

        [Required(ErrorMessage = "ক্যাটাগরি নির্বাচন করুন।")]
        public int CategoryId { get; set; }

        public int? UnitId { get; set; }

        [Range(0, 100000000, ErrorMessage = "সঠিক মূল্য দিন।")]
        public decimal Price { get; set; }

        [Range(0, 100000000, ErrorMessage = "সঠিক স্টক দিন।")]
        public int Stock { get; set; }

        public int IsActive { get; set; } = 1;

        public IFormFile? ImageFile { get; set; }
        public string? ImagePathOrUrl { get; set; }

        public List<SelectListItem> Categories { get; set; } = new();
    }

    public class ProductImageRowViewModel
    {
        public long Id { get; set; }
        public long ProductId { get; set; }
        public string ImagePath { get; set; } = string.Empty;
        public int IsPrimary { get; set; }
    }

    public class ProductListRowViewModel
    {
        public long Id { get; set; }
        public string NameBn { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;
        public int CategoryId { get; set; }
        public string CategoryName { get; set; } = string.Empty;
        public int? UnitId { get; set; }
        public string UnitNameBn { get; set; } = "কেজি";
        public string UnitNameEn { get; set; } = "kg";
        public decimal Price { get; set; }
        public int Stock { get; set; }
        public int IsActive { get; set; }
        public long ClickCount { get; set; }
        public string? PrimaryImagePath { get; set; }
        public List<ProductImageRowViewModel> Images { get; set; } = new();
    }

    public class ProductsPageViewModel
    {
        public CreateProductViewModel NewProduct { get; set; } = new();
        public List<ProductListRowViewModel> Products { get; set; } = new();
        public List<UnitItemViewModel> Units { get; set; } = new();
        public long? SelectedProductId { get; set; }
    }

    public class ProductDetailsViewModel
    {
        public ProductListRowViewModel Product { get; set; } = new();
        public List<string> Images { get; set; } = new();
        public int Quantity { get; set; } = 1;
    }
}