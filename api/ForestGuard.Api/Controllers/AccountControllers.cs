using System.ComponentModel.DataAnnotations;
using ForestGuard.Api.Data;
using ForestGuard.Api.Domain;
using ForestGuard.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

using ValidationException = ForestGuard.Api.Services.ValidationException;

namespace ForestGuard.Api.Controllers;

public record CompanyInput(
    [Required, MaxLength(200)] string Name,
    [Required, MaxLength(50)] string RegistrationNo,
    [Required] string Address,
    [Required, EmailAddress] string ContactEmail,
    string? ContactPhone);

public record RegisterRequest(
    [Required, EmailAddress] string Email,
    [Required, MinLength(10)] string Password,
    [Required] string FullName,
    string? Phone,
    [Required] CompanyInput Company);

public record LoginRequest([Required] string Email, [Required] string Password);

public record UserDto(Guid Id, string Email, string FullName, string? Phone, List<string> Roles, bool IsActive, Guid? CompanyId, string? CompanyName, string? CompanyStatus);

public static class PasswordPolicy
{
    public static void Check(string pw)
    {
        if (pw.Length < 10 || !pw.Any(char.IsDigit) || !pw.Any(char.IsLetter))
            throw new ValidationException("Password must be at least 10 characters and contain letters and digits");
    }
}

[ApiController, Route("api/auth")]
public class AuthController(AppDbContext db, TokenService tokens, AuditService audit, CurrentUser me) : ControllerBase
{
    private static readonly PasswordHasher<User> Hasher = new();

    /// <summary>Self-registration for logging companies: creates the company (pending verification) and its representative.</summary>
    [HttpPost("register"), AllowAnonymous]
    public async Task<IActionResult> Register(RegisterRequest r)
    {
        PasswordPolicy.Check(r.Password);
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) throw new DomainException("Email already registered");
        if (await db.Companies.AnyAsync(c => c.RegistrationNo == r.Company.RegistrationNo.Trim()))
            throw new DomainException("Company registration number already registered; ask the company representative to add you");

        var user = new User { Email = email, FullName = r.FullName.Trim(), Phone = r.Phone, Roles = [Roles.Applicant] };
        user.PasswordHash = Hasher.HashPassword(user, r.Password);
        var company = new Company
        {
            Name = r.Company.Name.Trim(), RegistrationNo = r.Company.RegistrationNo.Trim(), Address = r.Company.Address,
            ContactEmail = r.Company.ContactEmail, ContactPhone = r.Company.ContactPhone,
        };
        company.Members.Add(new CompanyMember { UserId = user.Id, MemberRole = "Representative", IsAuthorizedRepresentative = true });
        db.Users.Add(user);
        db.Companies.Add(company);
        audit.Log("CompanyRegistered", nameof(Company), company.Id, new { company.Name, company.RegistrationNo, user.Email });
        await db.SaveChangesAsync();
        return Ok(new { token = tokens.Create(user, company.Id), user = await ToDto(user) });
    }

    [HttpPost("login"), AllowAnonymous]
    public async Task<IActionResult> Login(LoginRequest r)
    {
        var email = r.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email);
        if (user is null || !user.IsActive || Hasher.VerifyHashedPassword(user, user.PasswordHash, r.Password) == PasswordVerificationResult.Failed)
        {
            audit.Log("LoginFailed", nameof(User), user?.Id, new { email });
            await db.SaveChangesAsync();
            return Unauthorized(new { error = "Invalid email or password" });
        }
        user.LastLoginAt = DateTime.UtcNow;
        var companyId = await db.CompanyMembers.Where(m => m.UserId == user.Id).Select(m => (Guid?)m.CompanyId).FirstOrDefaultAsync();
        db.AuditLogs.Add(new AuditLog { UserId = user.Id, UserEmail = user.Email, Action = "Login", EntityType = nameof(User), EntityId = user.Id.ToString(), IpAddress = me.Ip });
        await db.SaveChangesAsync();
        return Ok(new { token = tokens.Create(user, companyId), user = await ToDto(user) });
    }

    [HttpGet("me"), Authorize]
    public async Task<ActionResult<UserDto>> Me()
    {
        var user = await db.Users.FindAsync(me.Id);
        return user is null ? Unauthorized() : await ToDto(user);
    }

    [HttpPost("change-password"), Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest r)
    {
        var user = await db.Users.FindAsync(me.Id) ?? throw new DomainException("User not found", 404);
        if (Hasher.VerifyHashedPassword(user, user.PasswordHash, r.CurrentPassword) == PasswordVerificationResult.Failed)
            throw new ValidationException("Current password is incorrect");
        PasswordPolicy.Check(r.NewPassword);
        user.PasswordHash = Hasher.HashPassword(user, r.NewPassword);
        audit.Log("PasswordChanged", nameof(User), user.Id);
        await db.SaveChangesAsync();
        return NoContent();
    }

    private async Task<UserDto> ToDto(User u)
    {
        var m = await db.CompanyMembers.Include(x => x.Company).FirstOrDefaultAsync(x => x.UserId == u.Id);
        return new UserDto(u.Id, u.Email, u.FullName, u.Phone, u.Roles, u.IsActive, m?.CompanyId, m?.Company?.Name, m?.Company?.Status.ToString());
    }
}

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public record AddMemberRequest([Required, EmailAddress] string Email, [Required] string FullName, string? Phone, [Required] string MemberRole, [Required] string TemporaryPassword);
public record CompanyDecision(string? Comment);

