using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Caching.Memory;

namespace SorteFederation.IntegrationsApi;
 
public sealed class LogoUnityConnector(IHttpClientFactory clients) : IDisposable
{
    private sealed record Session(string Token);
    private readonly MemoryCache sessions = new(new MemoryCacheOptions { SizeLimit = 1024 });
    private readonly SemaphoreSlim loginGate = new(1, 1);

    private static string Required(IConfiguration config, string key) => config[key] is { Length: > 0 } value ? value :
        throw new ConnectorFailure(503, "Logo credentials are not configured.");

    private static Uri Root(IConfiguration config)
    {
        if (!Uri.TryCreate(config["BaseAddress"], UriKind.Absolute, out var root) || root.Scheme != "https" || root.UserInfo.Length > 0 || root.Query.Length > 0 || root.Fragment.Length > 0 || !root.AbsolutePath.EndsWith("/api/v1/", StringComparison.OrdinalIgnoreCase))
            throw new ConnectorFailure(503, "Logo BaseAddress must be a trusted HTTPS /api/v1/ endpoint."); return root;
    }

    private static string CacheKey(Guid tenant, IConfigurationSection connection)
    {
        var secret = string.Join('\n', connection["BaseAddress"], connection["Username"], connection["Password"], connection["FirmNo"], connection["ClientId"], connection["ClientSecret"]);
        return $"{tenant:N}:{connection.Key}:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    private async Task<Session> AuthenticateAsync(Guid tenant, IConfigurationSection connection, CancellationToken ct)
    {
        var key = CacheKey(tenant, connection); if (sessions.TryGetValue<Session>(key, out var cached)) return cached!;

        if (!await loginGate.WaitAsync(TimeSpan.FromSeconds(1), ct)) throw new ConnectorFailure(429, "Logo login capacity reached.");
        try
        {
            if (sessions.TryGetValue<Session>(key, out cached)) return cached!;
            var firm = Required(connection, "FirmNo");

            if (!int.TryParse(firm, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 999) throw new ConnectorFailure(503, "Logo firm number is invalid.");

            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Root(connection), "token"));

            request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Required(connection, "ClientId") + ":" + Required(connection, "ClientSecret"))));

            request.Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "password", ["username"] = Required(connection, "Username"), ["password"] = Required(connection, "Password"), ["firmno"] = firm });

            using var response = await clients.CreateClient("logo-native").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);

            if (!response.IsSuccessStatusCode) throw new ConnectorFailure(503, "Logo authentication was rejected.");

            var json = await ReadJsonAsync(response, ct); var token = json.GetProperty("access_token").GetString();

            if (string.IsNullOrEmpty(token) || token.Length > 16384 || token.Any(char.IsControl)) throw new ConnectorFailure(502, "Logo returned an invalid access token.");

            var seconds = 1200;
            if (json.TryGetProperty("expires_in", out var expiry) && int.TryParse(expiry.ToString(), out var parsed)) seconds = Math.Clamp(parsed - 30, 1, 3600);

            var session = new Session(token); sessions.Set(key, session, new MemoryCacheEntryOptions { Size = 1, AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(seconds) }); return session;
        }
        finally
        {
            loginGate.Release();
        }
    }

    public async Task<JsonElement> InvokeAsync(Guid tenant, IConfigurationSection connection, IConfigurationSection operation, JsonElement parameters, string? key, CancellationToken ct)
    {
        var root = Root(connection); var method = operation["Method"] ?? "GET";

        if (method is not ("GET" or "POST" or "PUT" or "PATCH" or "DELETE")) throw new ConnectorFailure(503, "Unsupported Logo method.");

        var path = operation["Path"] ?? throw new ConnectorFailure(503, "Logo operation path is not configured.");

        var body = JsonNode.Parse(parameters.GetRawText())!.AsObject();

        foreach (var parameter in parameters.EnumerateObject())
        {
            var placeholder = "{" + parameter.Name + "}";
            if (!path.Contains(placeholder, StringComparison.Ordinal)) continue;

            if (parameter.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number))
                throw new ConnectorFailure(422, "Logo path parameters must be scalar.");

            path = path.Replace(placeholder, Uri.EscapeDataString(parameter.Value.ToString()), StringComparison.Ordinal); body.Remove(parameter.Name);
        }

        var target = Destination(root, path);

        var session = await AuthenticateAsync(tenant, connection, ct);

        if (method == "GET" && body.Count > 0) throw new ConnectorFailure(422, "Read parameters must bind configured path placeholders.");
        string? etag = null;

        if (method != "GET")
        {
            if (!connection.GetValue("WritesEnabled", false))
                throw new ConnectorFailure(403, "Logo writes are disabled for this connection.");

            if (key is null || key.Length is < 16 or > 128 || key.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-'))
                throw new ConnectorFailure(400, "Logo writes require a stable Idempotency-Key.");

            if (method == "POST")
            {
                var field = operation["IdempotencyField"]; var lookup = operation["DuplicateLookupPath"];

                if (!operation.GetValue("IdempotencyEnforced", false) || field is not { Length: > 0 and <= 64 } || !field.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') || lookup is null || !lookup.Contains("{requestId}", StringComparison.Ordinal))
                    throw new ConnectorFailure(503, "Logo creates require a configured unique business key and duplicate lookup.");

                var digest = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant:N}:{connection.Key}:{operation.Key}:{key}"));
                var requestId = "SP_" + Convert.ToBase64String(digest, 0, 16).TrimEnd('=').Replace('+', '-').Replace('/', '_');

                if (body.ContainsKey(field)) throw new ConnectorFailure(422, "The configured Logo idempotency field is reserved for the connector.");

                using var query = new HttpRequestMessage(HttpMethod.Get, Destination(root, lookup.Replace("{requestId}", requestId, StringComparison.Ordinal)));

                query.Headers.Authorization = new("Bearer", session.Token);

                using var existing = await clients.CreateClient("logo-native").SendAsync(query, HttpCompletionOption.ResponseHeadersRead, ct);

                if (!existing.IsSuccessStatusCode) throw new ConnectorFailure(502, "Logo duplicate lookup failed; create was not submitted.");

                var result = await ReadJsonAsync(existing, ct); var itemsProperty = operation["LookupItemsProperty"] ?? "items";

                if (!result.TryGetProperty(itemsProperty, out var items) || items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 1)
                    throw new ConnectorFailure(502, "Logo duplicate lookup must return at most one item.");

                if (items.GetArrayLength() == 1)
                {
                    var stored = JsonNode.Parse(items[0].GetRawText())!.AsObject();
                    if (body.Any(p => !stored.ContainsKey(p.Key) || !JsonNode.DeepEquals(stored[p.Key], p.Value)))
                        throw new ConnectorFailure(409, "The Logo request key already belongs to different record values.");
                    return items[0].Clone();
                }
                body[field] = requestId;
            }
            else
            {
                if (!body.TryGetPropertyValue("etag", out var supplied) || supplied is null)
                    throw new ConnectorFailure(422, "Logo updates/deletes require an etag parameter and server If-Match support.");

                if (supplied is not JsonValue tag || !tag.TryGetValue<string>(out etag) || etag is null) throw new ConnectorFailure(422, "Logo ETag must be a string.");
                body.Remove("etag");

                if (etag.Length is < 1 or > 200 || etag == "*" || etag.Any(char.IsControl))
                    throw new ConnectorFailure(422, "Invalid Logo ETag.");

                if (!operation.GetValue("ConditionalWritesSupported", false))
                    throw new ConnectorFailure(503, "Conditional writes must be supported by the configured Logo endpoint.");
            }
        }
        async Task<HttpResponseMessage> Send(Session authentication)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), target); request.Headers.Authorization = new("Bearer", authentication.Token);
            if (etag is not null) request.Headers.TryAddWithoutValidation("If-Match", etag);

            if (method is not ("GET" or "DELETE")) request.Content = JsonContent.Create(body);

            return await clients.CreateClient("logo-native").SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        using var first = await Send(session);
        if (first.StatusCode == HttpStatusCode.Unauthorized)
        {
            sessions.Remove(CacheKey(tenant, connection));
            if (method == "GET")
            {
                using var retry = await Send(await AuthenticateAsync(tenant, connection, ct)); return await ResultAsync(retry, ct);
            }
        }
        return await ResultAsync(first, ct);
    }

    private static Uri Destination(Uri root, string path)
    {
        if (path.Contains('{') || path.Contains('}') || !Uri.TryCreate(root, path, out var target) || target.Authority != root.Authority || target.Scheme != "https" || !target.AbsolutePath.StartsWith(root.AbsolutePath, StringComparison.OrdinalIgnoreCase)) throw new ConnectorFailure(503, "Invalid Logo operation target.");

        var relative = Uri.UnescapeDataString(target.AbsolutePath[root.AbsolutePath.Length..]).Trim('/');

        if (relative.Equals("token", StringComparison.OrdinalIgnoreCase) || relative.StartsWith("queries", StringComparison.OrdinalIgnoreCase)) throw new ConnectorFailure(403, "Logo authentication and arbitrary SQL endpoints are not callable operations."); return target;
    }

    private static async Task<JsonElement> ResultAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode) throw new ConnectorFailure(response.StatusCode
            switch
        { HttpStatusCode.TooManyRequests => 429, HttpStatusCode.PreconditionFailed or HttpStatusCode.Conflict => 409, HttpStatusCode.NotFound => 404, _ => 502 }, "Logo rejected the operation. Reconcile uncertain write outcomes before retrying.");

        if (response.StatusCode == HttpStatusCode.NoContent)
            return JsonSerializer.SerializeToElement(new { completed = true });

        return await ReadJsonAsync(response, ct);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using var stream = await response.Content.ReadAsStreamAsync(ct); using var body = new MemoryStream(); var bytes = new byte[8192]; int read;

        while ((read = await stream.ReadAsync(bytes, ct)) > 0) { if (body.Length + read > 262144) throw new ConnectorFailure(502, "Logo response exceeds 256 KiB."); body.Write(bytes, 0, read); }

        using var json = JsonDocument.Parse(body.GetBuffer().AsMemory(0, (int)body.Length), new JsonDocumentOptions { MaxDepth = 32 }); return json.RootElement.Clone();
    }

    public void Dispose() { sessions.Dispose(); loginGate.Dispose(); }
}
