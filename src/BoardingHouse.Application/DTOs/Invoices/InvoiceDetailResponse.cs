using System.Diagnostics.CodeAnalysis;

namespace BoardingHouse.Application.DTOs.Invoices;

public record InvoiceDetailResponse : InvoiceResponse
{
    public InvoiceDetailResponse() { }

    [SetsRequiredMembers]
    public InvoiceDetailResponse(InvoiceResponse invoice) : base(invoice) { }

    public List<InvoiceItemResponse> Items { get; init; } = [];
}
