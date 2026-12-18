using AttendanceSystem.Application.Features.Reports;
using AttendanceSystem.Application.Abstractions;
using AttendanceSystem.Application.DTOs;
using AttendanceSystem.Application.Features.Employees;
using AttendanceSystem.Domain.Enumerations;
using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using System.Globalization;
using Colors = QuestPDF.Helpers.Colors;

namespace AttendanceSystem.Infrastructure.Services;

public class ReportExportService : IReportExportService
{
    // QuestPDF exige declarar la licencia antes de generar; sólo el servidor web lo hacía al arrancar, así que
    // el escritorio y el servicio fallaban con "license" al exportar PDF. Se declara aquí para todos los hosts.
    static ReportExportService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public byte[] GenerateExcel(IEnumerable<AttendanceReportViewDto> attendanceData, DateTime startDate, DateTime endDate, string companyName, byte[]? companyLogo, bool detailed = false)
    {
        if (startDate.Date == endDate.Date)
        {
            return GenerateSingleDayExcel(attendanceData, startDate, companyName, companyLogo);
        }

        if (detailed)
        {
            return GenerateDetailedExcel(attendanceData, startDate, endDate, companyName, companyLogo);
        }
        return GenerateSummaryExcel(attendanceData, startDate, endDate, companyName, companyLogo);
    }

    private byte[] GenerateSingleDayExcel(IEnumerable<AttendanceReportViewDto> attendanceData, DateTime date, string companyName, byte[]? companyLogo)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Reporte Diario");

        // 1. Title and Info
        SetupHeader(worksheet, companyName, date, date, companyLogo, "REPORTE DE ASISTENCIA DIARIO");

        // 2. Headers
        int headerRow = 4;
        string[] headers = {
            "Id", "Nombre", "Horario Entrada", "Horario Salida", "Entrada", "Salida",
            "Tiempo trabajado", "Tiempo Extra", "Sucursal",
            "Falta injustificada", "Descanso trabajado", "Retardo", "Notas"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(headerRow, i + 1);
            cell.Value = headers[i];
            StyleHeaderCell(cell);
        }

        // 3. Data
        int currentRow = headerRow + 1;
        // Sort by ID is usually good
        var sortedData = attendanceData.OrderBy(x =>
        {
            if (long.TryParse(x.EmployeeId, out var id)) return id;
            return long.MaxValue;
        }).ThenBy(x => x.EmployeeId);

        foreach (var item in sortedData)
        {
            var worked = TimeSpan.FromMinutes(item.TotalWorkedMinutes);

            int col = 1;
            SetCell(worksheet, currentRow, col++, item.EmployeeId);
            SetCell(worksheet, currentRow, col++, item.EmployeeName);
            SetCell(worksheet, currentRow, col++, item.ScheduledCheckIn?.ToString(@"hh\:mm") ?? "--:--");
            SetCell(worksheet, currentRow, col++, item.ScheduledCheckOut?.ToString(@"hh\:mm") ?? "--:--");
            SetCell(worksheet, currentRow, col++, FormatDateTime(item.ActualCheckIn, date, "--"));
            SetCell(worksheet, currentRow, col++, FormatDateTime(item.ActualCheckOut, date, "--"));
            SetCell(worksheet, currentRow, col++, FormatTimespan(worked));
            SetCell(worksheet, currentRow, col++, FormatMinutes(item.RoundedOvertimeMinutes));
            SetCell(worksheet, currentRow, col++, item.BranchName);

            // Indicators
            SetCell(worksheet, currentRow, col++, item.IsAbsent ? "1FINJ" : "0", true);
            SetCell(worksheet, currentRow, col++, item.WorkedOnRestDay ? "1DFT" : "0", true);
            SetCell(worksheet, currentRow, col++, item.LateMinutes > 0 ? "1RET" : "0", true);
            SetCell(worksheet, currentRow, col++, item.AttendanceNote ?? "");

            currentRow++;
        }

        worksheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private byte[] GenerateSummaryExcel(IEnumerable<AttendanceReportViewDto> attendanceData, DateTime startDate, DateTime endDate, string companyName, byte[]? companyLogo)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Resumido");

        // 1. Title and Info
        SetupHeader(worksheet, companyName, startDate, endDate, companyLogo, "REPORTE RESUMIDO DE ASISTENCIA");

