using System.Globalization;
using System.Text;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// Builds the CSV files the Admin and Manager pages export (Audit Log, Reports).
    /// UTF-8 with a BOM so Excel shows accented names correctly, CRLF line ends,
    /// and every text cell is defused so a value like "=HYPERLINK(...)" is not run as a formula.
    /// </summary>
    public static class CsvWriter
    {
        public static byte[] Build(IEnumerable<string> header, IEnumerable<IEnumerable<string>> rows)
        {
            var csv = new StringBuilder();
            csv.Append(string.Join(",", header.Select(Cell))).Append("\r\n");

            foreach (var row in rows)
                csv.Append(string.Join(",", row.Select(Cell))).Append("\r\n");

            var encoding = new UTF8Encoding(true);
            return encoding.GetPreamble().Concat(encoding.GetBytes(csv.ToString())).ToArray();
        }

        /// <summary>One CSV cell: spreadsheet formulas defused, quotes doubled where needed.</summary>
        public static string Cell(string? value)
        {
            value ??= string.Empty;

            // A plain number ("-2", "1500.50") is data, not a formula, so it is left as it is.
            var isNumber = decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out _);

            if (!isNumber && value.Length > 0 && "=+-@\t\r".IndexOf(value[0]) >= 0)
                value = "'" + value;

            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0)
                value = "\"" + value.Replace("\"", "\"\"") + "\"";

            return value;
        }
    }
}
