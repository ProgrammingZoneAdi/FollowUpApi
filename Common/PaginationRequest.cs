namespace FollowUpApi.Common;

public class PaginationRequest
{
    public const int DefaultPage = 1;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public int PageNumber { get; set; } = DefaultPage;
    public int PageSize { get; set; } = DefaultPageSize;

    public string? SearchText { get; set; }


}
