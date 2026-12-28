using System.ComponentModel.DataAnnotations;
using System.Data;
using FollowUpApi.Common;
using FollowUpApi.DataContext;
using FollowUpApi.DataContext.Entities;
using FollowUpApi.Domain.Interfaces;
using FollowUpApi.Features.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FollowUpApi.Domain.Managers;

public sealed class AccountRecoveryManager(AppDbContext db, IPasswordHasher<AppUser> hasher,
    ICompanyAccessService access, RecoveryDelivery delivery)
{
    private const string InvalidLink = "This link is invalid, expired or already used. Request a new link.";

    public async Task IssueResetAsync(string email, CancellationToken cancellationToken)
    {
        email = LoginIdentity.Email(email);
        var users = await db.AppUsers.AsNoTracking().Where(user => !user.IsDeleted && user.Status == "Active"
            && user.NormalizedEmail == email).Take(2).ToListAsync(cancellationToken);
        if (users.Count != 1) return;
        var user = users[0];
        var raw = AccountSecurity.NewToken();
        var token = new AccountToken { TokenHash = AccountSecurity.Hash(raw), Purpose = "Reset", UserId = user.Id,
            SecurityVersion = user.SecurityVersion, Email = user.Email, ExpiresOn = DateTime.UtcNow.AddMinutes(15) };
        db.AccountTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        try { await delivery.SendAsync(user.Email, "Reset", raw, cancellationToken); }
        catch
        {
            await db.AccountTokens.Where(item => item.Id == token.Id).ExecuteUpdateAsync(
                update => update.SetProperty(item => item.ConsumedOn, DateTime.UtcNow), CancellationToken.None);
            throw;
        }
    }

    public async Task<ServiceResult<object>> ResetAsync(RedeemAccountTokenRequest request, CancellationToken cancellationToken)
    {
        if (!AccountSecurity.ValidToken(request.Token)) return ServiceResult<object>.ValidationError(InvalidLink);
        if (!AccountSecurity.StrongPassword(request.Password))
            return ServiceResult<object>.ValidationError("Use 8–128 characters with uppercase, lowercase, number and special character.");
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var hash = AccountSecurity.Hash(request.Token!);
            var token = await db.AccountTokens.SingleOrDefaultAsync(item => item.TokenHash == hash && item.Purpose == "Reset", cancellationToken);
            if (token is null || token.ConsumedOn != null || token.ExpiresOn <= DateTime.UtcNow)
                return ServiceResult<object>.ValidationError(InvalidLink);
            var user = await db.AppUsers.SingleOrDefaultAsync(item => item.Id == token.UserId && !item.IsDeleted
                && item.Status == "Active" && item.SecurityVersion == token.SecurityVersion, cancellationToken);
            if (user is null) return ServiceResult<object>.ValidationError(InvalidLink);
            user.PasswordHash = hasher.HashPassword(user, request.Password!);
            user.SecurityVersion++;
            user.UpdatedOn = DateTime.UtcNow;
            user.UpdatedBy = user.Id;
            token.ConsumedOn = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<object>.Ok(new { sessions_revoked = true }, "Password reset. Sign in again on all devices.");
        }
        catch (Exception exception) when (DatabaseConflict.IsConcurrentWrite(exception))
        {
            return ServiceResult<object>.Conflict("The account changed or this link was already used. Request a new link.");
        }
    }

    public async Task<ServiceResult<object>> InviteAsync(Guid companyId, Guid actor, InviteStaffRequest request, CancellationToken cancellationToken)
    {
        if (!await access.HasCapabilityAsync(companyId, actor, "team.manage", cancellationToken))
            return ServiceResult<object>.Forbidden("Only an active Owner or Admin may invite staff.");
        if (!delivery.Enabled) return ServiceResult<object>.Conflict("Invitation delivery is not configured. Ask the server administrator to configure recovery email.");
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var mobile = LoginIdentity.Mobile(request.Mobile);
        var name = request.Name?.Trim() ?? "";
        var role = request.Role ?? "";
        if (name.Length is < 1 or > 150 || email.Length > 254 || !new EmailAddressAttribute().IsValid(email)
            || mobile.Length is < 10 or > 15 || role is not ("Admin" or "Counsellor" or "Staff"))
            return ServiceResult<object>.ValidationError("Enter a valid name, email, mobile and staff role.");
        var raw = AccountSecurity.NewToken();
        var token = new AccountToken { TokenHash = AccountSecurity.Hash(raw), Purpose = "Invite", CompanyId = companyId,
            InvitedBy = actor, Email = email, Mobile = mobile, Name = name, Role = role, ExpiresOn = DateTime.UtcNow.AddHours(24) };
        db.AccountTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        try { await delivery.SendAsync(email, "Invite", raw, cancellationToken); }
        catch
        {
            token.ConsumedOn = DateTime.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
            return ServiceResult<object>.Error("Invitation could not be delivered. Check server email setup before retrying.");
        }
        return ServiceResult<object>.Ok(new { invitation_id = token.Id, expires_on = token.ExpiresOn,
            delivery = delivery.Mode == "TestPickup" ? "Local test mailbox only; no email was sent." : "Email submitted to the configured SMTP server." }, "Invitation created; membership starts after acceptance.");
    }

    public async Task<ServiceResult<object>> AcceptAsync(RedeemAccountTokenRequest request, CancellationToken cancellationToken)
    {
        if (!AccountSecurity.ValidToken(request.Token) || request.Password is not { Length: >= 1 and <= 128 })
            return ServiceResult<object>.ValidationError(InvalidLink);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var hash = AccountSecurity.Hash(request.Token!);
            var token = await db.AccountTokens.SingleOrDefaultAsync(item => item.TokenHash == hash && item.Purpose == "Invite", cancellationToken);
            if (token is null || token.ConsumedOn != null || token.ExpiresOn <= DateTime.UtcNow || token.CompanyId is null || token.InvitedBy is null)
                return ServiceResult<object>.ValidationError(InvalidLink);
            var permission = await access.CheckAccessAsync(token.CompanyId.Value, token.InvitedBy.Value, Capabilities.StaffRoles, cancellationToken);
            if (permission.Status != CompanyAccessStatus.Granted) return ServiceResult<object>.ValidationError(InvalidLink);
            var email = LoginIdentity.Email(token.Email);
            var mobile = LoginIdentity.Mobile(token.Mobile);
            var matches = await db.AppUsers.Where(user => user.NormalizedEmail == email || user.NormalizedMobile == mobile)
                .Take(3).ToListAsync(cancellationToken);
            AppUser user;
            if (matches.Count == 0)
            {
                if (!AccountSecurity.StrongPassword(request.Password)) return ServiceResult<object>.ValidationError("Choose 8–128 characters with uppercase, lowercase, number and special character.");
                user = new AppUser { Name = token.Name, Email = token.Email, Mobile = token.Mobile, CreatedBy = token.InvitedBy };
                user.PasswordHash = hasher.HashPassword(user, request.Password!);
                db.AppUsers.Add(user);
            }
            else
            {
                if (matches.Count != 1 || matches[0].IsDeleted || matches[0].Status != "Active" || matches[0].NormalizedEmail != email || matches[0].NormalizedMobile != mobile)
                    return ServiceResult<object>.Conflict("Account details need administrator review. No accounts have been merged.");
                user = matches[0];
                // Invitation proves email access, not authority to reset an existing global account.
                if (hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password!) == PasswordVerificationResult.Failed)
                    return ServiceResult<object>.ValidationError("Unable to accept. Existing users must enter their current password, or recover it first.");
            }
            var memberships = await db.LinkCompanyUsers.Where(link => link.CompanyId == token.CompanyId && link.UserId == user.Id).Take(2).ToListAsync(cancellationToken);
            if (memberships.Count > 1) return ServiceResult<object>.Conflict("Duplicate membership requires administrator review.");
            var membership = memberships.SingleOrDefault();
            if (membership is not null && (membership.IsPrimaryOwner || (!membership.IsDeleted && membership.Status == "Active")))
                return ServiceResult<object>.Conflict("This account already has active membership. Manage its role from Team.");
            if (membership is null)
            {
                membership = new LinkCompanyUser { UserId = user.Id, CompanyId = token.CompanyId.Value, CreatedBy = token.InvitedBy };
                db.LinkCompanyUsers.Add(membership);
            }
            membership.Role = token.Role;
            membership.Status = "Active";
            membership.IsDeleted = false;
            membership.UpdatedOn = DateTime.UtcNow;
            membership.UpdatedBy = user.Id;
            token.ConsumedOn = DateTime.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return ServiceResult<object>.Ok(new { accepted = true }, "Invitation accepted. Sign in to your institute workspace.");
        }
        catch (Exception exception) when (DatabaseConflict.IsConcurrentWrite(exception) || DatabaseConflict.IsUniqueViolation(exception))
        {
            return ServiceResult<object>.Conflict("Invitation or account changed. Sign in to check membership before trying again.");
        }
    }
}
