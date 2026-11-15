using System.Globalization;
using MasterData.Functions.Models;

namespace MasterData.Functions.Nse;

public static class LotSizeParser
{
    public static List<LotSizeItem> Parse(string csv)
    {
        var rows = Csv.Parse(csv);
        var headerIndex = rows.FindIndex(r => r.Length > 1 && r[1].Equals("SYMBOL", StringComparison.OrdinalIgnoreCase));
        if (headerIndex < 0)
        {
            return [];
        }

        var months = rows[headerIndex].Skip(2).Select(m => m.ToUpperInvariant()).ToArray();
        var result = new List<LotSizeItem>();
        foreach (var cells in rows.Skip(headerIndex + 1))
        {
            var symbol = cells.Length > 1 ? cells[1].ToUpperInvariant() : string.Empty;
            if (symbol.Length == 0 || symbol == "SYMBOL")
            {
                continue;
            }

            var byMonth = new Dictionary<string, int>();
            var lotSize = 0;
            for (var i = 0; i < months.Length; i++)
            {
                var index = i + 2;
                if (months[i].Length == 0 || index >= cells.Length)
                {
                    continue;
                }
                if (int.TryParse(cells[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
                {
                    byMonth[months[i]] = value;
                    if (lotSize == 0)
                    {
                        lotSize = value;
                    }
                }
            }

            if (lotSize > 0)
            {
                result.Add(new LotSizeItem(symbol, lotSize, byMonth));
            }
        }
        return result;
    }
}
