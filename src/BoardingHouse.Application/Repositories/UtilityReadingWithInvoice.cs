using BoardingHouse.Application.Common;
using BoardingHouse.Domain.Utilities;

namespace BoardingHouse.Application.Repositories;

public sealed record UtilityReadingWithInvoice(
    UtilityReading Reading, MediaLocation? Media, Guid? InvoiceId, string? InvoiceNumber);
