using System.ComponentModel.DataAnnotations;

namespace Erp.Web.Models.Identity;

public class LoginViewModel
{
    [Required(ErrorMessage = "Username is required.")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required."), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public class ChangePasswordViewModel
{
    [Required(ErrorMessage = "Current password is required."), DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "New password is required."), DataType(DataType.Password), Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm your new password."), DataType(DataType.Password), Display(Name = "Confirm new password")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    public string? ReturnUrl { get; set; }
    public bool Forced { get; set; }
}

public class UserListItem
{
    public required int Id { get; init; }
    public required string UserName { get; init; }
    public required string FullName { get; init; }
    public string? Email { get; init; }
    public required IReadOnlyList<string> Roles { get; init; }
    public bool IsActive { get; init; }
    public DateTimeOffset? LockoutEnd { get; init; }
    public bool MustChangePassword { get; init; }
    public DateTime? LastSignInAt { get; init; }
    public bool IsLocked => LockoutEnd > DateTimeOffset.UtcNow;
}

public class UsersIndexViewModel
{
    public required IReadOnlyList<UserListItem> Users { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; }
    public int TotalPages { get; init; }
}

public class RoleOption
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
}

public class UserFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Username is required."), StringLength(50)]
    [RegularExpression(@"^[A-Za-z0-9._-]+$", ErrorMessage = "Username may contain letters, digits, '.', '_' and '-' only.")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Full name is required."), StringLength(100), Display(Name = "Full name")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required."), StringLength(256), EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [DataType(DataType.Password), Display(Name = "Initial password")]
    public string? Password { get; set; }

    [DataType(DataType.Password), Display(Name = "Confirm password")]
    [Compare(nameof(Password), ErrorMessage = "The passwords do not match.")]
    public string? ConfirmPassword { get; set; }

    public bool IsActive { get; set; } = true;
    public List<RoleOption> Roles { get; set; } = [];
    public List<int> SelectedRoleIds { get; set; } = [];
    public string? ConcurrencyStamp { get; set; }

    // Display only
    public bool IsLocked { get; set; }
    public bool MustChangePassword { get; set; }
    public string? AuditLine { get; set; }
    public bool IsLastActiveAdmin { get; set; }
    public int AdministratorRoleId { get; set; }
}

public class ResetPasswordViewModel
{
    public int Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "New password is required."), DataType(DataType.Password), Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required(ErrorMessage = "Confirm your new password."), DataType(DataType.Password), Display(Name = "Confirm password")]
    [Compare(nameof(NewPassword), ErrorMessage = "The passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class RoleListItem
{
    public int Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public bool IsSystem { get; init; }
    public int UserCount { get; init; }
    public required IReadOnlyList<string> Permissions { get; init; }
}

public class RoleFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Role name is required."), StringLength(50)]
    public string Name { get; set; } = string.Empty;

    [StringLength(200)]
    public string? Description { get; set; }

    public List<string> Permissions { get; set; } = [];
    public bool IsSystem { get; set; }
}
