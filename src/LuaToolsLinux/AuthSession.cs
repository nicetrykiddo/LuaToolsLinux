using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LuaToolsLinux;

internal sealed class AuthSession : IDisposable
{
    internal const string Supabase = "https://db.lua.tools";
    internal const string Api = "https://lua.tools";
    internal const string PublicKey = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpYXQiOjE3NzYwMzkzNzYsImV4cCI6MTg5MzQ1NjAwMCwicm9sZSI6ImFub24iLCJpc3MiOiJzdXBhYmFzZSJ9.f_-K38u3odjltP-g_67FVmG32Vg-_-k-lNBvIaVUVBM";
    private const string Callback = "http://localhost:53789/callback";

    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(40) };
    private readonly SessionStore store;
    public string? PersistenceWarning { get; private set; }
    public event Action? StateChanged;

    public AuthSession(SessionStore? sessionStore = null)
    {
        store = sessionStore ?? new SessionStore();
        var saved = store.Load();
        if (saved is null) return;
        accessToken = saved.AccessToken;
        refreshToken = saved.RefreshToken;
        expiresAt = saved.ExpiresAt;
        Email = saved.Email;
    }
    private readonly SemaphoreSlim refreshGate = new(1, 1);
    private string? accessToken;
    private string? refreshToken;
    private DateTimeOffset expiresAt;

    public string? Email { get; private set; }
    public bool SignedIn => refreshToken is not null;

    private static string Read(JsonElement element, string key)
    {
        if (element.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String)
            return value.GetString() ?? "";
        return "";
    }

    public async Task SignInWithCodeAsync(string code, CancellationToken ct = default)
    {
        code = code.Trim().ToUpperInvariant();
        if (code.Length is < 4 or > 16 || !code.All(char.IsLetterOrDigit))
            throw new ArgumentException("Enter a valid Discord login code.");
        using var request = new HttpRequestMessage(HttpMethod.Post, Api + "/api/auth/code/redeem")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { code }), Encoding.UTF8, "application/json")
        };
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Login code rejected or expired (HTTP " + (int)response.StatusCode + ").");
        using var payload = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        string tokenHash = Read(payload.RootElement, "token");
        if (string.IsNullOrWhiteSpace(tokenHash)) throw new InvalidDataException("Login response did not contain a token.");
        using var verify = Request(HttpMethod.Post, Supabase + "/auth/v1/verify",
            new { type = "magiclink", token_hash = tokenHash });
        using var verifyResponse = await http.SendAsync(verify, ct);
        await ApplyResponse(verifyResponse, ct);
    }

    public async Task SignInWithDiscordAsync(CancellationToken ct = default)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var authorize = $"{Supabase}/auth/v1/authorize?provider=discord&redirect_to={Uri.EscapeDataString(Callback)}&code_challenge={challenge}&code_challenge_method=s256";
        using var listener = new HttpListener();
        listener.Prefixes.Add("http://localhost:53789/");
        listener.Start();
        SteamActions.OpenWeb(authorize);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        while (true)
        {
            var context = await listener.GetContextAsync().WaitAsync(timeout.Token);
            var url = context.Request.Url;
            if (url?.AbsolutePath != "/callback")
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                continue;
            }
            var query = System.Web.HttpUtility.ParseQueryString(url.Query);
            string? error = query.Get("error_description") ?? query.Get("error");
            string? code = query.Get("code");
            if (code is null && error is null)
            {
                context.Response.StatusCode = 404;
                context.Response.Close();
                continue;
            }
            string message;
            try
            {
                if (code is null) throw new InvalidOperationException(error ?? "OAuth code missing.");
                using var request = Request(HttpMethod.Post, Supabase + "/auth/v1/token?grant_type=pkce",
                    new { auth_code = code, code_verifier = verifier });
                using var response = await http.SendAsync(request, timeout.Token);
                await ApplyResponse(response, timeout.Token);
                message = "LuaTools authentication verified. Return to the app.";
            }
            catch (Exception ex)
            {
                message = "LuaTools authentication failed. Return to the app for details.";
                context.Response.StatusCode = 400;
                var errorBytes = Encoding.UTF8.GetBytes(message);
                context.Response.ContentType = "text/plain; charset=utf-8";
                context.Response.ContentLength64 = errorBytes.Length;
                await context.Response.OutputStream.WriteAsync(errorBytes, timeout.Token);
                context.Response.Close();
                throw new InvalidOperationException("Login did not complete: " + ex.Message, ex);
            }
            var bytes = Encoding.UTF8.GetBytes(message);
            context.Response.ContentType = "text/plain; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, timeout.Token);
            context.Response.Close();
            listener.Stop();
            return;
        }
    }

    public async Task<string> ValidTokenAsync(CancellationToken ct = default)
    {
        if (refreshToken is null) throw new InvalidOperationException("Sign in to LuaTools first.");
        if (expiresAt > DateTimeOffset.UtcNow.AddMinutes(2)) return accessToken!;
        await refreshGate.WaitAsync(ct);
        try
        {
            if (expiresAt <= DateTimeOffset.UtcNow.AddMinutes(2))
            {
                using var request = Request(HttpMethod.Post, Supabase + "/auth/v1/token?grant_type=refresh_token",
                    new { refresh_token = refreshToken });
                using var response = await http.SendAsync(request, ct);
                await ApplyResponse(response, ct);
            }
        }
        finally { refreshGate.Release(); }
        return accessToken!;
    }

    private static HttpRequestMessage Request(HttpMethod method, string url, object body)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.TryAddWithoutValidation("apikey", PublicKey);
        request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return request;
    }

    internal sealed record ParsedToken(string AccessToken, string RefreshToken, int ExpiresIn, string? Email);

    internal static ParsedToken ParseTokenPayload(string body)
    {
        using var payload = JsonDocument.Parse(body);
        var value = payload.RootElement;
        if (value.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Authentication endpoint returned a non-object response.");
        if (value.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            value = data;
        if (value.TryGetProperty("session", out var session) && session.ValueKind == JsonValueKind.Object)
            value = session;

        string access = Read(value, "access_token");
        string refresh = Read(value, "refresh_token");
        if (string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh))
        {
            string code = Read(value, "error_code");
            if (code.Length == 0) code = Read(value, "code");
            if (code.Length > 60) code = code[..60];
            string fields = string.Join(", ", value.EnumerateObject()
                .Select(p => p.Name).Where(name => name.Length < 40).Take(16));
            var message = "Authentication endpoint did not return a usable session. " +
                $"Access token: {(access.Length > 0 ? "present" : "missing")}; " +
                $"refresh token: {(refresh.Length > 0 ? "present" : "missing")}; " +
                (code.Length == 0 ? "" : "error code: " + code + "; ") +
                "response fields: " + fields + ". No token values were logged.";
            throw new InvalidDataException(message);
        }
        int expires = value.TryGetProperty("expires_in", out var seconds) &&
            seconds.ValueKind == JsonValueKind.Number && seconds.TryGetInt32(out var amount)
            ? Math.Max(0, amount) : 3600;
        string? email = value.TryGetProperty("user", out var user) && user.ValueKind == JsonValueKind.Object
            ? Read(user, "email") : null;
        return new ParsedToken(access, refresh, expires, email);
    }

    private async Task ApplyResponse(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("Authentication failed (HTTP " + (int)response.StatusCode + ").");
        var json = await response.Content.ReadAsStringAsync(ct);
        var parsed = ParseTokenPayload(json);
        accessToken = parsed.AccessToken;
        refreshToken = parsed.RefreshToken;
        expiresAt = DateTimeOffset.UtcNow.AddSeconds(parsed.ExpiresIn);
        Email = parsed.Email ?? Email;
        PersistenceWarning = null;
        try { store.Save(new StoredSession(accessToken!, refreshToken!, expiresAt, Email)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppPaths.Log(ex);
            PersistenceWarning = "Session could not be saved and will expire when you close LuaTools: " + ex.Message;
        }
        StateChanged?.Invoke();
    }

    public void SignOut()
    {
        accessToken = refreshToken = Email = null;
        expiresAt = default;
        PersistenceWarning = null;
        try { store.Delete(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppPaths.Log(ex); }
        StateChanged?.Invoke();
    }

    private static string Base64Url(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public void Dispose()
    {
        accessToken = refreshToken = Email = null;
        http.Dispose();
        refreshGate.Dispose();
    }
}
