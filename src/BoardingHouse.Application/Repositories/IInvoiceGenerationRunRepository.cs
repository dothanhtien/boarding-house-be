using BoardingHouse.Domain.Invoicing;

namespace BoardingHouse.Application.Repositories;

public interface IInvoiceGenerationRunRepository
{
    Task AddAsync(InvoiceGenerationRun run, CancellationToken cancellationToken = default);
}
