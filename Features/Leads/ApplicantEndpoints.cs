using System.Security.Claims;
using System.Text.Json.Serialization;
using FollowUpApi.Common;
using FollowUpApi.Domain.Managers;

namespace FollowUpApi.Features.Leads;

public sealed record MatchApplicantsRequest([property: JsonPropertyName("phone")] string Phone);
public sealed record AdmissionIdentityRepair(long Version, string Reason);
public sealed record SharedContactRequest(
    [property: JsonPropertyName("phone")] string Phone,
    [property: JsonPropertyName("expected_version")] long ExpectedVersion,
    [property: JsonPropertyName("confirm_shared_scope")] bool ConfirmSharedScope,
    [property: JsonPropertyName("reason")] string Reason);
public sealed record ApplicantDecisionRequest(
    [property: JsonPropertyName("target_applicant_id")] Guid? TargetApplicantId,
    [property: JsonPropertyName("expected_version")] long ExpectedVersion,
    [property: JsonPropertyName("target_version")] long? TargetVersion,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("confirm_same_person")] bool ConfirmSamePerson);

public static class ApplicantEndpoints
{
    public static void MapApplicantEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/companies/{companyId:guid}").RequireAuthorization().WithTags("Applicants");
        group.MapPost("/admissions/{admissionId:guid}/repair-identity", (Guid companyId, Guid admissionId, ClaimsPrincipal user, AdmissionIdentityRepair r, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.RepairAdmissionIdentityAsync(companyId, admissionId, Actor(user), r.Version, r.Reason, ct)));
        group.MapPost("/applicants/matches", (Guid companyId, ClaimsPrincipal user, MatchApplicantsRequest request, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.MatchesAsync(companyId, Actor(user), request.Phone, ct)));
        group.MapGet("/leads/{leadId:guid}/applicant", (Guid companyId, Guid leadId, ClaimsPrincipal user, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.DetailAsync(companyId, leadId, Actor(user), ct)));
        group.MapGet("/applicants/review", (Guid companyId, ClaimsPrincipal user, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.ReviewAsync(companyId, Actor(user), ct)));
        group.MapPatch("/contacts/{contactId:guid}", (Guid companyId, Guid contactId, ClaimsPrincipal user, SharedContactRequest request, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.EditContactAsync(companyId, contactId, Actor(user), request, ct)));
        group.MapPost("/applicants/{applicantId:guid}/merge", (Guid companyId, Guid applicantId, ClaimsPrincipal user, ApplicantDecisionRequest request, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.DecideAsync(companyId, applicantId, Actor(user), request, true, ct)));
        group.MapPost("/applicants/{applicantId:guid}/review", (Guid companyId, Guid applicantId, ClaimsPrincipal user, ApplicantDecisionRequest request, ApplicantManager manager, CancellationToken ct) =>
            Handle(() => manager.DecideAsync(companyId, applicantId, Actor(user), request, false, ct)));
    }
    private static Guid Actor(ClaimsPrincipal user) => Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
    private static async Task<IResult> Handle(Func<Task<ServiceResult<object>>> action)
    {
        ServiceResult<object> result;
        try { result = await action(); }
        catch (Exception e) when (DatabaseConflict.IsConcurrentWrite(e) || e is Microsoft.EntityFrameworkCore.DbUpdateException)
        { result = ServiceResult<object>.Conflict("Record changed or contact already exists. Reload before retrying; no automatic merge was performed."); }
        return Results.Json(result.Success ? ApiResponse<object>.Ok(result.Data!, result.Message) : ApiResponse<object>.Fail(result.Message),
            statusCode: result.Status switch { ServiceResultStatus.Success => 200, ServiceResultStatus.ValidationError => 400,
                ServiceResultStatus.Forbidden => 403, ServiceResultStatus.NotFound => 404, ServiceResultStatus.Conflict => 409, _ => 500 });
    }
}
