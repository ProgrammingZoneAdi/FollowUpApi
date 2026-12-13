using Microsoft.AspNetCore.Mvc;

namespace FollowUpApi.Features.FollowUps;

public sealed class GetFollowUpsRequest
{
    public GetFollowUpsRequest(int PageNumber = 1, int PageSize = 20)
    {
        this.PageNumber = PageNumber;
        this.PageSize = PageSize;
    }

    [FromQuery(Name = "page")]

    public int PageNumber { get; set; } = 1;

    [FromQuery(Name = "page_size")]

    public int PageSize { get; set; } = 20;
}