[ApiController, Route("api/companies"), Authorize]
public class CompaniesController(AppDbContext db, CurrentUser me, AuditService audit) : ControllerBase
{
    private static readonly PasswordHasher<User> Hasher = new();

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] CompanyStatus? status)
    {
        var q = db.Companies.AsQueryable();
        if (!me.IsStaff) q = q.Where(c => c.Id == me.CompanyId);
        if (status is not null) q = q.Where(c => c.Status == status);
        return Ok(await q.OrderBy(c => c.Name).Select(c => new
        {
            c.Id, c.Name, c.RegistrationNo, c.Address, c.ContactEmail, c.ContactPhone, c.Status, c.CreatedAt, c.VerifiedAt,
            MemberCount = c.Members.Count,
        }).ToListAsync());
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id)
    {
        if (!me.IsStaff && me.CompanyId != id) return Forbid();
        var c = await db.Companies.Include(x => x.Members).ThenInclude(m => m.User).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        return Ok(new
        {
            c.Id, c.Name, c.RegistrationNo, c.Address, c.ContactEmail, c.ContactPhone, c.Status, c.CreatedAt, c.VerifiedAt,
            Members = c.Members.Select(m => new { m.UserId, m.User!.FullName, m.User.Email, m.MemberRole, m.IsAuthorizedRepresentative, m.User.IsActive }),
        });
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, CompanyInput r)
    {
        var c = await db.Companies.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        if (!me.IsStaff && !c.Members.Any(m => m.UserId == me.Id && m.IsAuthorizedRepresentative)) return Forbid();
        c.Name = r.Name; c.Address = r.Address; c.ContactEmail = r.ContactEmail; c.ContactPhone = r.ContactPhone;
        if (me.IsStaff) c.RegistrationNo = r.RegistrationNo;
        audit.Log("CompanyUpdated", nameof(Company), id, r);
        await db.SaveChangesAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/verify"), Authorize(Roles = Roles.Staff)]
    public Task<IActionResult> Verify(Guid id, CompanyDecision d) => SetStatus(id, CompanyStatus.Verified, d);

    [HttpPost("{id:guid}/reject"), Authorize(Roles = Roles.Staff)]
    public Task<IActionResult> Reject(Guid id, CompanyDecision d) => SetStatus(id, CompanyStatus.Rejected, d);

    [HttpPost("{id:guid}/suspend"), Authorize(Roles = Roles.Approvers)]
    public Task<IActionResult> Suspend(Guid id, CompanyDecision d) => SetStatus(id, CompanyStatus.Suspended, d);

    private async Task<IActionResult> SetStatus(Guid id, CompanyStatus s, CompanyDecision d)
    {
        var c = await db.Companies.FindAsync(id);
        if (c is null) return NotFound();
        var from = c.Status;
        c.Status = s;
        if (s == CompanyStatus.Verified) { c.VerifiedAt = DateTime.UtcNow; c.VerifiedById = me.Id; }
        audit.Log("CompanyStatusChanged", nameof(Company), id, new { from, to = s, d.Comment });
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>Representative adds an applicant or team leader to their own company.</summary>
    [HttpPost("{id:guid}/members")]
    public async Task<IActionResult> AddMember(Guid id, AddMemberRequest r)
    {
        var c = await db.Companies.Include(x => x.Members).FirstOrDefaultAsync(x => x.Id == id);
        if (c is null) return NotFound();
        if (!me.IsInRole(Roles.Admin) && !c.Members.Any(m => m.UserId == me.Id && m.IsAuthorizedRepresentative)) return Forbid();
        if (r.MemberRole is not ("Applicant" or "TeamLeader")) throw new ValidationException("MemberRole must be Applicant or TeamLeader");
        PasswordPolicy.Check(r.TemporaryPassword);
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) throw new DomainException("Email already registered");
        var u = new User { Email = email, FullName = r.FullName, Phone = r.Phone, Roles = [r.MemberRole == "TeamLeader" ? Roles.TeamLeader : Roles.Applicant] };
        u.PasswordHash = Hasher.HashPassword(u, r.TemporaryPassword);
        db.Users.Add(u);
        db.CompanyMembers.Add(new CompanyMember { CompanyId = id, UserId = u.Id, MemberRole = r.MemberRole });
        audit.Log("CompanyMemberAdded", nameof(Company), id, new { u.Email, r.MemberRole });
        await db.SaveChangesAsync();
        return Ok(new { u.Id, u.Email });
    }
}

