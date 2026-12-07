namespace PackWhisper.Server.Security;

/// <summary>
/// Guards every request to the local server (section 2):
/// 1. The Host header must be the loopback address we bound to — blocks DNS-rebinding
///    attacks where a web page in some browser points evil.com at 127.0.0.1.
/// 2. A cross-site Origin header is rejected.
/// 3. The request must carry the per-launch token: as the session cookie that the launch
///    URL (<c>/?pw_token=…</c>) sets, or as the <c>X-PackWhisper-Token</c> header.
/// Only the app window (and a browser the user explicitly opens via "open in browser")
/// ever learns the launch URL.
/// </summary>
public sealed class AccessTokenMiddleware(RequestDelegate next, AccessToken token, LoopbackEndpoint endpoint)
{
    public const string CookieName = "pw_session";
    public const string HeaderName = "X-PackWhisper-Token";
    public const string QueryName = "pw_token";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!endpoint.IsAllowedHost(context.Request.Host))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var origin = context.Request.Headers.Origin.ToString();
        if (!string.IsNullOrEmpty(origin) && !endpoint.IsAllowedOrigin(origin))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // Launch URL: exchange the query token for an HttpOnly cookie and drop it from the address bar.
        if (context.Request.Query.TryGetValue(QueryName, out var queryToken) && token.Matches(queryToken))
        {
            context.Response.Cookies.Append(CookieName, token.Value, new CookieOptions
            {
                HttpOnly = true,
                SameSite = SameSiteMode.Strict,
                Path = "/",
                IsEssential = true,
            });
            context.Response.Redirect(context.Request.PathBase + context.Request.Path);
            return;
        }

        if (token.Matches(context.Request.Cookies[CookieName]) || token.Matches(context.Request.Headers[HeaderName]))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
    }
}

/// <summary>The address/port Kestrel is listening on (known after start).</summary>
public sealed class LoopbackEndpoint
{
    public int Port { get; set; }

    public bool IsAllowedHost(HostString host) =>
        host.HasValue && (host.Port == Port || Port == 0) &&
        (host.Host == "127.0.0.1" || host.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host.Host == "[::1]");

    public bool IsAllowedOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == "http" &&
        IsAllowedHost(new HostString(uri.Host == "::1" ? "[::1]" : uri.Host, uri.Port));
}
