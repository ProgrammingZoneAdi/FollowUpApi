using Microsoft.AspNetCore.Mvc;

namespace FollowUpApi.Features.Leads;

public sealed class GetLeadsRequest
{
    public GetLeadsRequest(string? Queue = null, int PageNumber = 1, int PageSize = 20, string? Search = null, string? Status = "All", string? Priority = "All", Guid? CourseId = null, Guid? SourceId = null, Guid? AssignedToUserId = null)
    {
        this.Queue = Queue;
        this.PageNumber = PageNumber;
        this.PageSize = PageSize;
        this.Search = Search;
        this.Status = Status;
        this.Priority = Priority;
        this.CourseId = CourseId;
        this.SourceId = SourceId;
        this.AssignedToUserId = AssignedToUserId;
    }

    [FromQuery(Name = "queue")]
    public string? Queue { get; set; }

    [FromQuery(Name = "page")]

    public int PageNumber { get; set; } = 1;

    [FromQuery(Name = "page_size")]

    public int PageSize { get; set; } = 20;

    [FromQuery(Name = "search")]

    public string? Search { get; set; }

    [FromQuery(Name = "status")]

    public string? Status { get; set; } = "All";

    [FromQuery(Name = "priority")]
    public string? Priority { get; set; } = "All";

    [FromQuery(Name = "course_id")]

    public Guid? CourseId { get; set; }

    [FromQuery(Name = "source_id")]

    public Guid? SourceId { get; set; }

    [FromQuery(Name = "assigned_to_user_id")]

    public Guid? AssignedToUserId { get; set; }
}
