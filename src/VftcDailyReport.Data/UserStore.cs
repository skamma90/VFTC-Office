using Microsoft.EntityFrameworkCore;
using VftcDailyReport.Shared.Models;

namespace VftcDailyReport.Data;

/// <summary>Users: signing in, passwords, and the admin's user management. Every rule is checked here, on the server.</summary>
public sealed class UserStore(IDbContextFactory<AppDbContext> dbFactory)
{
    public const int MinPasswordLength = 6;
    private const int BcryptWorkFactor = 11;

    // A real hash to compare against when the e-mail is unknown, so both failures take the same time.
    private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("not-a-real-password", BcryptWorkFactor);

    public static UserInfo ToInfo(AppUser u) => new(u.Id, u.FullName, u.Email, u.Designation, u.Role,
        u.Role == UserRole.Admin ? [] : u.AllowedModules.ToList(),
        u.Role == UserRole.Admin ? [] : u.Permissions.Where(Perm.IsKnown).ToList());

    public static UserDto ToDto(AppUser u) => new()
    {
        Id = u.Id, FullName = u.FullName, Email = u.Email, Mobile = u.Mobile, Designation = u.Designation, Role = u.Role,
        AllowedModules = [.. u.AllowedModules], Permissions = [.. u.Permissions.Where(Perm.IsKnown)], IsActive = u.IsActive,
        CreatedAt = u.CreatedAtUtc,
    };

