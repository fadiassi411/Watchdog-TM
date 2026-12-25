using ClosedXML.Excel;
namespace Watchdog.TM;

public static class Exporter
{
    // V4.8.1: alarm colours for exported temperatures. Limits are not stored with the history, so the present ones are used.
    public const string HighColor = "FF0000", LowColor = "FFFF00";
    // Demonstration readings are stored as "SIMULATION / VALID"; V4.9.0 marks them like real ones.
    public static bool IsValid(string quality) => quality is "VALID" or "SIMULATION / VALID";
    public static string Level(Sensor? sensor, double? temperature, string quality)
    {
        if (sensor == null || !IsValid(quality) || temperature is not double value || !double.IsFinite(value))
            return "";
        if (sensor.SoftwareHighLimit is double high && value > high) return "High";
        if (sensor.SoftwareLowLimit is double low && value < low) return "Low";
        return "";
    }
    public static int Export(Store store, Sensor sensor, Controller controller, DateTimeOffset from, DateTimeOffset to, string path, CancellationToken ct)
    {
        var rows = store.Samples(sensor.Id, from, to, ct);
        using var book = new XLWorkbook();
        int sheetNo = 0;
        IXLWorksheet? sheet = null;
        int row = 0;
        foreach (var sample in rows)
        {
            ct.ThrowIfCancellationRequested();
            if (sheet == null || row >= 1048576)
            {
                sheet = book.Worksheets.Add("Samples " + (++sheetNo));
                string[] headers = ["Sensor", "Controller", "Date", "Time", "Temperature °C", "Quality / status"];
                for (int c = 0; c < headers.Length; c++)
                    sheet.Cell(1, c + 1).Value = headers[c];
                sheet.Row(1).Style.Font.Bold = true;
                sheet.SheetView.FreezeRows(1);
                row = 1;
            }
            row++;
            var t = sample.At.ToLocalTime();
            sheet.Cell(row, 1).Value = sensor.Name;
            sheet.Cell(row, 2).Value = controller.Name;
            sheet.Cell(row, 3).Value = t.Date;
            sheet.Cell(row, 3).Style.DateFormat.Format = "yyyy-mm-dd";
            sheet.Cell(row, 4).Value = t.TimeOfDay.TotalDays;
            sheet.Cell(row, 4).Style.NumberFormat.Format = "hh:mm:ss";
            if (sample.Temperature.HasValue)
                sheet.Cell(row, 5).Value = sample.Temperature.Value;
            var level = Level(sensor, sample.Temperature, sample.Quality);
            if (level != "")
            {
                var style = sheet.Cell(row, 5).Style;
                style.Fill.BackgroundColor = XLColor.FromHtml("#" + (level == "High" ? HighColor : LowColor));
                style.Font.FontColor = level == "High" ? XLColor.White : XLColor.Black;
                style.Font.Bold = true;
            }
            sheet.Cell(row, 6).Value = sample.Quality;
        }
        if (sheet == null)
        {
            sheet = book.Worksheets.Add("No samples");
            sheet.Cell(1, 1).Value = "No stored samples in selected range.";
        }
        foreach (var s in book.Worksheets)
            s.Columns(1, 6).Width = 24;
        ct.ThrowIfCancellationRequested();
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp.xlsx";
        try
        {
            book.SaveAs(temp);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return rows.Count;
    }
}

