namespace ARATDAR.Models
{
    public class CategoryRowViewModel
    {
        public int Id { get; set; }
        public string NameBn { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;
        public int ProductCount { get; set; }
    }

    public class PermissionRowViewModel
    {
        public int Id { get; set; }
        public string Code { get; set; } = string.Empty;
        public bool IsAssignedToCurrentUser { get; set; }
    }

    public class CategoriesPageViewModel
    {
        public bool CanCreateCategory { get; set; }
        public bool IsSuperAdmin { get; set; }
        public string CurrentUserRole { get; set; } = string.Empty;
        public string CurrentUserName { get; set; } = string.Empty;

        public string NameBn { get; set; } = string.Empty;
        public string NameEn { get; set; } = string.Empty;

        public string NewPermissionCode { get; set; } = string.Empty;
        public long? GrantTargetUserId { get; set; }
        public int? GrantPermissionId { get; set; }

        public List<CategoryRowViewModel> Categories { get; set; } = new();
        public List<PermissionRowViewModel> Permissions { get; set; } = new();
        public List<(long Id, string Label)> Users { get; set; } = new();
    }
}