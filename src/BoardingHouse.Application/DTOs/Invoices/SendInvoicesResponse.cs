namespace BoardingHouse.Application.DTOs.Invoices;

/// <param name="SkippedCount">Nobody can receive them, or they were sent or settled in the meantime.</param>
/// <param name="FailedCount">Unexpected errors: still waiting, so sending again picks them up.</param>
public record SendInvoicesResponse(int SentCount, int SkippedCount, int FailedCount);
