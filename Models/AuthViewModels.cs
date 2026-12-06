using System.ComponentModel.DataAnnotations;

namespace ARATDAR.Models
{
    public class UserEntity
    {
        public long Id { get; set; }
        public string? NameBn { get; set; }
        public string NameEn { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string PasswordHash { get; set; } = string.Empty;
        public int RoleId { get; set; }
        public string RoleCode { get; set; } = "BUYER";
        public int AreaId { get; set; }
        public int IsAuthorized { get; set; }
        public int IsBlocked { get; set; }
        public int IsEmailVerified { get; set; }
        public long Points { get; set; }
    }

    public class RegisterViewModel
    {
        [Required(ErrorMessage = "ইংরেজি নাম আবশ্যক")]
        [StringLength(150)]
        public string NameEn { get; set; } = string.Empty;

        [StringLength(150)]
        public string? NameBn { get; set; }

        [Required(ErrorMessage = "বৈধ ইমেইল দিন")]
        [EmailAddress(ErrorMessage = "সঠিক ইমেইল ফরম্যাট দিন")]
        [StringLength(150)]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "মোবাইল নম্বর দিন")]
        [StringLength(20)]
        public string Phone { get; set; } = string.Empty;

        [Required(ErrorMessage = "এরিয়া নির্বাচন করুন")]
        public int AreaId { get; set; }

        [Required(ErrorMessage = "পাসওয়ার্ড দিন")]
        [MinLength(6, ErrorMessage = "পাসওয়ার্ড অন্তত ৬ অক্ষরের হতে হবে")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "পাসওয়ার্ড পুনরায় দিন")]
        [Compare("Password", ErrorMessage = "পাসওয়ার্ড দুটি মিলছে না")]
        [DataType(DataType.Password)]
        public string ConfirmPassword { get; set; } = string.Empty;
    }

    public class VerifyOtpViewModel
    {
        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "৬ ডিজিটের OTP কোড দিন")]
        [StringLength(6, MinimumLength = 6, ErrorMessage = "OTP অবশ্যই ৬ ডিজিটের হতে হবে")]
        public string OtpCode { get; set; } = string.Empty;
    }

    public class LoginViewModel
    {
        [Required(ErrorMessage = "ইমেইল বা মোবাইল নম্বর দিন")]
        public string LoginId { get; set; } = string.Empty;

        [Required(ErrorMessage = "পাসওয়ার্ড দিন")]
        [DataType(DataType.Password)]
        public string Password { get; set; } = string.Empty;
    }
}