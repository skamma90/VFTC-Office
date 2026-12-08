using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Caching.Memory;
using VftcDailyReport.Data;
using VftcDailyReport.Shared.Models;
using VftcDailyReport.Shared.Services;

namespace VftcDailyReport.Web.Services;

/// <summary>
/// One-time tickets that carry a successful sign-in from the interactive login page (running over SignalR, which
/// can't set cookies) to a normal HTTP request that can. A ticket lives two minutes and works once.
/// </summary>
public sealed class LoginTicketStore(IMemoryCache cache)
{
    public string Issue(int userId)
    {
        var ticket = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        cache.Set(Key(ticket), userId, TimeSpan.FromMinutes(2));
        return ticket;
    }

    public int? Redeem(string? ticket)
    {
        if (string.IsNullOrEmpty(ticket) || !cache.TryGetValue(Key(ticket), out int userId)) return null;
        cache.Remove(Key(ticket));
        return userId;
    }

    private static string Key(string ticket) => "login-ticket:" + ticket;
}

/// <summary>The web session: the auth cookie says who; the database says what they may do (read fresh).</summary>
public sealed class WebSessionService(
    AuthenticationStateProvider auth,
    UserStore users,
    LoginTicketStore tickets,
    NavigationManager nav) : ISessionService
{
    private bool _initialized;

    public UserInfo? CurrentUser { get; private set; }
    public event Action? Changed;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        var id = await CookieUserIdAsync();
        CurrentUser = id is { } userId ? await users.GetActiveAsync(userId) : null;
    }

    /// <summary>
    /// The signed-in user as the database has them now — so a permission change or deactivation applies at once,
    /// not at the next sign-in. Throws if no longer signed in or allowed.
    /// </summary>
    public async Task<UserInfo> GetActorAsync()
    {
        var id = await CookieUserIdAsync() ?? throw new AppException("Error_SignedOut");
        var user = await users.GetActiveAsync(id);
        if (user is null)
        {
            CurrentUser = null;
            Changed?.Invoke();
            throw new AppException("Error_SignedOut");
        }
        CurrentUser = user;
        return user;
    }

    public async Task<string?> LoginAsync(string email, string password, string? returnUrl)
    {
        var (user, error) = await users.AuthenticateAsync(email, password);
        if (user is null) return error;
        var ticket = tickets.Issue(user.Id);
        nav.NavigateTo($"auth/complete?ticket={ticket}&returnUrl={Uri.EscapeDataString(returnUrl ?? "")}", forceLoad: true);
        return null;
    }

    public Task LogoutAsync()
    {
        nav.NavigateTo("auth/logout", forceLoad: true);
        return Task.CompletedTask;
    }

    public async Task ChangePasswordAsync(string currentPassword, string newPassword)
    {
        var actor = await GetActorAsync();
        await users.ChangePasswordAsync(actor.Id, currentPassword, newPassword);
    }

    private async Task<int?> CookieUserIdAsync()
    {
        var state = await auth.GetAuthenticationStateAsync();
        return int.TryParse(state.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }
}
