using System.ComponentModel.DataAnnotations;

namespace Erp.Domain.Common;

public abstract class BaseEntity
{
    [ScaffoldColumn(false)]
    public int Id { get; set; }

    [ScaffoldColumn(false)]
    public DateTime CreatedAt { get; set; }

    [ScaffoldColumn(false)]
    public string? CreatedBy { get; set; }

    [ScaffoldColumn(false)]
    public DateTime? UpdatedAt { get; set; }

    [ScaffoldColumn(false)]
    public string? UpdatedBy { get; set; }

    [ScaffoldColumn(false)]
    public bool IsDeleted { get; set; }

    [Timestamp, ScaffoldColumn(false)]
    public byte[]? RowVersion { get; set; }
}

/// <summary>Base for master-data records identified by a unique business code.</summary>
public abstract class MasterEntity : BaseEntity
{
    [Required, StringLength(30)]
    public string Code { get; set; } = string.Empty;

    [Required, StringLength(200)]
    public string Name { get; set; } = string.Empty;

    [Display(Name = "Active")]
    public bool IsActive { get; set; } = true;
}
