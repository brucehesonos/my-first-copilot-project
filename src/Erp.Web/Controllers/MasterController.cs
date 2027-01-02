using Erp.Domain.Common;
using Erp.Domain.Security;
using Erp.Web.Security;
using Erp.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.EntityFrameworkCore;

namespace Erp.Web.Controllers;

public class CrudIndexViewModel
{
    public required string Title { get; init; }
    public required Type EntityType { get; init; }
    public required IReadOnlyList<BaseEntity> Items { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>Generic CRUD for code/name master-data entities (search, paging, soft delete, concurrency).</summary>
[HasPermission(Permissions.MasterDataView)]
public abstract class MasterController<T>(ErpDbContext db) : Controller where T : MasterEntity, new()
{
    private int PageSize => Paging.Size(Request);
    private static readonly HashSet<string> ProtectedProperties =
        [nameof(BaseEntity.Id), nameof(BaseEntity.CreatedAt), nameof(BaseEntity.CreatedBy),
         nameof(BaseEntity.UpdatedAt), nameof(BaseEntity.UpdatedBy), nameof(BaseEntity.IsDeleted),
         nameof(BaseEntity.RowVersion)];

    /// <summary>Entity properties that must never be bound from the generic create/edit form.</summary>
    protected virtual IReadOnlySet<string> ExtraProtectedProperties => EmptySet;
    private static readonly HashSet<string> EmptySet = [];

    protected ErpDbContext Db => db;
    protected abstract string Title { get; }
    protected virtual IQueryable<T> Query() => db.Set<T>().AsNoTracking();

    /// <summary>Populates dropdown lookups keyed by foreign-key property name.</summary>
    protected virtual Task LoadLookupsAsync() => Task.CompletedTask;

    protected async Task Lookup(string property, IQueryable<MasterEntity> source)
    {
        var items = await source.AsNoTracking().OrderBy(e => e.Name)
            .Select(e => new SelectListItem(e.Code + " - " + e.Name, e.Id.ToString())).ToListAsync();
        var lookups = (Dictionary<string, List<SelectListItem>>?)ViewData["Lookups"] ?? [];
        lookups[property] = items;
        ViewData["Lookups"] = lookups;
    }

    public async Task<IActionResult> Index(string? search, int page = 1)
    {
        var query = Query();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(e => e.Code.Contains(search) || e.Name.Contains(search));

        var total = await query.CountAsync();
        var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)PageSize));
        page = Math.Clamp(page, 1, totalPages);
        var items = await query.OrderBy(e => e.Code).Skip((page - 1) * PageSize).Take(PageSize).ToListAsync();

        await LoadLookupsAsync();
        return View("~/Views/Shared/Crud/Index.cshtml", new CrudIndexViewModel
        {
            Title = Title, EntityType = typeof(T), Items = items, Search = search, Page = page, TotalPages = totalPages
        });
    }

    [HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> Create()
    {
        await PrepareForm("Create");
        return View("~/Views/Shared/Crud/Form.cshtml", new T());
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> Create(IFormCollection _)
    {
        var entity = new T();
        if (await TryUpdateModelAsync(entity, "", m => !ProtectedProperties.Contains(m.PropertyName ?? "") && !ExtraProtectedProperties.Contains(m.PropertyName ?? "") && !typeof(BaseEntity).IsAssignableFrom(m.ModelType))
            && await ValidateCodeAsync(entity))
        {
            db.Add(entity);
            return await SaveAsync(entity, "Create");
        }
        await PrepareForm("Create");
        return View("~/Views/Shared/Crud/Form.cshtml", entity);
    }

    [HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> Edit(int id)
    {
        var entity = await db.Set<T>().FindAsync(id);
        if (entity is null) return NotFound();
        await PrepareForm("Edit");
        return View("~/Views/Shared/Crud/Form.cshtml", entity);
    }

    [HttpPost, ValidateAntiForgeryToken, HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> Edit(int id, IFormCollection form)
    {
        var entity = await db.Set<T>().FindAsync(id);
        if (entity is null) return NotFound();

        if (await TryUpdateModelAsync(entity, "", m => !ProtectedProperties.Contains(m.PropertyName ?? "") && !ExtraProtectedProperties.Contains(m.PropertyName ?? "") && !typeof(BaseEntity).IsAssignableFrom(m.ModelType))
            && await ValidateCodeAsync(entity))
        {
            if (form.TryGetValue(nameof(BaseEntity.RowVersion), out var rv) && !string.IsNullOrEmpty(rv))
                db.Entry(entity).Property(nameof(BaseEntity.RowVersion)).OriginalValue = Convert.FromBase64String(rv!);
            return await SaveAsync(entity, "Edit");
        }
        await PrepareForm("Edit");
        return View("~/Views/Shared/Crud/Form.cshtml", entity);
    }

    [HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> Delete(int id)
    {
        var entity = await Query().FirstOrDefaultAsync(e => e.Id == id);
        if (entity is null) return NotFound();
        await LoadLookupsAsync();
        ViewData["Title"] = "Delete " + Title;
        return View("~/Views/Shared/Crud/Delete.cshtml", entity);
    }

    [HttpPost, ActionName("Delete"), ValidateAntiForgeryToken, HasPermission(Permissions.MasterDataManage)]
    public async Task<IActionResult> DeleteConfirmed(int id)
    {
        var entity = await db.Set<T>().FindAsync(id);
        if (entity is not null)
        {
            if (await DeleteBlockAsync(entity) is { } block) { TempData["Error"] = block; return RedirectToAction(nameof(Index)); }
            db.Remove(entity);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateException)
            {
                TempData["Error"] = "This record cannot be deleted.";
            }
        }
        return RedirectToAction(nameof(Index));
    }

    protected virtual Task<string?> DeleteBlockAsync(T entity) => Task.FromResult<string?>(null);

    private async Task PrepareForm(string action)
    {
        ViewData["Title"] = $"{action} {Title}";
        await LoadLookupsAsync();
    }

    /// <summary>Entity-specific validation run after the code check; add ModelState errors to reject.</summary>
    protected virtual Task ValidateEntityAsync(T entity) => Task.CompletedTask;

    private async Task<bool> ValidateCodeAsync(T entity)
    {
        entity.Code = entity.Code?.Trim() ?? string.Empty;
        if (await db.Set<T>().AnyAsync(e => e.Code == entity.Code && e.Id != entity.Id))
        {
            ModelState.AddModelError(nameof(MasterEntity.Code), "This code is already in use.");
            return false;
        }
        await ValidateEntityAsync(entity);
        return ModelState.IsValid;
    }

    private async Task<IActionResult> SaveAsync(T entity, string action)
    {
        try
        {
            await db.SaveChangesAsync();
            TempData["Success"] = $"{Title} saved.";
            return RedirectToAction(nameof(Index));
        }
        catch (DbUpdateConcurrencyException)
        {
            ModelState.AddModelError("", "This record was changed by another user. Reload and try again.");
        }
        catch (DbUpdateException)
        {
            ModelState.AddModelError(nameof(MasterEntity.Code), "This code is already in use.");
        }
        await PrepareForm(action);
        return View("~/Views/Shared/Crud/Form.cshtml", entity);
    }
}
