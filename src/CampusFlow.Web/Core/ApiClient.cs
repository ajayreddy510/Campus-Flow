using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using CampusFlow.Shared;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.JSInterop;

namespace CampusFlow.Web.Core;

/// <summary>A failed call, with a message that can be shown as it is.</summary>
public class ApiError(string message, int status = 0) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>Every call to the backend goes through here: tokens, refresh, errors and slow-start notice.</summary>
public class ApiClient(HttpClient http, Session session, IJSRuntime js)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private Task<bool>? _refreshing;
    private int _slow;

    public bool IsSlow => _slow > 0;
    public event Action? SlowChanged;

    public Task<T> Get<T>(string path) => Send<T>(HttpMethod.Get, path, null);
    public Task<T> Post<T>(string path, object? body = null) => Send<T>(HttpMethod.Post, path, body);
    public async Task Post(string path, object? body = null) => (await Send(HttpMethod.Post, path, () => Body(body))).Dispose();
    public async Task Put(string path, object body) => (await Send(HttpMethod.Put, path, () => Body(body))).Dispose();
    public async Task Delete(string path) => (await Send(HttpMethod.Delete, path, () => null)).Dispose();

    public async Task<T> Upload<T>(string path, string fileName, byte[] content)
    {
        using var res = await Send(HttpMethod.Post, path, () => new MultipartFormDataContent { { new ByteArrayContent(content), "file", fileName } });
        return (await res.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>Form fields with an optional file.</summary>
    public async Task<T> UploadForm<T>(string path, Dictionary<string, string> fields, string? fileName, byte[]? content)
    {
        using var res = await Send(HttpMethod.Post, path, () =>
        {
            var form = new MultipartFormDataContent();
            foreach (var (name, value) in fields) form.Add(new StringContent(value), name);
            if (content != null) form.Add(new ByteArrayContent(content), "file", fileName ?? "file");
            return form;
        });
        return (await res.Content.ReadFromJsonAsync<T>(Json))!;
    }

    /// <summary>Fetches a private file and returns an address this page can show. Release it with campusflow.dropUrl.</summary>
    public async Task<string> OpenFile(string path, string type)
    {
        using var res = await Send(HttpMethod.Get, path, () => null);
        using var stream = new DotNetStreamReference(new MemoryStream(await res.Content.ReadAsByteArrayAsync()));
        return await js.InvokeAsync<string>("campusflow.openUrl", stream, type);
    }

    public async Task Upload(string path, string fileName, byte[] content) =>
        (await Send(HttpMethod.Post, path, () => new MultipartFormDataContent { { new ByteArrayContent(content), "file", fileName } })).Dispose();

    public async Task Download(string path, string fallbackName)
    {
        using var res = await Send(HttpMethod.Get, path, () => null);
        var name = res.Content.Headers.ContentDisposition?.FileNameStar ?? res.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? fallbackName;
        using var stream = new DotNetStreamReference(new MemoryStream(await res.Content.ReadAsByteArrayAsync()));
        await js.InvokeVoidAsync("campusflow.download", name, stream);
    }

    public async Task SignOut()
    {
        var token = session.Current?.RefreshToken;
        // Drop this browser's push subscription first, so the next person here does not get these alerts.
        try
        {
            if (await js.InvokeAsync<string?>("campusflow.pushUnsubscribe") is { } endpoint) await Delete($"me/push?endpoint={Uri.EscapeDataString(endpoint)}");
        }
        catch (Exception ex) when (ex is ApiError or JSException) { }
        session.SignOut();
        if (token == null) return;
        try { await Post("auth/logout", new RefreshRequest { RefreshToken = token }); } catch (ApiError) { }
    }

    private async Task<T> Send<T>(HttpMethod method, string path, object? body)
    {
        using var res = await Send(method, path, () => Body(body));
        return (await res.Content.ReadFromJsonAsync<T>(Json))!;
    }

    private static HttpContent? Body(object? body) => body == null ? null : JsonContent.Create(body, body.GetType(), options: Json);

    private async Task<HttpResponseMessage> Send(HttpMethod method, string path, Func<HttpContent?> content)
    {
        var anonymous = path.StartsWith("auth/") && !path.EndsWith("change-password");
        if (!anonymous && session.Current is { } s && s.ExpiresAt < DateTime.UtcNow.AddSeconds(60)) await Refresh();

        var res = await Raw(method, path, content, anonymous);
        if (res.StatusCode == HttpStatusCode.Unauthorized && !anonymous)
        {
            res.Dispose();
            if (await Refresh()) res = await Raw(method, path, content, false);
            else throw new ApiError("Your session has ended. Sign in again.", 401);
        }
        if (res.IsSuccessStatusCode) return res;

        var message = "Something went wrong. Please try again.";
        try
        {
            var problem = await res.Content.ReadFromJsonAsync<JsonElement>(Json);
            if (problem.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title) message = title;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException) { }
        var status = (int)res.StatusCode;
        res.Dispose();
        throw new ApiError(message, status);
    }

    private async Task<HttpResponseMessage> Raw(HttpMethod method, string path, Func<HttpContent?> content, bool anonymous)
    {
        using var req = new HttpRequestMessage(method, "api/v1/" + path) { Content = content() };
        if (!anonymous && session.Current is { } s) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.AccessToken);
        var call = http.SendAsync(req);
        var slow = false;
        try
        {
            if (await Task.WhenAny(call, Task.Delay(3500)) != call) { slow = true; _slow++; SlowChanged?.Invoke(); }
            return await call;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new ApiError("Cannot reach the server. Check your connection and try again.");
        }
        finally
        {
            if (slow) { _slow--; SlowChanged?.Invoke(); }
        }
    }

    /// <summary>Several calls can hit an expired token together, but only one refresh runs.</summary>
    private async Task<bool> Refresh()
    {
        _refreshing ??= RefreshOnce();
        try { return await _refreshing; } finally { _refreshing = null; }
    }

    private async Task<bool> RefreshOnce()
    {
        if (session.Current is not { } s) return false;
        using var res = await Raw(HttpMethod.Post, "auth/refresh", () => Body(new RefreshRequest { RefreshToken = s.RefreshToken }), true);
        if (res.IsSuccessStatusCode)
        {
            session.Store((await res.Content.ReadFromJsonAsync<AuthResponse>(Json))!);
            return true;
        }
        // Only a clear refusal ends the session; a server hiccup should not sign anyone out.
        if (res.StatusCode == HttpStatusCode.Unauthorized) session.SignOut();
        return false;
    }
}
