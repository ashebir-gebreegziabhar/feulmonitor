namespace GasStationSystem.Services.Interfaces;

public interface IInvoiceDocumentService
{
    /// <summary>Returns the invoice/receipt PDF, or null when the invoice does not exist.</summary>
    Task<byte[]?> GeneratePdfAsync(int invoiceId, string? paperSize);
}
