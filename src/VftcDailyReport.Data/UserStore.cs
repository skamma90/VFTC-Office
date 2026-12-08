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
        u.Role == UserRole.Admin || u.CanPrintLetter);

    public static UserDto ToDto(AppUser u) => new()
    {
        Id = u.Id, FullName = u.FullName, Email = u.Email, Designation = u.Designation, Role = u.Role,
        AllowedModules = [.. u.AllowedModules], CanPrintLetter = u.CanPrintLetter, IsActive = u.IsActive,
        CreatedAt = u.CreatedAtUtc,
    };

    /// <summary>The user if the e-mail and password match an active account; otherwise the reason (a resource key).</summary>
    public async Task<(UserInfo? User, string? ErrorKey)> AuthenticateAsync(string email, string password)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var normalized = AppUser.Normalize(email);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == normalized);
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
        RequireAdmin(actor);
        await using var db = await dbFactory.CreateDbContextAsync();
        var users = await db.Users.AsNoTracking().OrderByDescending(u => u.IsActive).ThenBy(u => u.FullName).ToListAsync();
        return users.Select(ToDto).ToList();
    }

    public async Task<UserDto> CreateAsync(UserInfo actor, UserEditModel model)
    {
        RequireAdmin(actor);
        Validate(model, requirePassword: true);
        await using var db = await dbFactory.CreateDbContextAsync();
        var normalized = AppUser.Normalize(model.Email);
        if (await db.Users.AnyAsync(u => u.NormalizedEmail == normalized)) throw new AppException("Error_EmailTaken");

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
        RequireAdmin(actor);
        Validate(model, requirePassword: false);
        if (id == actor.Id && (model.Role != UserRole.Admin || !model.IsActive))
            throw new AppException("Error_CannotLockSelf");

        await using var db = await dbFactory.CreateDbContextAsync();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id) ?? throw new AppException("Error_UserNotFound");
        var normalized = AppUser.Normalize(model.Email);
        if (normalized != user.NormalizedEmail && await db.Users.AnyAsync(u => u.NormalizedEmail == normalized))
            throw new AppException("Error_EmailTaken");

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
        user.Designation = model.Designation.Trim();
        user.Role = model.Role;
        user.AllowedModules = model.AllowedModules.Where(ModuleCatalog.IsValidKey).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        user.CanPrintLetter = model.CanPrintLetter;
        user.IsActive = model.IsActive;
    }

    private static void Validate(UserEditModel model, bool requirePassword)
    {
        if (string.IsNullOrWhiteSpace(model.FullName) || string.IsNullOrWhiteSpace(model.Email) || string.IsNullOrWhiteSpace(model.Designation))
            throw new AppException("Users_FillRequired");
        if (!model.Email.Contains('@')) throw new AppException("Error_EmailInvalid");
        if (requirePassword && string.IsNullOrEmpty(model.Password)) throw new AppException("Users_PasswordRequired");
        if (!string.IsNullOrEmpty(model.Password) && model.Password.Length < MinPasswordLength)
            throw new AppException("Error_PasswordTooShort");
    }

    private static void RequireAdmin(UserInfo actor)
    {
        if (!actor.IsAdmin) throw new AppException("NotAllowed");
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
                Role = UserRole.Admin, AllowedModules = [], CanPrintLetter = true, IsActive = true,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(password, BcryptWorkFactor), CreatedAtUtc = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync();
    }
}
