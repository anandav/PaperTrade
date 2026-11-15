using System.Text.Json;
using MasterData.Functions.Models;
using MongoDB.Bson;

namespace MasterData.Functions.Nse;

public sealed record SourceResult(BsonArray Data, int Count, string Source);

public sealed class Sources(NseClient nse, MasterDataSettings settings)
{
    public Task<SourceResult> FetchAsync(string kind, CancellationToken cancellationToken) => kind switch
    {
        DatasetKind.Indices => IndicesAsync(cancellationToken),
        DatasetKind.FoStocks => FoStocksAsync(cancellationToken),
        DatasetKind.Currency => CurrencyAsync(cancellationToken),
        DatasetKind.LotSizes => LotSizesAsync(cancellationToken),
        DatasetKind.Equities => EquitiesAsync(cancellationToken),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown dataset kind."),
    };

    private async Task<SourceResult> IndicesAsync(CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(await nse.GetStringAsync(settings.IndicesUrl, false, cancellationToken));
        var items = new List<IndexItem>();
        var seen = new HashSet<string>();
        foreach (var row in DataArray(json.RootElement))
        {
            var name = Text(row, "index");
            var symbol = Text(row, "indexSymbol");
            if (symbol.Length == 0)
            {
                symbol = name;
            }
            if (symbol.Length > 0 && seen.Add(symbol))
            {
                items.Add(new IndexItem(symbol, name.Length > 0 ? name : symbol));
            }
        }
        return Result(items, settings.IndicesUrl);
    }

    private async Task<SourceResult> FoStocksAsync(CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(await nse.GetStringAsync(settings.FoStocksUrl, false, cancellationToken));
        if (json.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new NseFetchException("F&O stock list is not a JSON array.");
        }
        var symbols = json.RootElement.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString()!.Trim().ToUpperInvariant())
            .Where(s => s.Length > 0)
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();
        return new SourceResult(new BsonArray(symbols), symbols.Count, settings.FoStocksUrl);
    }

    private async Task<SourceResult> CurrencyAsync(CancellationToken cancellationToken)
    {
        using var json = JsonDocument.Parse(await nse.GetStringAsync(settings.CurrencyUrl, false, cancellationToken));
        var items = new List<CurrencyItem>();
        var seen = new HashSet<string>();
        foreach (var row in DataArray(json.RootElement))
        {
            var unit = Text(row, "unit").ToUpperInvariant();
            if (unit.Length > 0 && seen.Add(unit))
            {
                items.Add(new CurrencyItem($"{unit}INR", unit));
            }
        }
        return Result(items, settings.CurrencyUrl);
    }

    private async Task<SourceResult> LotSizesAsync(CancellationToken cancellationToken)
    {
        var items = LotSizeParser.Parse(await nse.GetStringAsync(settings.LotSizesUrl, true, cancellationToken));
        return Result(items, settings.LotSizesUrl);
    }

    private async Task<SourceResult> EquitiesAsync(CancellationToken cancellationToken)
    {
        var rows = Csv.Parse(await nse.GetStringAsync(settings.EquityListUrl, true, cancellationToken));
        if (rows.Count == 0)
        {
            return Result(new List<EquityItem>(), settings.EquityListUrl);
        }
        var header = rows[0].Select(h => h.ToUpperInvariant()).ToList();
        var symbolAt = header.IndexOf("SYMBOL");
        var nameAt = header.IndexOf("NAME OF COMPANY");
        var seriesAt = header.IndexOf("SERIES");
        var isinAt = header.IndexOf("ISIN NUMBER");
        if (symbolAt < 0)
        {
            throw new NseFetchException("Equity list CSV has no SYMBOL column.");
        }

        var items = new List<EquityItem>();
        var seen = new HashSet<string>();
        foreach (var cells in rows.Skip(1))
        {
            var symbol = Cell(cells, symbolAt).ToUpperInvariant();
            if (symbol.Length > 0 && seen.Add(symbol))
            {
                items.Add(new EquityItem(symbol, Cell(cells, nameAt), Cell(cells, seriesAt), Cell(cells, isinAt)));
            }
        }
        return Result(items, settings.EquityListUrl);
    }

    private static SourceResult Result<T>(List<T> items, string source)
    {
        return new SourceResult(new BsonArray(items.Select(i => i.ToBsonDocument())), items.Count, source);
    }

    private static IEnumerable<JsonElement> DataArray(JsonElement root)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
        {
            return data.EnumerateArray();
        }
        throw new NseFetchException("Response has no data array.");
    }

    private static string Text(JsonElement row, string name)
    {
        return row.ValueKind == JsonValueKind.Object && row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!.Trim()
            : string.Empty;
    }

    private static string Cell(string[] cells, int index) => index >= 0 && index < cells.Length ? cells[index] : string.Empty;
}
