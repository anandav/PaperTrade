using System.Text;
using System.Text.Json;
using MongoDB.Bson;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.Common;

public static class JsonBody
{
    public const int LimitBytes = 100 * 1024;

    private static readonly JsonDocumentOptions ParseOptions = new() { MaxDepth = 256 };

    public static async Task<BsonValue> ReadAsync(HttpRequest request)
    {
        if (!HasBody(request) || !IsJson(request.ContentType))
        {
            return new BsonDocument();
        }
        var charset = CharsetOf(request.ContentType);
        if (charset is not null && !charset.StartsWith("utf-", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"unsupported charset \"{charset.ToUpperInvariant()}\"");
        }
        if (request.ContentLength > LimitBytes)
        {
            throw new InvalidOperationException("request entity too large");
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, request.HttpContext.RequestAborted)) > 0)
        {
            buffer.Write(chunk, 0, read);
            if (buffer.Length > LimitBytes)
            {
                throw new InvalidOperationException("request entity too large");
            }
        }
        if (buffer.Length == 0)
        {
            return new BsonDocument();
        }

        var text = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
        if (text.Length > 0 && text[0] == '﻿')
        {
            text = text[1..];
        }
        var first = text.AsSpan().TrimStart(" \t\n\r");
        if (first.Length == 0 || (first[0] != '{' && first[0] != '['))
        {
            throw new JsonException("Unexpected token in JSON body");
        }
        using var document = JsonDocument.Parse(text, ParseOptions);
        return BsonJson.FromJson(document.RootElement);
    }

    public static BsonValue? Get(BsonValue body, string name) =>
        body is BsonDocument doc && doc.TryGetValue(name, out var value) ? value : null;

    private static bool HasBody(HttpRequest request) =>
        request.Headers.ContainsKey("Transfer-Encoding") || request.ContentLength is not null;

    private static bool IsJson(string? contentType)
    {
        if (string.IsNullOrEmpty(contentType))
        {
            return false;
        }
        var media = contentType.Split(';', 2)[0].Trim();
        return media.Equals("application/json", StringComparison.OrdinalIgnoreCase);
    }

    private static string? CharsetOf(string? contentType)
    {
        if (contentType is null)
        {
            return null;
        }
        foreach (var part in contentType.Split(';').Skip(1))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0].Trim().Equals("charset", StringComparison.OrdinalIgnoreCase))
            {
                return pair[1].Trim().Trim('"');
            }
        }
        return null;
    }
}
