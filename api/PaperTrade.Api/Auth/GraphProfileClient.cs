using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PaperTrade.Api.Common;

namespace PaperTrade.Api.Auth;

public sealed record GraphProfile(string GivenName, string Surname);

public interface IGraphProfileClient
{
    Task<GraphProfile> SyncProfileAsync(string accessToken, CancellationToken cancellationToken);
}

public sealed class GraphProfileClient : IGraphProfileClient
{
    public const string MeEndpoint = "https://graph.microsoft.com/v1.0/me";
    public const string MeSelectUrl = "https://graph.microsoft.com/v1.0/me?$select=givenName,surname,displayName";

    private readonly Func<HttpRequestMessage, CancellationToken, Task<(int StatusCode, string Body)>> sender;

    public GraphProfileClient(IHttpClientFactory httpClientFactory)
        : this(async (req, ct) =>
        {
            var client = httpClientFactory.CreateClient("graph");
            using var response = await client.SendAsync(req, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            return ((int)response.StatusCode, body);
        })
    {
    }

    internal GraphProfileClient(Func<HttpRequestMessage, CancellationToken, Task<(int StatusCode, string Body)>> sender)
    {
        this.sender = sender;
    }

    public async Task<GraphProfile> SyncProfileAsync(string accessToken, CancellationToken cancellationToken)
    {
        using var getReq = new HttpRequestMessage(HttpMethod.Get, MeSelectUrl);
        getReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        var (getStatus, getBody) = await sender(getReq, cancellationToken);
        if (getStatus is < 200 or >= 300)
        {
            throw new HttpRequestException($"Request failed with status code {getStatus}");
        }

        using var doc = JsonDocument.Parse(getBody);
        var root = doc.RootElement;
        var givenName = ReadTruthyString(root, "givenName") ?? "";
        var surname = ReadTruthyString(root, "surname") ?? "";
        var desiredDisplayName = Js.Trim($"{givenName} {surname}");
        var currentDisplayName = root.TryGetProperty("displayName", out var dn) && dn.ValueKind == JsonValueKind.String
            ? dn.GetString()
            : null;

        if (desiredDisplayName.Length > 0 && currentDisplayName != desiredDisplayName)
        {
            using var patchReq = new HttpRequestMessage(HttpMethod.Patch, MeEndpoint);
            patchReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            var payload = JsonSerializer.Serialize(new Dictionary<string, string> { ["displayName"] = desiredDisplayName }, JsonDefaults.Options);
            patchReq.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            var (patchStatus, _) = await sender(patchReq, cancellationToken);
            if (patchStatus is < 200 or >= 300)
            {
                throw new HttpRequestException($"Request failed with status code {patchStatus}");
            }
        }

        return new GraphProfile(givenName, surname);
    }

    private static string? ReadTruthyString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String && prop.GetString() is { Length: > 0 } val
            ? val
            : null;
}
