using Azure.Core;
using Azure.Identity;

namespace PaperTrade.Api.Import;

public interface ICognitiveTokenProvider
{
    Task<string> GetTokenAsync(CancellationToken ct = default);
}

public sealed class AzureCognitiveTokenProvider : ICognitiveTokenProvider
{
    public const string CognitiveScope = "https://cognitiveservices.azure.com/.default";
    private static readonly string[] Scopes = [CognitiveScope];

    private readonly Lazy<DefaultAzureCredential> credential = new(() => new DefaultAzureCredential());

    public async Task<string> GetTokenAsync(CancellationToken ct = default)
    {
        var token = await credential.Value.GetTokenAsync(new TokenRequestContext(Scopes), ct);
        return token.Token;
    }
}
