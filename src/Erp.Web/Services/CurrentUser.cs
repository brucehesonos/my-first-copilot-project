using Erp.Domain.Common;
using Erp.Infrastructure.Persistence;

namespace Erp.Web.Services;

public class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    // Replace with the authenticated user once Identity is added.
    public string UserName => accessor.HttpContext?.User.Identity?.Name ?? "system";
}
