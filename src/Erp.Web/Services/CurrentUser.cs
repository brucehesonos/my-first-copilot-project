using Erp.Domain.Common;
using Erp.Infrastructure.Persistence;

namespace Erp.Web.Services;

public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    // Signed-in username; falls back to "system" for seeding and background work.
    public string UserName => accessor.HttpContext?.User.Identity?.Name ?? "system";
}
