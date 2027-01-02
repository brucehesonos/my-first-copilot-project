namespace Erp.Web.Controllers;

/// <summary>Page size for server-paged lists; ?all=1 lets the grid fetch every row to sort across the whole dataset.</summary>
public static class Paging
{
    public const int DefaultSize = 10;
    public const int AllSize = 5000;
    public static int Size(HttpRequest request) => request.Query.ContainsKey("all") ? AllSize : DefaultSize;
}