        // 2. Headers
        int headerRow = 4;
        string[] headers = {
            "ID", "Nombre", "Horario Entrada", "Horario Salida",
            "Días Laborados", "Tiempo Trabajado", "Tiempo Extra", "Falta", "Descanso", "Retardo", "Prima Dominical"
        };

        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(headerRow, i + 1);
            cell.Value = headers[i];
            StyleHeaderCell(cell);
        }

        // 3. Data
        var grouped = attendanceData.GroupBy(x => x.EmployeeId);
        int currentRow = headerRow + 1;

        foreach (var group in grouped)
        {
            var emp = group.First();
            // Días laborados: incluye jornadas normales, descansos trabajados y días con checada incompleta (excluye faltas y descansos no laborados).
            var totalWorkedDays = group.Count(x => !x.IsAbsent && (x.HasPunches || x.WorkedOnRestDay || x.TotalWorkedMinutes > 0));
            var totalWorked = TimeSpan.FromMinutes(group.Sum(x => x.TotalWorkedMinutes));
            var totalOvertimeMinutes = group.Sum(x => x.RoundedOvertimeMinutes);
            var totalAbsences = group.Count(x => x.IsAbsent);
            var totalRestWorked = group.Count(x => x.WorkedOnRestDay);
            var totalLates = group.Count(x => x.LateMinutes > 0);
            // Prima dominical: todo domingo con al menos un marcaje, aunque le falte alguno.
            var sundayPremium = group.Count(x => x.Date.DayOfWeek == DayOfWeek.Sunday && x.HasPunches);

            var schedOut = group.FirstOrDefault(x => x.ScheduledCheckOut.HasValue)?.ScheduledCheckOut;

            SetCell(worksheet, currentRow, 1, emp.EmployeeId);
            SetCell(worksheet, currentRow, 2, emp.EmployeeName);
            SetCell(worksheet, currentRow, 3, FormatPeriodScheduledIn(group));
            SetCell(worksheet, currentRow, 4, schedOut?.ToString(@"hh\:mm") ?? "--:--");
            SetCell(worksheet, currentRow, 5, totalWorkedDays);
            SetCell(worksheet, currentRow, 6, FormatTimespan(totalWorked));
            SetCell(worksheet, currentRow, 7, FormatMinutes(totalOvertimeMinutes));
            SetCell(worksheet, currentRow, 8, totalAbsences);
            SetCell(worksheet, currentRow, 9, totalRestWorked);
            SetCell(worksheet, currentRow, 10, totalLates);
            SetCell(worksheet, currentRow, 11, sundayPremium);

            currentRow++;
        }

        worksheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private byte[] GenerateDetailedExcel(IEnumerable<AttendanceReportViewDto> attendanceData, DateTime startDate, DateTime endDate, string companyName, byte[]? companyLogo)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Detallado");

        SetupHeader(worksheet, companyName, startDate, endDate, companyLogo, "REPORTE DETALLADO DE ASISTENCIA");

        int headerRow = 4;
        int col = 1;

        // Fixed Columns
        string[] fixedHeaders = { "ID", "Nombre", "Puesto", "Departamento", "Sucursal", "Horario Entrada", "Horario Salida" };
        foreach (var h in fixedHeaders)
        {
            var cell = worksheet.Cell(headerRow, col++);
            cell.Value = h;
            StyleHeaderCell(cell);
        }

        // Date Columns
        var dates = Enumerable.Range(0, 1 + endDate.Subtract(startDate).Days)
                              .Select(offset => startDate.AddDays(offset))
                              .ToList();

        // Sub-headers for each date
        string[] dateSubHeaders = { "Entrada", "Salida", "T. Trab", "T. Extra", "Falta", "Descanso", "Retardo" };

        foreach (var date in dates)
        {
            // Merge header for Date
            var dateRange = worksheet.Range(headerRow - 1, col, headerRow - 1, col + dateSubHeaders.Length - 1);
            dateRange.Merge().Value = date.ToString("dd/MM/yyyy");
            dateRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            dateRange.Style.Font.Bold = true;
            dateRange.Style.Fill.BackgroundColor = XLColor.LightGray;
            dateRange.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

            foreach (var h in dateSubHeaders)
            {
                var cell = worksheet.Cell(headerRow, col++);
                cell.Value = h;
                StyleHeaderCell(cell);
            }
        }

        // Summary Columns
        string[] summaryHeaders = { "T. Trab. Total", "T. Extra Total", "Total Faltas", "Total Retardos" };
        foreach (var h in summaryHeaders)
        {
            var cell = worksheet.Cell(headerRow, col++);
            cell.Value = h;
            StyleHeaderCell(cell);
        }

        // Data
        var grouped = attendanceData.GroupBy(x => x.EmployeeId);
        int currentRow = headerRow + 1;

        foreach (var group in grouped)
        {
            var emp = group.First();
            var dict = group.ToDictionary(x => x.Date.Date);

            // Fixed Data
            var schedOut = group.FirstOrDefault(x => x.ScheduledCheckOut.HasValue)?.ScheduledCheckOut;

            col = 1;
            SetCell(worksheet, currentRow, col++, emp.EmployeeId);
            SetCell(worksheet, currentRow, col++, emp.EmployeeName);
            SetCell(worksheet, currentRow, col++, emp.PositionName);
            SetCell(worksheet, currentRow, col++, emp.DepartmentName);
            SetCell(worksheet, currentRow, col++, emp.BranchName);
            SetCell(worksheet, currentRow, col++, FormatPeriodScheduledIn(group));
            SetCell(worksheet, currentRow, col++, schedOut?.ToString(@"hh\:mm") ?? "--:--");

            // Date Data
            foreach (var date in dates)
            {
                if (dict.TryGetValue(date.Date, out var item))
                {
                    var worked = TimeSpan.FromMinutes(item.TotalWorkedMinutes);

                    SetCell(worksheet, currentRow, col++, FormatDateTime(item.ActualCheckIn, date, "--"));
                    SetCell(worksheet, currentRow, col++, FormatDateTime(item.ActualCheckOut, date, "--"));
                    SetCell(worksheet, currentRow, col++, FormatTimespan(worked));
                    SetCell(worksheet, currentRow, col++, FormatMinutes(item.RoundedOvertimeMinutes));
                    SetCell(worksheet, currentRow, col++, item.IsAbsent ? "1FINJ" : "", true);
                    SetCell(worksheet, currentRow, col++, item.WorkedOnRestDay ? "1DFT" : "", true);
                    SetCell(worksheet, currentRow, col++, item.LateMinutes > 0 ? "1RET" : "", true);
                }
                else
                {
                    // No record for this date (should rely on query returning all dates, but if not found, fill empty)
                    for (int k = 0; k < 7; k++) SetCell(worksheet, currentRow, col++, "");
                }
            }

            // Summary Data
            var totalWorkedTicks = TimeSpan.FromMinutes(group.Sum(x => x.TotalWorkedMinutes)).Ticks;
            var totalOvertime = group.Sum(x => x.RoundedOvertimeMinutes);
            var totalAbsences = group.Count(x => x.IsAbsent);
            var totalLates = group.Sum(x => x.LateMinutes); // "La suma de todos los retardos" - Prompt said "Total Retardos (La suma de todos los retardos)". Could be minutes or count. Previously "numero de retardos". I'll format as minutes if it's "suma", or count.
                                                            // "Retardo (pondremos el numero de retardos acumulados)" in Summary.
                                                            // "Total Retardos (La suma de todos los retardos que tuvo el empleado)" in Detailed.
                                                            // Usually "suma de retardos" implies minutes. "Account of retardos" implies count.
                                                            // "1RET" implies a boolean flag per day.
                                                            // I'll assume Count for consistency with "1RET", but "Suma" suggests minutes.
                                                            // Let's output minutes for "Total Retardos" in detailed to be precise, as "suma de retardos" is often time.

            SetCell(worksheet, currentRow, col++, FormatTimespan(TimeSpan.FromTicks(totalWorkedTicks)));
            SetCell(worksheet, currentRow, col++, FormatMinutes(totalOvertime));
            SetCell(worksheet, currentRow, col++, totalAbsences);
            SetCell(worksheet, currentRow, col++, totalLates); // Displaying minutes sum

            currentRow++;
        }

        worksheet.Columns().AdjustToContents();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private void SetupHeader(IXLWorksheet worksheet, string companyName, DateTime startDate, DateTime endDate, byte[]? companyLogo, string reportTitle)
    {
        var titleRange = worksheet.Range("A1:L1"); // Range might need to be wider for Detailed, but Merge handles it?
        // Actually for Detailed, columns are many. A1:Z1?
        // Safe to merge first few columns.
        titleRange.Merge().Value = companyName;
        titleRange.Style.Font.FontSize = 16;
        titleRange.Style.Font.Bold = true;
        titleRange.Style.Font.FontColor = XLColor.White;
        titleRange.Style.Fill.BackgroundColor = XLColor.FromHtml("#1976D2");
        titleRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        titleRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        var culture = new CultureInfo("es-ES");
        var dateRangeStr = startDate.Date == endDate.Date
            ? startDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()
            : $"{startDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()} - {endDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()}";

        if (companyLogo != null && companyLogo.Length > 0)
        {
            try
            {
                using var ms = new MemoryStream(companyLogo);
                var pic = worksheet.AddPicture(ms).MoveTo(worksheet.Cell("A1"));
                pic.Width = 60;
                pic.Height = 60;
            }
            catch { }
        }

        worksheet.Cell("A2").Value = $"{reportTitle}: {dateRangeStr}";
        worksheet.Range("A2:L2").Merge().Style.Font.Italic = true; // For detailed, merge more?
        // If detailed, merge across all columns? I don't know the count yet.
        // A2:L2 is fine for now.
    }

    private void StyleHeaderCell(IXLCell cell)
    {
        cell.Style.Font.Bold = true;
        cell.Style.Font.FontColor = XLColor.White;
        cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#424242");
        cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        cell.Style.Border.OutsideBorderColor = XLColor.White;
    }

    private static string FormatPeriodScheduledIn(IGrouping<string, AttendanceReportViewDto> group)
    {
        if (group.Any(x => x.ShiftType == ShiftType.Flexible))
            return "Flexible";

        return group.FirstOrDefault(x => x.ScheduledCheckIn.HasValue)?.ScheduledCheckIn?.ToString(@"hh\:mm") ?? "--:--";
    }

    private string FormatTimespan(TimeSpan ts)
    {
        if (ts == TimeSpan.Zero) return "00:00";
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}";
    }

    private string FormatMinutes(int minutes)
    {
        if (minutes == 0) return "00:00";
        var ts = TimeSpan.FromMinutes(minutes);
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}";
    }

    private void SetCell(IXLWorksheet ws, int row, int col, object value, bool isIndicator = false)
    {
        var cell = ws.Cell(row, col);
        if (value is string s) cell.Value = s;
        else cell.Value = value?.ToString() ?? "";

        cell.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        cell.Style.Border.OutsideBorderColor = XLColor.LightGray;

        if (isIndicator && value?.ToString() != "0")
        {
            cell.Style.Font.Bold = true;
            cell.Style.Font.FontColor = XLColor.Red;
        }
        else if (isIndicator)
        {
            cell.Style.Font.FontColor = XLColor.LightGray;
        }
    }

    public byte[] GeneratePdf(IEnumerable<AttendanceReportViewDto> attendanceData, DateTime startDate, DateTime endDate, string companyName, byte[]? companyLogo)
    {
        return Document.Create(container =>
       {
           container.Page(page =>
           {
               page.Size(PageSizes.A4.Landscape());
               page.Margin(1, Unit.Centimetre);
               page.PageColor(Colors.White);
               page.DefaultTextStyle(x => x.FontSize(8).FontFamily(Fonts.SegoeUI));

               page.Header()
                   .Row(row =>
                   {
                       if (companyLogo != null && companyLogo.Length > 0)
                       {
                           row.ConstantItem(60).PaddingRight(10).Image(companyLogo).FitArea();
                       }

                       row.RelativeItem().Column(col =>
                       {
                           col.Item().AlignCenter().Text(companyName).SemiBold().FontSize(18).FontColor(Colors.Blue.Darken2);

                           var culture = new CultureInfo("es-ES");
                           var dateRangeStr = startDate.Date == endDate.Date
                               ? startDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()
                               : $"{startDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()} - {endDate.ToString("dd 'DE' MMMM 'DE' yyyy", culture).ToUpper()}";

                           col.Item().AlignCenter().Text($"INCIDENCIAS RELOJ CHECADOR: {dateRangeStr}").FontSize(10).FontColor(Colors.Grey.Medium);
                       });
                   });

               page.Content()
                   .PaddingVertical(0.5f, Unit.Centimetre)
                   .Table(table =>
                   {
                       table.ColumnsDefinition(columns =>
                       {
                           columns.ConstantColumn(35); // Id
                           columns.RelativeColumn(3); // Name
                           columns.ConstantColumn(50); // Date
                           columns.RelativeColumn(); // Sch In
                           columns.RelativeColumn(); // Sch Out
                           columns.RelativeColumn(); // In
                           columns.RelativeColumn(); // Out
                           columns.RelativeColumn(); // Worked
                           columns.RelativeColumn(); // Overtime
                           columns.RelativeColumn(2); // Branch
                           columns.ConstantColumn(30); // Abs
                           columns.ConstantColumn(30); // Rest
                           columns.ConstantColumn(30); // Late
                       });

                       table.Header(header =>
                       {
                           header.Cell().Element(HeaderStyle).Text("ID");
                           header.Cell().Element(HeaderStyle).Text("Nombre");
                           header.Cell().Element(HeaderStyle).Text("Fecha");
                           header.Cell().Element(HeaderStyle).Text("H. Ent");
                           header.Cell().Element(HeaderStyle).Text("H. Sal");
                           header.Cell().Element(HeaderStyle).Text("Entrada");
                           header.Cell().Element(HeaderStyle).Text("Salida");
                           header.Cell().Element(HeaderStyle).Text("T. Trab");
                           header.Cell().Element(HeaderStyle).Text("T. Ext");
                           header.Cell().Element(HeaderStyle).Text("Sucursal");
                           header.Cell().Element(HeaderStyle).Text("Falta");
                           header.Cell().Element(HeaderStyle).Text("Desc.");
                           header.Cell().Element(HeaderStyle).Text("Ret.");

                           static IContainer HeaderStyle(IContainer container)
                           {
                               return container
                                   .Background(Colors.Blue.Darken2)
                                   .PaddingVertical(5)
                                   .PaddingHorizontal(2)
                                   .AlignMiddle()
                                   .AlignCenter()
                                   .DefaultTextStyle(x => x.SemiBold().FontColor(Colors.White));
                           }
                       });

                       var employeeGroups = attendanceData.GroupBy(x => x.EmployeeId);

                       foreach (var group in employeeGroups)
                       {
                           var items = group.ToList();

                           for (int i = 0; i < items.Count; i++)
                           {
                               var item = items[i];
                               bool isFirstDay = (i == 0);
                               bool isLastDay = (i == items.Count - 1);

                               var overtimeStr = CalculateOvertimeString(item);

                               var worked = TimeSpan.FromMinutes(item.TotalWorkedMinutes);

                               var workedStr = worked == TimeSpan.Zero ? "" : $"{(int)worked.TotalHours:00}:{worked.Minutes:00}";
                               var bgColor = (i % 2 == 0) ? Colors.White : Colors.Grey.Lighten4;

                               float borderWidth = isLastDay ? 2f : 1f;
                               string borderColor = isLastDay ? Colors.Blue.Darken2 : Colors.Grey.Lighten3;

                               if (isFirstDay)
                               {
                                   table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.EmployeeId).Bold().FontColor(Colors.Blue.Darken3);
                                   table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor).AlignLeft()).Text(item.EmployeeName).Bold().FontColor(Colors.Blue.Darken3);
                               }
                               else
                               {
                                   table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.EmployeeId);
                                   table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor).AlignLeft()).Text(item.EmployeeName);
                               }

                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.Date.ToString("dd/MM/yyyy"));
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.ScheduledCheckIn?.ToString(@"hh\:mm") ?? "--");
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.ScheduledCheckOut?.ToString(@"hh\:mm") ?? "--");
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(FormatDateTime(item.ActualCheckIn, item.Date, "--"));
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(FormatDateTime(item.ActualCheckOut, item.Date, "--"));
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(workedStr);
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(overtimeStr);
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor).AlignLeft()).Text(item.BranchName);

                               // Indicators with colors
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.IsAbsent ? "1FINJ" : "").FontColor(Colors.Red.Medium).Bold();
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.WorkedOnRestDay ? "1DFT" : "").FontColor(Colors.Green.Darken1).Bold();
                               table.Cell().Element(c => BodyStyle(c, bgColor, borderWidth, borderColor)).Text(item.LateMinutes > 0 ? "1RET" : "").FontColor(Colors.Orange.Darken2).Bold();
                           }
                       }

                       static IContainer BodyStyle(IContainer container, string backgroundColor, float borderBottomWidth, string borderBottomColor)
                       {
                           return container
                               .Background(backgroundColor)
                               .BorderBottom(borderBottomWidth)
                               .BorderColor(borderBottomColor)
                               .PaddingVertical(4)
                               .PaddingHorizontal(2)
                               .AlignMiddle()
                               .AlignCenter();
                       }
                   });

               page.Footer()
                   .AlignCenter()
                   .Text(x =>
                   {
                       x.Span("Página ");
                       x.CurrentPageNumber();
                       x.Span(" de ");
                       x.TotalPages();
                   });
           });
       })
       .GeneratePdf();
    }

    private string CalculateOvertimeString(AttendanceReportViewDto item)
    {
        if (item.RoundedOvertimeMinutes <= 0) return "";

        var ts = TimeSpan.FromMinutes(item.RoundedOvertimeMinutes);
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}";
    }

    public byte[] GenerateBranchesExcel(IEnumerable<BranchDto> branches)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Sucursales");

        // Headers
        worksheet.Cell(1, 1).Value = "Código";
        worksheet.Cell(1, 2).Value = "Nombre";
        worksheet.Cell(1, 3).Value = "Dirección";
        worksheet.Cell(1, 4).Value = "Externa";
        worksheet.Cell(1, 5).Value = "Host Externo";

        var header = worksheet.Range("A1:E1");
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;

        int row = 2;
        foreach (var item in branches)
        {
            worksheet.Cell(row, 1).Value = item.Code;
            worksheet.Cell(row, 2).Value = item.Name;
            worksheet.Cell(row, 3).Value = item.Address;
            worksheet.Cell(row, 4).Value = item.IsExternal ? "Sí" : "No";
            worksheet.Cell(row, 5).Value = item.ExternalHost;
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateDepartmentsExcel(IEnumerable<DepartmentDto> departments)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Departamentos");

        // Headers
        worksheet.Cell(1, 1).Value = "Nombre";
        worksheet.Cell(1, 2).Value = "Descripción";

        var header = worksheet.Range("A1:B1");
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;

        int row = 2;
        foreach (var item in departments)
        {
            worksheet.Cell(row, 1).Value = item.Name;
            worksheet.Cell(row, 2).Value = item.Description;
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateEmployeesExcel(IEnumerable<EmployeeDto> employees)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Empleados");

        // Headers
        worksheet.Cell(1, 1).Value = "ID";
        worksheet.Cell(1, 2).Value = "Nombre";
        worksheet.Cell(1, 3).Value = "Apellido";
        worksheet.Cell(1, 4).Value = "Email";
        worksheet.Cell(1, 5).Value = "Telefono";
        worksheet.Cell(1, 6).Value = "Fecha Contratación";
        worksheet.Cell(1, 7).Value = "Genero";
        worksheet.Cell(1, 8).Value = "Sucursal";
        worksheet.Cell(1, 9).Value = "Departamento";
        worksheet.Cell(1, 10).Value = "Puesto";
        worksheet.Cell(1, 11).Value = "Horario";
        worksheet.Cell(1, 12).Value = "Dia Descanso";
        worksheet.Cell(1, 13).Value = "CURP";

        var header = worksheet.Range("A1:M1");
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;

        int row = 2;
        foreach (var emp in employees)
        {
            worksheet.Cell(row, 1).Value = emp.Id;
            worksheet.Cell(row, 2).Value = emp.FirstName;
            worksheet.Cell(row, 3).Value = emp.LastName;
            worksheet.Cell(row, 4).Value = emp.Email;
            worksheet.Cell(row, 5).Value = emp.PhoneNumber;
            worksheet.Cell(row, 6).Value = emp.HireDate.ToString("dd/MM/yyyy");
            worksheet.Cell(row, 7).Value = emp.Gender.ToString();
            worksheet.Cell(row, 8).Value = emp.BranchName;
            worksheet.Cell(row, 9).Value = emp.DepartmentName;
            worksheet.Cell(row, 10).Value = emp.PositionName;
            worksheet.Cell(row, 11).Value = emp.ScheduleName;
            worksheet.Cell(row, 12).Value = emp.RestDayName;
            worksheet.Cell(row, 13).Value = emp.Curp ?? string.Empty;
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GeneratePositionsExcel(IEnumerable<PositionDto> positions)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Puestos");

        // Headers
        worksheet.Cell(1, 1).Value = "Nombre";
        worksheet.Cell(1, 2).Value = "Descripción";
        worksheet.Cell(1, 3).Value = "Salario Base";

        var header = worksheet.Range("A1:C1");
        header.Style.Font.Bold = true;
        header.Style.Fill.BackgroundColor = XLColor.LightGray;

        int row = 2;
        foreach (var item in positions)
        {
            worksheet.Cell(row, 1).Value = item.Name;
            worksheet.Cell(row, 2).Value = item.Description;
            worksheet.Cell(row, 3).Value = item.BaseSalary;
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateAttendanceCardsPdf(
        Dictionary<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>> groupedData,
        DateTime startDate,
        DateTime endDate,
        string companyName,
        byte[]? companyLogo,
        bool includeOvertime = true,
        CardObservationKinds observationKinds = CardObservationKinds.All)
    {
        var durationDays = (endDate.Date - startDate.Date).TotalDays + 1;
        bool useHalfPage = durationDays <= 7;

        return Document.Create(container =>
        {
            if (useHalfPage)
            {
                var groupsList = groupedData.ToList();
                for (int i = 0; i < groupsList.Count; i += 2)
                {
                    var item1 = groupsList[i];
                    var item2 = (i + 1 < groupsList.Count) ? (KeyValuePair<(string, string), List<AttendanceReportViewDto>>?)groupsList[i + 1] : null;

                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.Margin(1, Unit.Centimetre);
                        page.PageColor(Colors.White);
                        page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Arial));

                        page.Content().Column(col =>
                        {
                            // Card 1
                            // Use Height to constrain it to half page (Letter height ~28cm, margin 2cm = 26cm. Half ~13cm).
                            // We use 12.5cm to be safe.
                            col.Item().Height(12.5f, Unit.Centimetre).Element(c => ComposeAttendanceCard(c, item1, startDate, endDate, companyName, companyLogo, includeOvertime, observationKinds, ObservationsHeightCm(useHalfPage)));

                            if (item2.HasValue)
                            {
                                // Cut Line
                                col.Item().PaddingVertical(0.2f, Unit.Centimetre)
                                   .BorderBottom(1).BorderColor(Colors.Grey.Medium);

                                // Card 2
                                col.Item().PaddingTop(0.2f, Unit.Centimetre).Height(12.5f, Unit.Centimetre).Element(c => ComposeAttendanceCard(c, item2.Value, startDate, endDate, companyName, companyLogo, includeOvertime, observationKinds, ObservationsHeightCm(useHalfPage)));
                            }
                        });
                    });
                }
            }
            else
            {
                // Normal behavior: One card per page
                foreach (var group in groupedData)
                {
                    container.Page(page =>
                    {
                        page.Size(PageSizes.Letter);
                        page.Margin(1, Unit.Centimetre);
                        page.PageColor(Colors.White);
                        page.DefaultTextStyle(x => x.FontSize(10).FontFamily(Fonts.Arial));

                        page.Content().Element(c => ComposeAttendanceCard(c, group, startDate, endDate, companyName, companyLogo, includeOvertime, observationKinds, ObservationsHeightCm(useHalfPage)));
                    });
                }
            }
        }).GeneratePdf();
    }

    private void ComposeAttendanceCard(IContainer container, KeyValuePair<(string EmployeeId, string EmployeeName), List<AttendanceReportViewDto>> group, DateTime startDate, DateTime endDate, string companyName, byte[]? companyLogo, bool includeOvertime, CardObservationKinds observationKinds, float observationsHeightCm)
    {
        var employeeInfo = group.Key;
        var records = group.Value.OrderBy(x => x.Date).ToList();
        var totalOvertimeMinutes = records.Sum(x => x.RoundedOvertimeMinutes);

        container.Column(col =>
        {
            // Header
            col.Item().Column(header =>
             {
                 header.Item().Row(r =>
                 {
                     if (companyLogo != null && companyLogo.Length > 0)
                     {
                         r.ConstantItem(50).PaddingRight(5).Image(companyLogo).FitArea();
                     }

                     r.RelativeItem().Column(c =>
                     {
                         c.Item().AlignCenter().Text(companyName).Bold().FontSize(14);
                         c.Item().AlignCenter().Text("TARJETA DE ASISTENCIA").Bold().FontSize(12);
                         c.Item().AlignCenter().Text($"Del {startDate:dd/MM/yyyy} al {endDate:dd/MM/yyyy}");
                     });
                 });

                 header.Item().PaddingTop(10).Row(row =>
                 {
                     row.RelativeItem().Text($"No. {employeeInfo.EmployeeId}").Bold();
                     row.RelativeItem().AlignRight().Text(employeeInfo.EmployeeName).Bold();
                 });
                 header.Item().PaddingTop(5).LineHorizontal(1);
             });

            // Table Section
            col.Item().PaddingTop(10).Table(table =>
           {
               table.ColumnsDefinition(columns =>
               {
                   columns.RelativeColumn(); // Date
                   columns.RelativeColumn(); // Day
                   columns.RelativeColumn(); // Scheduled In
                   columns.RelativeColumn(); // Scheduled Out
                   columns.RelativeColumn(); // In
                   columns.RelativeColumn(); // Out
                   if (includeOvertime)
                   {
                       columns.RelativeColumn(); // Overtime
                   }
               });

               // Table Header
               table.Header(header =>
               {
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("Fecha").Bold();
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("Día").Bold();
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("H. Entrada").Bold();
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("H. Salida").Bold();
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("Entrada").Bold();
                   header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("Salida").Bold();
                   if (includeOvertime)
                   {
                       header.Cell().Border(1).Background(Colors.Grey.Lighten3).AlignCenter().Padding(2).Text("Hrs. Extra").Bold();
                   }
               });

               // Table Body
               foreach (var record in records)
               {
                   var split = record.ShiftType == AttendanceSystem.Domain.Enumerations.ShiftType.Partido;
                   // Turno partido: las horas de los dos bloques en un renglón ("08:00 / 15:00").
                   var schedInStr = split && record.ScheduledBlock2CheckIn.HasValue
                       ? $"{FormatScheduled(record.ScheduledCheckIn)} / {FormatScheduled(record.ScheduledBlock2CheckIn)}"
                       : FormatScheduled(record.ScheduledCheckIn);
                   var schedOutStr = split && record.ScheduledBlock2CheckOut.HasValue
                       ? $"{FormatScheduled(record.ScheduledCheckOut)} / {FormatScheduled(record.ScheduledBlock2CheckOut)}"
                       : FormatScheduled(record.ScheduledCheckOut);
                   var inStr = split
                       ? $"{FormatCardPunch(record.ActualCheckIn, record.MissingCheckIn)} / {FormatCardPunch(record.ActualBlock2CheckIn, record.MissingBlock2CheckIn)}"
                       : FormatCardPunch(record.ActualCheckIn, record.MissingCheckIn);
                   var outStr = split
                       ? $"{FormatCardPunch(record.ActualBlock1CheckOut, record.MissingBlock1CheckOut)} / {FormatCardPunch(record.ActualCheckOut, record.MissingCheckOut)}"
                       : FormatCardPunch(record.ActualCheckOut, record.MissingCheckOut);

                   BodyCell(table).Text(record.Date.ToString("dd/MM/yyyy"));
                   BodyCell(table).Text(record.Date.ToString("ddd", CardCulture));
                   BodyCell(table).Text(schedInStr);
                   BodyCell(table).Text(schedOutStr);
                   BodyCell(table).Text(inStr);
                   BodyCell(table).Text(outStr);
                   if (includeOvertime)
                   {
                       BodyCell(table).Text(FormatMinuteString(record.RoundedOvertimeMinutes));
                   }
               }

               // Table Footer (Total)
               if (includeOvertime)
               {
                   table.Footer(footer =>
                   {
                       footer.Cell().ColumnSpan(6).Border(1).AlignRight().Padding(2).Text("Total Horas Extra:").Bold();
                       footer.Cell().Border(1).AlignCenter().Padding(2).Text(FormatMinuteString(totalOvertimeMinutes)).Bold();
                   });
               }
           });

            // Observaciones: altura fija para no mover la firma; si no cabe, el texto se reduce.
            // Sin ningún tipo seleccionado el recuadro siempre quedaría vacío, así que no se imprime.
            if (observationKinds != CardObservationKinds.None)
            {
                var observations = AttendanceCardObservations.Lines(records, observationKinds);
                col.Item().PaddingTop(6).Height(observationsHeightCm, Unit.Centimetre).Border(1).Padding(3).Column(box =>
                {
                    box.Item().Text("Observaciones").Bold().FontSize(8);
                    box.Item().ScaleToFit().Column(lines =>
                    {
                        foreach (var line in observations)
                        {
                            lines.Item().Text(line).FontSize(7);
                        }
                    });
                });
            }

            // Signature Section 
            col.Item().PaddingTop(8).Row(row =>
             {
                 // Legal Text
                 row.RelativeItem(2).PaddingRight(10).Text("Previamente de asentar mi firma y mi huella digital en el presente documento, manifiesto que he revisado la relacion de entradas y salidas que el mismo contiene, por lo que acepto de conformidad dicha relacion de fechas y horas que se plasman en esta tarjeta, pues reflejan Fielmente los registros que hice de mis ingresos y egresos en el presente centro de trabajo.")
                    .FontSize(6).Justify();

                 // Signature
                 row.RelativeItem(1).Column(c =>
                 {
                     c.Item().AlignCenter().Container().Width(120).Height(35).BorderBottom(1).BorderColor(Colors.Black);
                     c.Item().AlignCenter().PaddingTop(2).Text("Firma").FontSize(8);
                 });

                 // Fingerprint
                 row.RelativeItem(1).Column(c =>
                 {
                     c.Item().AlignCenter().Container().Width(55).Height(55).Border(1).BorderColor(Colors.Black);
                     c.Item().AlignCenter().PaddingTop(2).Text("Huella").FontSize(8);
                 });
             });
        });
    }



    // La tarjeta se imprime en español sin importar el idioma del servidor.
    private static readonly CultureInfo CardCulture = AttendanceCardObservations.Culture;

    private static float ObservationsHeightCm(bool halfPage) => halfPage ? 2.2f : 4.5f;

    private static IContainer BodyCell(TableDescriptor table) =>
        table.Cell().Border(1).AlignCenter().PaddingVertical(1).PaddingHorizontal(2).DefaultTextStyle(x => x.FontSize(9));

    private static string FormatScheduled(TimeSpan? time) => time?.ToString(@"hh\:mm") ?? "--";

    // La tarjeta muestra solo la hora, también cuando la salida cae al día siguiente.
    private static string FormatCardPunch(DateTime? dt, bool missing) =>
        dt?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? (missing ? "--" : string.Empty);

    private string FormatMinuteString(int minutes)
    {
        if (minutes == 0) return "00:00";
        var ts = TimeSpan.FromMinutes(minutes);
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}";
    }

    private string FormatDateTime(DateTime? dt, DateTime referenceDate, string nullPlaceholder = "")
    {
        if (!dt.HasValue) return nullPlaceholder;
        // If it's the same date, show only time. Otherwise show Date + Time
        return (dt.Value.Date == referenceDate.Date)
            ? dt.Value.ToString("HH:mm")
            : dt.Value.ToString("dd/MM/yyyy HH:mm");
    }

    public byte[] GenerateAdvancedAbsenceExcel(IEnumerable<AdvancedReportSummaryDto> data, DateTime start, DateTime end, bool detailed, bool specificDate, bool showBranch)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Faltas");

        // Styling
        var headerStyle = workbook.Style;
        headerStyle.Font.Bold = true;
        headerStyle.Fill.BackgroundColor = XLColor.LightGray;
        headerStyle.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; // Default for header

        int currentRow = 1;

        if (specificDate)
        {
            // --- Specific Date Format ---
            // Columns: Fecha | ID | Nombre | Dept | Puesto | [Sucursal] | Falta
            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "Fecha";
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";
            worksheet.Cell(currentRow, col++).Value = "Falta";

            // Apply header style explicitly to the range
            var range = worksheet.Range(currentRow, 1, currentRow, col - 1);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            foreach (var summary in data)
            {
                foreach (var detail in summary.Details)
                {
                    if (detail.IsAbsent)
                    {
                        col = 1;
                        worksheet.Cell(currentRow, col++).Value = detail.Date.ToShortDateString();
                        worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                        worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                        if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;
                        worksheet.Cell(currentRow, col++).Value = "1FINJ";
                        currentRow++;
                    }
                }
            }
        }
        else
        {
            // --- Range / Period Format ---
            if (!detailed)
            {
                // --- Summary View ---
                // Columns: ID de empleado | Nombre | Total de faltas
                worksheet.Cell(currentRow, 1).Value = "ID de Empleado";
                worksheet.Cell(currentRow, 2).Value = "Nombre";
                worksheet.Cell(currentRow, 3).Value = "Total de Faltas";

                var range = worksheet.Range(currentRow, 1, currentRow, 3);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    if (summary.Count > 0)
                    {
                        worksheet.Cell(currentRow, 1).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, 2).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, 3).Value = summary.Count;
                        currentRow++;
                    }
                }
            }
            else
            {
                // --- Detailed View (Pivot) ---
                // Columns: ID | Nombre | Dept | Puesto | [Sucursal] | [Date 1] | [Date 2] ... | Total
                int col = 1;
                worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
                worksheet.Cell(currentRow, col++).Value = "Nombre";
                worksheet.Cell(currentRow, col++).Value = "Departamento";
                worksheet.Cell(currentRow, col++).Value = "Puesto";
                if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";

                // Save start column for dates
                int dateColStart = col;

                // Using start/end from arguments to build columns
                var dates = new List<DateTime>();
                var currentDt = start.Date;
                var endDt = end.Date;

                while (currentDt <= endDt)
                {
                    dates.Add(currentDt);
                    worksheet.Cell(currentRow, col).Value = currentDt.ToString("dd/MM");
                    col++;
                    currentDt = currentDt.AddDays(1);
                }

                int totalColIndex = col;
                worksheet.Cell(currentRow, totalColIndex).Value = "Total";

                var range = worksheet.Range(currentRow, 1, currentRow, totalColIndex);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    if (summary.Count == 0) continue;

                    col = 1;
                    worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                    worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                    worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                    worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                    if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;

                    var absenceDates = summary.Details
                        .Where(d => d.IsAbsent)
                        .Select(d => d.Date.Date)
                        .ToHashSet();

                    int dateCol = dateColStart;
                    foreach (var dt in dates)
                    {
                        if (absenceDates.Contains(dt))
                        {
                            worksheet.Cell(currentRow, dateCol).Value = "1FINJ";
                            worksheet.Cell(currentRow, dateCol).Style.Font.FontColor = XLColor.Red;
                            worksheet.Cell(currentRow, dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        }
                        dateCol++;
                    }

                    worksheet.Cell(currentRow, totalColIndex).Value = summary.Count;
                    currentRow++;
                }
            }
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateWorkedRestDayExcel(IEnumerable<AdvancedReportSummaryDto> data, DateTime start, DateTime end, bool detailed, bool showBranch)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Descanso Trabajado");

        // Styling
        var headerStyle = workbook.Style;
        headerStyle.Font.Bold = true;
        headerStyle.Fill.BackgroundColor = XLColor.LightGray;
        headerStyle.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        int currentRow = 1;

        if (detailed)
        {
            // --- Detailed View (Pivot/Expanded) ---
            // Requested: ID | Nombre | Dept | Puesto | Sucursal (Optional) | [Date 1] | [Date 2] ... | Total
            // Note: User asked for "Detailed" to have Date Columns with 1DFT.

            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";

            int dateColStart = col;

            var dates = new List<DateTime>();
            var currentDt = start.Date;
            var endDt = end.Date;

            while (currentDt <= endDt)
            {
                dates.Add(currentDt);
                worksheet.Cell(currentRow, col).Value = currentDt.ToString("dd/MM");
                col++;
                currentDt = currentDt.AddDays(1);
            }

            int totalColIndex = col;
            worksheet.Cell(currentRow, totalColIndex).Value = "Total";

            var range = worksheet.Range(currentRow, 1, currentRow, totalColIndex);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            foreach (var summary in data)
            {
                if (summary.Count == 0) continue;

                col = 1;
                worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;

                var workedRestDays = summary.Details
                    .Where(d => d.WorkedOnRestDay)
                    .Select(d => d.Date.Date)
                    .ToHashSet();

                int dateCol = dateColStart;
                foreach (var dt in dates)
                {
                    if (workedRestDays.Contains(dt))
                    {
                        worksheet.Cell(currentRow, dateCol).Value = "1DFT";
                        worksheet.Cell(currentRow, dateCol).Style.Font.FontColor = XLColor.Green;
                        worksheet.Cell(currentRow, dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                    }
                    dateCol++;
                }

                worksheet.Cell(currentRow, totalColIndex).Value = summary.Count;
                currentRow++;
            }
        }
        else
        {
            // --- Summary View ---
            // ID | Nombre | Dept | Puesto | Sucursal (Optional) | Total
            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";
            worksheet.Cell(currentRow, col++).Value = "Total Descansos Trabajados";

            var range = worksheet.Range(currentRow, 1, currentRow, col - 1);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            foreach (var summary in data)
            {
                if (summary.Count > 0)
                {
                    col = 1;
                    worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                    worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                    worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                    worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                    if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;
                    worksheet.Cell(currentRow, col++).Value = summary.Count;
                    currentRow++;
                }
            }
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
    public byte[] GenerateLateArrivalExcel(IEnumerable<AdvancedReportSummaryDto> data, DateTime start, DateTime end, bool detailed, bool specificDate, bool showBranch)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Retardos");

        // Styling
        var headerStyle = workbook.Style;
        headerStyle.Font.Bold = true;
        headerStyle.Fill.BackgroundColor = XLColor.LightGray;
        headerStyle.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        int currentRow = 1;

        if (specificDate)
        {
            // --- Specific Date Format ---
            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "Fecha";
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";
            worksheet.Cell(currentRow, col++).Value = "Retardo";

            var range = worksheet.Range(currentRow, 1, currentRow, col - 1);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            foreach (var summary in data)
            {
                foreach (var detail in summary.Details)
                {
                    if (detail.LateMinutes > 0)
                    {
                        col = 1;
                        worksheet.Cell(currentRow, col++).Value = detail.Date.ToShortDateString();
                        worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                        worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                        if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;
                        worksheet.Cell(currentRow, col++).Value = "1RET";
                        worksheet.Cell(currentRow, col - 1).Style.Font.FontColor = XLColor.Orange;
                        currentRow++;
                    }
                }
            }
        }
        else
        {
            if (!detailed)
            {
                // --- Summary View ---
                worksheet.Cell(currentRow, 1).Value = "ID de Empleado";
                worksheet.Cell(currentRow, 2).Value = "Nombre";
                worksheet.Cell(currentRow, 3).Value = "Total Retardos";

                var range = worksheet.Range(currentRow, 1, currentRow, 3);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    if (summary.Count > 0)
                    {
                        worksheet.Cell(currentRow, 1).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, 2).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, 3).Value = summary.Count;
                        currentRow++;
                    }
                }
            }
            else
            {
                // --- Detailed View (Pivot) ---
                int col = 1;
                worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
                worksheet.Cell(currentRow, col++).Value = "Nombre";
                worksheet.Cell(currentRow, col++).Value = "Departamento";
                worksheet.Cell(currentRow, col++).Value = "Puesto";
                if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";

                int dateColStart = col;

                var dates = new List<DateTime>();
                var currentDt = start.Date;
                var endDt = end.Date;

                while (currentDt <= endDt)
                {
                    dates.Add(currentDt);
                    worksheet.Cell(currentRow, col).Value = currentDt.ToString("dd/MM");
                    col++;
                    currentDt = currentDt.AddDays(1);
                }

                int totalColIndex = col;
                worksheet.Cell(currentRow, totalColIndex).Value = "Total";

                var range = worksheet.Range(currentRow, 1, currentRow, totalColIndex);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    if (summary.Count == 0) continue;

                    col = 1;
                    worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                    worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                    worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                    worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                    if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;

                    var lateDates = summary.Details
                        .Where(d => d.LateMinutes > 0)
                        .Select(d => d.Date.Date)
                        .ToHashSet();

                    int dateCol = dateColStart;
                    foreach (var dt in dates)
                    {
                        if (lateDates.Contains(dt))
                        {
                            worksheet.Cell(currentRow, dateCol).Value = "1RET";
                            worksheet.Cell(currentRow, dateCol).Style.Font.FontColor = XLColor.Orange;
                            worksheet.Cell(currentRow, dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        }
                        dateCol++;
                    }

                    worksheet.Cell(currentRow, totalColIndex).Value = summary.Count;
                    currentRow++;
                }
            }
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    private string FormatMinuteString(double minutes)
    {
        if (minutes == 0) return "--:--";
        var ts = TimeSpan.FromMinutes(minutes);
        return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}";
    }

    public byte[] GenerateOvertimeExcel(IEnumerable<AdvancedReportSummaryDto> data, DateTime start, DateTime end, bool detailed, bool specificDate, bool showBranch, bool groupByDepartment = false)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Horas Extra");

        // Styling
        var headerStyle = workbook.Style;
        headerStyle.Font.Bold = true;
        headerStyle.Fill.BackgroundColor = XLColor.LightGray;
        headerStyle.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        int currentRow = 1;

        if (groupByDepartment)
        {
            // --- Group By Department Format ---
            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Total Horas Extra";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            worksheet.Cell(currentRow, col++).Value = "Total Horas Extra por Depto";
            worksheet.Cell(currentRow, col++).Value = "Observaciones";

            var range = worksheet.Range(currentRow, 1, currentRow, col - 1);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            var groupedData = data.GroupBy(s => s.DepartmentName).OrderBy(g => string.IsNullOrEmpty(g.Key) ? "ZZZ" : g.Key);

            foreach (var group in groupedData)
            {
                var employees = group.ToList();
                var validEmployees = employees.Where(s => s.TotalMetric > 0).ToList();

                if (!validEmployees.Any()) continue;

                int startRow = currentRow;
                var totalDeptMins = validEmployees.Sum(e => e.TotalMetric);

                foreach (var emp in validEmployees)
                {
                    col = 1;
                    worksheet.Cell(currentRow, col++).Value = $"'{emp.EmployeeId}";
                    worksheet.Cell(currentRow, col++).Value = emp.EmployeeName;
                    worksheet.Cell(currentRow, col++).Value = FormatMinuteString(emp.TotalMetric);
                    worksheet.Cell(currentRow, col++).Value = string.IsNullOrEmpty(group.Key) ? "Sin Departamento" : group.Key;
                    worksheet.Cell(currentRow, col++).Value = emp.PositionName;
                    worksheet.Cell(currentRow, col++).Value = FormatMinuteString(totalDeptMins);
                    worksheet.Cell(currentRow, col++).Value = ""; // Observaciones

                    currentRow++;
                }

                if (currentRow > startRow + 1)
                {
                    var mergeRange = worksheet.Range(startRow, 6, currentRow - 1, 6);
                    mergeRange.Merge();
                    mergeRange.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                    mergeRange.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                }
            }
        }
        else if (specificDate)
        {
            // --- Specific Date Format ---
            int col = 1;
            worksheet.Cell(currentRow, col++).Value = "Fecha";
            worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
            worksheet.Cell(currentRow, col++).Value = "Nombre";
            worksheet.Cell(currentRow, col++).Value = "Departamento";
            worksheet.Cell(currentRow, col++).Value = "Puesto";
            if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";
            worksheet.Cell(currentRow, col++).Value = "Horas Extra";

            var range = worksheet.Range(currentRow, 1, currentRow, col - 1);
            range.Style.Font.Bold = true;
            range.Style.Fill.BackgroundColor = XLColor.LightGray;
            range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

            currentRow++;

            foreach (var summary in data)
            {
                foreach (var detail in summary.Details)
                {
                    if (detail.OvertimeMinutes > 0)
                    {
                        col = 1;
                        worksheet.Cell(currentRow, col++).Value = detail.Date.ToShortDateString();
                        worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                        worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                        if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;

                        int mins = (int)Math.Round(detail.OvertimeMinutes);
                        int he2MinsToday = Math.Min(mins, 3 * 60);
                        int he3MinsToday = mins - he2MinsToday;

                        string otStr = "";
                        if (he2MinsToday > 0)
                        {
                            double he2 = he2MinsToday / 60 + (he2MinsToday % 60) / 100.0;
                            otStr = $"{he2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE2";
                        }
                        if (he3MinsToday > 0)
                        {
                            double he3 = he3MinsToday / 60 + (he3MinsToday % 60) / 100.0;
                            otStr += string.IsNullOrEmpty(otStr) ? $"{he3.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE3" : $",{he3.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE3";
                        }

                        worksheet.Cell(currentRow, col++).Value = otStr;
                        worksheet.Cell(currentRow, col - 1).Style.Font.FontColor = XLColor.Blue;

                        currentRow++;
                    }
                }
            }
        }
        else
        {
            if (!detailed)
            {
                // --- Summary View ---
                worksheet.Cell(currentRow, 1).Value = "ID de Empleado";
                worksheet.Cell(currentRow, 2).Value = "Nombre";
                worksheet.Cell(currentRow, 3).Value = "Total Horas Extra";

                var range = worksheet.Range(currentRow, 1, currentRow, 3);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    var totalMins = summary.TotalMetric;
                    if (totalMins > 0)
                    {
                        worksheet.Cell(currentRow, 1).Value = $"'{summary.EmployeeId}";
                        worksheet.Cell(currentRow, 2).Value = summary.EmployeeName;
                        worksheet.Cell(currentRow, 3).Value = FormatMinuteString(totalMins);
                        currentRow++;
                    }
                }
            }
            else
            {
                // --- Detailed View (Pivot) ---
                int col = 1;
                worksheet.Cell(currentRow, col++).Value = "ID de Empleado";
                worksheet.Cell(currentRow, col++).Value = "Nombre";
                worksheet.Cell(currentRow, col++).Value = "Departamento";
                worksheet.Cell(currentRow, col++).Value = "Puesto";
                if (showBranch) worksheet.Cell(currentRow, col++).Value = "Sucursal";

                int dateColStart = col;

                var dates = new List<DateTime>();
                var currentDt = start.Date;
                var endDt = end.Date;

                while (currentDt <= endDt)
                {
                    dates.Add(currentDt);
                    worksheet.Cell(currentRow, col).Value = currentDt.ToString("dd/MM");
                    col++;
                    currentDt = currentDt.AddDays(1);
                }

                int totalColIndex = col;
                worksheet.Cell(currentRow, totalColIndex).Value = "Total";

                var range = worksheet.Range(currentRow, 1, currentRow, totalColIndex);
                range.Style.Font.Bold = true;
                range.Style.Fill.BackgroundColor = XLColor.LightGray;
                range.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

                currentRow++;

                foreach (var summary in data)
                {
                    if (summary.Details.Sum(d => d.OvertimeMinutes) == 0) continue;

                    col = 1;
                    worksheet.Cell(currentRow, col++).Value = $"'{summary.EmployeeId}";
                    worksheet.Cell(currentRow, col++).Value = summary.EmployeeName;
                    worksheet.Cell(currentRow, col++).Value = summary.DepartmentName;
                    worksheet.Cell(currentRow, col++).Value = summary.PositionName;
                    if (showBranch) worksheet.Cell(currentRow, col++).Value = summary.BranchName;

                    var otDict = summary.Details
                        .Where(d => d.OvertimeMinutes > 0)
                        .OrderBy(d => d.Date)
                        .ToList();

                    int accumulatedHE2Mins = 0;
                    int accumulatedHE3Mins = 0;

                    int dateCol = dateColStart;
                    foreach (var dt in dates)
                    {
                        var detail = otDict.FirstOrDefault(d => d.Date.Date == dt);
                        if (detail != null)
                        {
                            int mins = (int)Math.Round(detail.OvertimeMinutes);

                            int he2MinsToday = Math.Min(mins, 3 * 60);
                            if (accumulatedHE2Mins + he2MinsToday > 9 * 60)
                            {
                                he2MinsToday = Math.Max(0, 9 * 60 - accumulatedHE2Mins);
                            }

                            int he3MinsToday = mins - he2MinsToday;
                            accumulatedHE2Mins += he2MinsToday;
                            accumulatedHE3Mins += he3MinsToday;

                            string otStr = "";
                            if (he2MinsToday > 0)
                            {
                                double he2 = he2MinsToday / 60 + (he2MinsToday % 60) / 100.0;
                                string he2Formatted = he2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                                otStr = $"{he2Formatted}HE2";
                            }
                            if (he3MinsToday > 0)
                            {
                                double he3 = he3MinsToday / 60 + (he3MinsToday % 60) / 100.0;
                                string he3Formatted = he3.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                                otStr += string.IsNullOrEmpty(otStr) ? $"{he3Formatted}HE3" : $",{he3Formatted}HE3";
                            }

                            worksheet.Cell(currentRow, dateCol).Value = otStr;
                            worksheet.Cell(currentRow, dateCol).Style.Font.FontColor = XLColor.Blue;
                            worksheet.Cell(currentRow, dateCol).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                        }
                        dateCol++;
                    }

                    string totalOtStr = "";
                    if (accumulatedHE2Mins > 0)
                    {
                        double he2 = accumulatedHE2Mins / 60 + (accumulatedHE2Mins % 60) / 100.0;
                        totalOtStr = $"{he2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE2";
                    }
                    if (accumulatedHE3Mins > 0)
                    {
                        double he3 = accumulatedHE3Mins / 60 + (accumulatedHE3Mins % 60) / 100.0;
                        totalOtStr += string.IsNullOrEmpty(totalOtStr) ? $"{he3.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE3" : $",{he3.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}HE3";
                    }
                    if (string.IsNullOrEmpty(totalOtStr)) totalOtStr = "0";

                    worksheet.Cell(currentRow, totalColIndex).Value = totalOtStr;
                    currentRow++;
                }
            }
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }
    public byte[] GenerateAttendanceLogsExcel(IEnumerable<AttendanceLogViewDto> logs)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Logs de Asistencia");

        // Headers
        string[] headers = { "ID Empleado", "Nombre", "Fecha", "Hora", "Tipo Asignación" };
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            StyleHeaderCell(cell);
        }

        // Sort by ID (ascending)
        var sortedLogs = logs.OrderBy(x =>
        {
            if (long.TryParse(x.EmployeeId, out var id)) return id;
            return long.MaxValue;
        }).ThenBy(x => x.EmployeeId)
          .ThenBy(x => x.CheckTime);

        int row = 2;
        foreach (var log in sortedLogs)
        {
            SetCell(worksheet, row, 1, log.EmployeeId);
            SetCell(worksheet, row, 2, log.EmployeeName);
            SetCell(worksheet, row, 3, log.CheckTime.ToString("dd/MM/yyyy"));
            SetCell(worksheet, row, 4, log.CheckTime.ToString("HH:mm:ss"));
            SetCell(worksheet, row, 5, log.EntryType);
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateExternalAttendanceLogsExcel(IEnumerable<ExternalAttendanceLogViewDto> logs)
    {
        using var workbook = new XLWorkbook();
        var worksheet = workbook.Worksheets.Add("Logs Externos");

        string[] headers = {
            "Sucursal", "Código", "ID Empleado", "Nombre", "Fecha", "Hora",
            "Método", "Dispositivo", "Estado", "Reintentos", "Error"
        };
        for (int i = 0; i < headers.Length; i++)
        {
            var cell = worksheet.Cell(1, i + 1);
            cell.Value = headers[i];
            StyleHeaderCell(cell);
        }

        var sortedLogs = logs
            .OrderBy(x => x.BranchCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => long.TryParse(x.EmployeeId, out var id) ? id : long.MaxValue)
            .ThenBy(x => x.EmployeeId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.CheckTime);

        int row = 2;
        foreach (var log in sortedLogs)
        {
            SetCell(worksheet, row, 1, log.BranchName);
            SetCell(worksheet, row, 2, log.BranchCode);
            SetCell(worksheet, row, 3, log.EmployeeId);
            SetCell(worksheet, row, 4, log.EmployeeName);
            SetCell(worksheet, row, 5, log.CheckTime.ToString("dd/MM/yyyy"));
            SetCell(worksheet, row, 6, log.CheckTime.ToString("HH:mm:ss"));
            SetCell(worksheet, row, 7, log.VerifyMethod);
            SetCell(worksheet, row, 8, log.DeviceName);
            SetCell(worksheet, row, 9, log.StatusName);
            SetCell(worksheet, row, 10, log.RetryCount);
            SetCell(worksheet, row, 11, log.ErrorMessage ?? string.Empty);
            row++;
        }

        worksheet.Columns().AdjustToContents();

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return stream.ToArray();
    }

    public byte[] GenerateContpaqiNominaExport(IEnumerable<AttendanceReportViewDto> attendanceData)
    {
        var sb = new System.Text.StringBuilder();
        // Layout: CódigoEmpleado, Fecha, TipoIncidencia, Valor
        // TipoIncidencia (Sugeridos): 1=Falta, 2=Retardo, 3=HoraExtra

        foreach (var item in attendanceData)
        {
            var dateStr = item.Date.ToString("dd/MM/yyyy");

            // 1. Faltas
            if (item.IsAbsent && !item.IsRestDay)
            {
                sb.AppendLine($"{item.EmployeeId},{dateStr},1,1");
            }

            // 2. Retardos (Si tienen minutos de retardo)
            if (item.LateMinutes > 0)
            {
                sb.AppendLine($"{item.EmployeeId},{dateStr},2,1"); // 1 evento de retardo
            }

            // 3. Horas Extra (En horas decimales)
            if (item.RoundedOvertimeMinutes > 0)
            {
                double hours = Math.Round(item.RoundedOvertimeMinutes / 60.0, 2);
                sb.AppendLine($"{item.EmployeeId},{dateStr},3,{hours.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return System.Text.Encoding.UTF8.GetBytes(sb.ToString());
    }

    public byte[] GenerateAspelNoiExport(IEnumerable<AttendanceReportViewDto> attendanceData)
    {
        var sb = new System.Text.StringBuilder();
        // Layout Aspel NOI (Movimientos): ClaveEmpleado, Fecha, ClaveIncidencia, Cantidad
        // ClaveIncidencia (Sugeridos): F=Falta, R=Retardo, HE=HoraExtra

        foreach (var item in attendanceData)
        {
            var dateStr = item.Date.ToString("dd/MM/yyyy");

            if (item.IsAbsent && !item.IsRestDay)
            {
                sb.AppendLine($"{item.EmployeeId},{dateStr},F,1");
            }

            if (item.LateMinutes > 0)
            {
                sb.AppendLine($"{item.EmployeeId},{dateStr},R,1");
            }

            if (item.RoundedOvertimeMinutes > 0)
            {
                double hours = Math.Round(item.RoundedOvertimeMinutes / 60.0, 2);
                sb.AppendLine($"{item.EmployeeId},{dateStr},HE,{hours.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        return System.Text.Encoding.UTF8.GetBytes(sb.ToString());
    }
}
