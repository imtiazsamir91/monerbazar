using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace ARATDAR.Models
{
    public class CreateStaffUserViewModel
    {
        [Required(ErrorMessage = "নাম (ইংরেজি) আবশ্যক।")]
        [Display(Name = "নাম (ইংরেজি)")]
        public string NameEn { get; set; } = string.Empty;

        [Display(Name = "নাম (বাংলা)")]
        public string? NameBn { get; set; }

        [Required(ErrorMessage = "ইমেইল আবশ্যক।")]
        [EmailAddress(ErrorMessage = "সঠিক ইমেইল ঠিকানা দিন।")]
        [Display(Name = "ইমেইল")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "মোবাইল নম্বর আবশ্যক।")]
        [Display(Name = "মোবাইল নম্বর")]
        public string Phone { get; set; } = string.Empty;

        [Required(ErrorMessage = "পাসওয়ার্ড আবশ্যক।")]
        [MinLength(6, ErrorMessage = "পাসওয়ার্ড অন্তত ৬ অক্ষরের হতে হবে।")]
        [DataType(DataType.Password)]
        [Display(Name = "পাসওয়ার্ড")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "রোল নির্বাচন করুন।")]
        [Display(Name = "রোল (Role)")]
        public int RoleId { get; set; }

        [Required(ErrorMessage = "এলাকা নির্বাচন করুন।")]
        [Display(Name = "এলাকা (Area)")]
        public int AreaId { get; set; }

        public List<SelectListItem> Roles { get; set; } = new();
        public List<SelectListItem> Areas { get; set; } = new();
    }

    public class AdminUserRowViewModel
    {
        public long Id { get; set; }
        public string NameEn { get; set; } = string.Empty;
        public string? NameBn { get; set; }
        public string? Email { get; set; }
        public string Phone { get; set; } = string.Empty;
        public int RoleId { get; set; }
        public string RoleCode { get; set; } = string.Empty;
        public string RoleName { get; set; } = string.Empty;
        public string? AreaName { get; set; }
        public int IsAuthorized { get; set; }
        public int IsBlocked { get; set; }
        public int IsEmailVerified { get; set; }
    }

    public class AdminUsersPageViewModel
    {
        public CreateStaffUserViewModel NewUser { get; set; } = new();
        public List<AdminUserRowViewModel> Users { get; set; } = new();
        public List<SelectListItem> Roles { get; set; } = new();
    }
}