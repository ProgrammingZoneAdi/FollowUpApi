using Microsoft.AspNetCore.Mvc;

namespace FollowUpApi.Features.FollowUps;

public sealed class GetUpcomingFollowUpsRequest
{
    public GetUpcomingFollowUpsRequest(int PageNumber = 1, int PageSize = 20)
    {
        this.PageNumber = PageNumber;
        this.PageSize = PageSize;
    }

    [FromQuery(Name = "page")]
    public int PageNumber { get; set; } = 1;

    [FromQuery(Name = "page_size")]
    public int PageSize { get; set; } = 20;
}
