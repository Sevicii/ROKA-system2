using System.Globalization;
using ROKA_Employee_Management.Models;

namespace ROKA_Employee_Management.Services
{
    /// <summary>
    /// Ids come from three tables, so screens show them with a type prefix to keep
    /// them unique: #LV-001 (leave), #OT-001 (overtime), #UT-001 (undertime).
    /// </summary>
    public static class RequestKeys
    {
        public static string Format(string requestType, int id)
        {
            var prefix = requestType switch
            {
                RequestTypes.Leave => "LV",
                RequestTypes.Overtime => "OT",
                _ => "UT"
            };
            return $"#{prefix}-{id:D3}";
        }

        public static bool TryParse(string? key, out string requestType, out int id)
        {
            requestType = string.Empty;
            id = 0;

            var parts = (key ?? string.Empty).Trim().TrimStart('#').Split('-');
            if (parts.Length != 2
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out id)
                || id <= 0)
                return false;

            requestType = parts[0].ToUpperInvariant() switch
            {
                "LV" => RequestTypes.Leave,
                "OT" => RequestTypes.Overtime,
                "UT" => RequestTypes.Undertime,
                _ => string.Empty
            };
            return requestType.Length > 0;
        }
    }
}