    /// <summary>
    /// The user if the login (e-mail or mobile number) and password match an active account; otherwise the reason
    /// (a resource key).
    /// </summary>
    public async Task<(UserInfo? User, string? ErrorKey)> AuthenticateAsync(string login, string password)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        AppUser? user;
        if (MobileNumber.LooksLikeMobile(login))
        {
            var mobile = MobileNumber.Normalize(login);
            user = mobile is null ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Mobile == mobile);
        }
        else
        {
            var normalized = AppUser.Normalize(login ?? "");
            user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        }
        var ok = BCrypt.Net.BCrypt.Verify(password ?? "", user?.PasswordHash ?? DummyHash);
        if (user is null || !ok) return (null, "Login_Failed");
        if (!user.IsActive) return (null, "Login_Inactive");
        return (ToInfo(user), null);
    }

    /// <summary>The current state of an account (permissions included), or null if it is gone or inactive.</summary>
    public async Task<UserInfo?> GetActiveAsync(int id)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id);
        return user is { IsActive: true } ? ToInfo(user) : null;
    }

    public async Task ChangePasswordAsync(int userId, string current, string newPassword)
    {
        if ((newPassword ?? "").Length < MinPasswordLength) throw new AppException("Error_PasswordTooShort");
        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId) ?? throw new AppException("Error_UserNotFound");
        if (!BCrypt.Net.BCrypt.Verify(current ?? "", user.PasswordHash)) throw new AppException("Error_CurrentPasswordWrong");
        user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(newPassword, BcryptWorkFactor);
        user.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    #region Admin

    public async Task<IReadOnlyList<UserDto>> ListAsync(UserInfo actor)
    {
        RequireManager(actor);
        await using var db = await dbFactory.CreateDbContextAsync();
        var users = await db.Users.AsNoTracking().OrderByDescending(u => u.IsActive).ThenBy(u => u.FullName).ToListAsync();
        return users.Select(ToDto).ToList();
    }

    public async Task<UserDto> CreateAsync(UserInfo actor, UserEditModel model)
    {
        RequireManager(actor);
        Validate(model, requirePassword: true);
        CheckGrants(actor, model, previous: null);
        await using var db = await dbFactory.CreateDbContextAsync();
        var normalized = AppUser.Normalize(model.Email);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized)) throw new AppException("Error_EmailTaken");
        var mobile = MobileNumber.Normalize(model.Mobile);
        if (mobile is not null && await db.Users.AnyAsync(u => u.Mobile == mobile)) throw new AppException("Error_MobileTaken");

        var user = new AppUser
        {
            CreatedAtUtc = DateTime.UtcNow,
            CreatedById = actor.Id,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password, BcryptWorkFactor),
        };
        Apply(user, model);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return ToDto(user);
    }

    public async Task<UserDto> UpdateAsync(UserInfo actor, int id, UserEditModel model)
    {
        RequireManager(actor);
        Validate(model, requirePassword: false);
        if (id == actor.Id && (model.Role != UserRole.Admin || !model.IsActive))
            throw new AppException("Error_CannotLockSelf");

        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id) ?? throw new AppException("Error_UserNotFound");
        var normalized = AppUser.Normalize(model.Email);
        if (normalized != user.NormalizedEmail && await db.Users.AnyAsync(u => u.NormalizedEmail == normalized))
            throw new AppException("Error_EmailTaken");
        var mobile = MobileNumber.Normalize(model.Mobile);
        if (mobile is not null && await db.Users.AnyAsync(u => u.Id != id && u.Mobile == mobile))
            throw new AppException("Error_MobileTaken");
        CheckGrants(actor, model, user);

        Apply(user, model);
        if (!string.IsNullOrEmpty(model.Password))
            user.PasswordHash = BCrypt.Net.BCrypt.HashPassword(model.Password, BcryptWorkFactor);
        user.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return ToDto(user);
    }

    private static void Apply(AppUser user, UserEditModel model)
    {
        user.FullName = model.FullName.Trim();
        user.Email = model.Email.Trim();
        user.NormalizedEmail = AppUser.Normalize(model.Email);
        user.Mobile = MobileNumber.Normalize(model.Mobile);
        user.Designation = model.Designation.Trim();
        user.Role = model.Role;
        user.AllowedModules = model.AllowedModules.Where(ModuleCatalog.IsValidKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        user.Permissions = model.Role == UserRole.Admin ? [] : model.Permissions.Where(Perm.IsKnown).Distinct().ToList();
        user.IsActive = model.IsActive;
    }

    private static void Validate(UserEditModel model, bool requirePassword)
    {
        if (string.IsNullOrWhiteSpace(model.FullName) || string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.Designation))
            throw new AppException("Users_FillRequired");
        if (!model.Email.Contains('@')) throw new AppException("Error_EmailInvalid");
        if (!string.IsNullOrWhiteSpace(model.Mobile) && !MobileNumber.IsValid(MobileNumber.Normalize(model.Mobile)))
            throw new AppException("Error_MobileInvalid");
        if (requirePassword && string.IsNullOrEmpty(model.Password)) throw new AppException("Users_PasswordRequired");
        if (!string.IsNullOrEmpty(model.Password) && model.Password.Length < MinPasswordLength)
            throw new AppException("Error_PasswordTooShort");
    }

    private static void RequireManager(UserInfo actor)
    {
        if (!actor.Can(Perm.UsersManage)) throw new AppException("NotAllowed");
    }

    /// <summary>
    /// A user manager who is not an admin cannot make or touch admins, and can grant only the permissions they hold
    /// themselves (ones the user already had are kept as they were).
    /// </summary>
    private static void CheckGrants(UserInfo actor, UserEditModel model, AppUser? previous)
    {
        if (actor.IsAdmin) return;
        if (model.Role == UserRole.Admin || previous?.Role == UserRole.Admin) throw new AppException("NotAllowed");
        var had = previous?.Permissions ?? [];
        if (model.Permissions.Where(Perm.IsKnown).Any(p => !actor.Can(p) && !had.Contains(p))) throw new AppException("NotAllowed");
        if (had.Any(p => Perm.IsKnown(p) && !actor.Can(p) && !model.Permissions.Contains(p))) throw new AppException("NotAllowed");
    }

    #endregion

    /// <summary>
    /// First start: creates the configured administrator when there is no active admin at all, so the office can
    /// always get in. Does nothing once an admin exists.
    /// </summary>
    public async Task EnsureAdminAsync(string? email, string? password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;
        await using var db = await dbFactory.CreateDbContextAsync();
        if (await db.Users.AnyAsync(u => u.Role == UserRole.Admin && u.IsActive)) return;

        var normalized = AppUser.Normalize(email);
        var existing = await db.Users.FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
        if (existing is not null)
        {
            existing.Role = UserRole.Admin;
            existing.IsActive = true;
        }
        else
        {
            db.Users.Add(new AppUser
            {
                FullName = "Admin User", Email = email.Trim(), NormalizedEmail = normalized, Designation = "Administrator",
                Role = UserRole.Admin, AllowedModules = [], IsActive = true,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, BcryptWorkFactor), CreatedAtUtc = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync();
    }
}