public record CreateStaffRequest([Required, EmailAddress] string Email, [Required] string FullName, string? Phone, [Required] List<string> Roles, [Required] string TemporaryPassword);
public record SetRolesRequest(List<string> Roles, bool IsActive);

[ApiController, Route("api/users"), Authorize(Roles = Roles.Admin)]
public class UsersController(AppDbContext db, AuditService audit) : ControllerBase
{
    private static readonly PasswordHasher<User> Hasher = new();

    [HttpGet]
    public async Task<IActionResult> List() => Ok(await db.Users.OrderBy(u => u.Email)
        .Select(u => new { u.Id, u.Email, u.FullName, u.Phone, u.Roles, u.IsActive, u.CreatedAt, u.LastLoginAt }).ToListAsync());

    [HttpPost]
    public async Task<IActionResult> CreateStaff(CreateStaffRequest r)
    {
        if (r.Roles.Count == 0 || r.Roles.Any(x => !Domain.Roles.All.Contains(x))) throw new ValidationException("Invalid roles");
        PasswordPolicy.Check(r.TemporaryPassword);
        var email = r.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email)) throw new DomainException("Email already registered");
        var u = new User { Email = email, FullName = r.FullName, Phone = r.Phone, Roles = r.Roles };
        u.PasswordHash = Hasher.HashPassword(u, r.TemporaryPassword);
        db.Users.Add(u);
        audit.Log("UserCreated", nameof(User), u.Id, new { u.Email, u.Roles });
        await db.SaveChangesAsync();
        return Ok(new { u.Id });
    }

    [HttpPut("{id:guid}/roles")]
    public async Task<IActionResult> SetRoles(Guid id, SetRolesRequest r)
    {
        var u = await db.Users.FindAsync(id);
        if (u is null) return NotFound();
        if (r.Roles.Any(x => !Domain.Roles.All.Contains(x))) throw new ValidationException("Invalid roles");
        audit.Log("UserRolesChanged", nameof(User), id, new { from = u.Roles, to = r.Roles, wasActive = u.IsActive, isActive = r.IsActive });
        u.Roles = r.Roles;
        u.IsActive = r.IsActive;
        await db.SaveChangesAsync();
        return NoContent();
    }
}

[ApiController, Route("api/officers"), Authorize(Roles = Roles.Staff)]
public class OfficersController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Officers() => Ok(await db.Users
        .Where(u => u.IsActive && (u.Roles.Contains(Domain.Roles.Officer) || u.Roles.Contains(Domain.Roles.Supervisor)))
        .Select(u => new { u.Id, u.FullName, u.Email, u.Roles }).ToListAsync());
}
