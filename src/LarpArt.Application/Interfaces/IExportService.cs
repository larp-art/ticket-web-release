namespace LarpArt.Application.Interfaces;

public interface IExportService
{
    Task<byte[]> ExportOrdersToExcelAsync(Guid eventId, CancellationToken ct = default);
    Task<byte[]> ExportUsersToExcelAsync(CancellationToken ct = default);
    Task<byte[]> ExportApplicationsToExcelAsync(Guid eventId, CancellationToken ct = default);
    Task<byte[]> ExportRegistrationsToExcelAsync(Guid eventId, CancellationToken ct = default);
}
