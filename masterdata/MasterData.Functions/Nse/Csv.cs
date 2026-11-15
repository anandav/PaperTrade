using System.Text;

namespace MasterData.Functions.Nse;

public static class Csv
{
    public static List<string[]> Parse(string text)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    cell.Append(c);
                }
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    break;
                case ',':
                    row.Add(cell.ToString().Trim());
                    cell.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(cell.ToString().Trim());
                    cell.Clear();
                    AddRow(rows, row);
                    row = [];
                    break;
                default:
                    cell.Append(c);
                    break;
            }
        }

        row.Add(cell.ToString().Trim());
        AddRow(rows, row);
        return rows;
    }

    private static void AddRow(List<string[]> rows, List<string> row)
    {
        if (row.Any(c => c.Length > 0))
        {
            rows.Add([.. row]);
        }
    }
}
