using System.Security.Claims;
using System.Text.Json;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.JSInterop;

namespace CampusFlow.Web.Core;

/// <summary>The signed-in user, kept in localStorage so a reload stays signed in.</summary>
public class Session(IJSRuntime js) : AuthenticationStateProvider
{
    private const string Key = "cf.session";
    private readonly IJSInProcessRuntime _js = (IJSInProcessRuntime)js;

    /// <summary>Always read from storage, because another tab may have refreshed the tokens.</summary>
    public AuthResponse? Current
    {
        get
        {
            var raw = _js.Invoke<string?>("localStorage.getItem", Key);
            if (string.IsNullOrEmpty(raw)) return null;
            try { return JsonSerializer.Deserialize<AuthResponse>(raw, ApiClient.Json); } catch (JsonException) { return null; }
        }
    }

    public UserDto? User => Current?.User;

    public void Store(AuthResponse auth)
    {
        _js.InvokeVoid("localStorage.setItem", Key, JsonSerializer.Serialize(auth, ApiClient.Json));
    }

    public void SignIn(AuthResponse auth)
    {
        Store(auth);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    public void SignOut()
    {
        _js.InvokeVoid("localStorage.removeItem", Key);
        NotifyAuthenticationStateChanged(GetAuthenticationStateAsync());
    }

    public override Task<AuthenticationState> GetAuthenticationStateAsync()
    {
        var user = User;
        var identity = user == null ? new ClaimsIdentity() : new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, user.FullName), new Claim(ClaimTypes.Role, user.Role.ToString())], "token");
        return Task.FromResult(new AuthenticationState(new ClaimsPrincipal(identity)));
    }

    public static string HomeFor(UserRole role) => role == UserRole.Student ? "/dashboard" : "/manage";
}
