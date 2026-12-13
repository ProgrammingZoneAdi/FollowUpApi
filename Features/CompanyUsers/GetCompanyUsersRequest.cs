using Microsoft.AspNetCore.Mvc;

namespace FollowUpApi.Features.CompanyUsers;

public sealed class GetCompanyUsersRequest
{
    public GetCompanyUsersRequest(int PageNumber = 1, int PageSize = 20, string? Search = null, string? Role = null, string? Status = "Active")
    {
        this.PageNumber = PageNumber;
        this.PageSize = PageSize;
        this.Search = Search;
        this.Role = Role;
        this.Status = Status;
    }


    [FromQuery(Name = "page")]

    public int PageNumber { get; set; } = 1;

    [FromQuery(Name = "page_size")]
    public int PageSize { get; set; } = 20;

    [FromQuery(Name = "search")]

    public string? Search { get; set; }

    [FromQuery(Name = "role")]

    public string? Role { get; set; }

    [FromQuery(Name = "status")]

    public string? Status { get; set; } = "Active";

}
