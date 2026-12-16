using ClientRequestTracker.Models;
using System.Xml;
using ClosedXML.Excel;

namespace ClientRequestTracker.Services
{
    /// <summary>Builds the ticket workbook for the staff and the client export.</summary>
    public static class TicketExcel
    {
        public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        public static byte[] Build(string sheetName, IReadOnlyList<(string Header, Func<ClientRequest, string?> Value)> columns,
            IReadOnlyList<ClientRequest> rows)
        {
            using var workbook = new XLWorkbook();
            var ws = workbook.Worksheets.Add(sheetName);

            for (var col = 0; col < columns.Count; col++)
            {
                var cell = ws.Cell(1, col + 1);
                cell.Value = columns[col].Header;
                cell.Style.Font.Bold = true;
                cell.Style.Fill.BackgroundColor = XLColor.FromArgb(0x40, 0x94, 0x9F); // FMS Tech Teal
                cell.Style.Font.FontColor = XLColor.White;

                // Values are stored as text, so a title such as "=1+1" never runs as a formula.
                for (var r = 0; r < rows.Count; r++)
                    ws.Cell(r + 2, col + 1).Value = CellText(columns[col].Value(rows[r]));
            }
            ws.Columns().AdjustToContents(1, 40);

            using var ms = new MemoryStream();
            workbook.SaveAs(ms);
            return ms.ToArray();
        }

        private const int MaxCellLength = 32_767; // Excel's own limit

        /// <summary>One ticket with very long text or control characters must not break the export for everyone.</summary>
        private static string CellText(string? s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            var clean = new System.Text.StringBuilder(Math.Min(s.Length, MaxCellLength));
            for (var i = 0; i < s.Length && clean.Length < MaxCellLength - 1; i++)
            {
                if (XmlConvert.IsXmlChar(s[i])) clean.Append(s[i]);
                else if (i + 1 < s.Length && XmlConvert.IsXmlSurrogatePair(s[i + 1], s[i])) clean.Append(s[i]).Append(s[++i]);
            }
            return clean.ToString();
        }
    }
}
