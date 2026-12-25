using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Leases;
using BoardingHouse.Application.Queries;
using BoardingHouse.Domain.Leasing;
using BoardingHouse.Domain.Payments;
using BoardingHouse.Infrastructure.Persistence;
using BoardingHouse.Infrastructure.Persistence.Listing;

namespace BoardingHouse.Infrastructure.Queries;

public class LeaseQueries(AppDbContext context) : ILeaseQueries
{
    private static readonly Dictionary<string, Expression<Func<Lease, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = l => l.StartDate,
        ["startDate"] = l => l.StartDate,
        ["createdAt"] = l => l.CreatedAt,
        ["leaseCode"] = l => l.LeaseCode
    };

    private static readonly Expression<Func<Lease, LeaseResponse>> ToLeaseResponse = l => new LeaseResponse
    {
        Id = l.Id,
        OrganizationId = l.OrganizationId,
        PropertyId = l.Room!.PropertyId,
        RoomId = l.RoomId,
        RoomNumber = l.Room.RoomNumber,
        PreviousLeaseId = l.PreviousLeaseId,
        LeaseCode = l.LeaseCode,
        StartDate = l.StartDate,
        EndDate = l.EndDate,
        BillingDay = l.BillingDay,
        MonthlyRent = l.MonthlyRent,
        DepositAmount = l.DepositAmount,
        Status = l.Status,
        SignedAt = l.SignedAt,
        TerminatedAt = l.TerminatedAt,
        TerminationReason = l.TerminationReason,
        CreatedAt = l.CreatedAt,
        UpdatedAt = l.UpdatedAt,
        Tenants = l.Tenants
            .Where(t => t.DeletedAt == null)
            .OrderByDescending(t => t.IsRepresentative)
            .ThenBy(t => t.CreatedAt)
            .ThenBy(t => t.Id)
            .Select(t => new LeaseTenantResponse
            {
                Id = t.Id,
                UserId = t.UserId,
                FullName = t.User!.FullName,
                Phone = t.User.Phone,
                Email = t.User.Email,
                IsRepresentative = t.IsRepresentative,
                JoinedDate = t.JoinedDate,
                LeftDate = t.LeftDate
            })
            .ToList()
    };

    public Task<PagedResult<LeaseResponse>> SearchAsync(
        LeaseListQuery query,
        Guid? organizationId,
        IReadOnlySet<Guid>? allowedOrganizationIds,
        CancellationToken cancellationToken = default)
    {
        var leases = Leases();

        if (organizationId is not null)
        {
            leases = leases.Where(l => l.OrganizationId == organizationId);
        }
        else if (allowedOrganizationIds is not null)
        {
            leases = leases.Where(l => allowedOrganizationIds.Contains(l.OrganizationId));
        }

        if (query.PropertyId is not null)
        {
            leases = leases.Where(l => l.Room!.PropertyId == query.PropertyId);
        }

        if (query.RoomId is not null)
        {
            leases = leases.Where(l => l.RoomId == query.RoomId);
        }

        if (query.Status is not null)
        {
            leases = leases.Where(l => l.Status == query.Status);
        }

        if (query.TenantUserId is not null)
        {
            leases = leases.Where(l => l.Tenants.Any(t => t.UserId == query.TenantUserId && t.DeletedAt == null));
        }

        if (query.AwaitingDepositReturn == true)
        {
            leases = leases.Where(l =>
                (l.Status == LeaseStatus.Expired || l.Status == LeaseStatus.Terminated)
                && !context.Leases.Any(r => r.PreviousLeaseId == l.Id && r.DeletedAt == null)
                && !context.DepositReturns.Any(d => d.LeaseId == l.Id && d.Status != DepositReturnStatus.Cancelled));
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = LikePattern.Contains(query.Search.Trim());
            leases = leases.Where(l => EF.Functions.ILike(l.LeaseCode, pattern, LikePattern.EscapeCharacter));
        }

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);

        return leases.ToPagedResultAsync(query, sortField, query.SortOrder, q => q.Select(ToLeaseResponse), cancellationToken);
    }

    public Task<LeaseResponse?> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        Leases()
            .Where(l => l.Id == id)
            .Select(ToLeaseResponse)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<LeaseStatusHistoryResponse>> ListStatusHistoriesAsync(
        Guid leaseId, CancellationToken cancellationToken = default) =>
        context.LeaseStatusHistories
            .Where(h => h.LeaseId == leaseId)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .Select(h => new LeaseStatusHistoryResponse
            {
                Id = h.Id,
                OldStatus = h.OldStatus,
                NewStatus = h.NewStatus,
                Reason = h.Reason,
                ChangedBy = h.ChangedBy,
                ChangedAt = h.ChangedAt
            })
            .ToListAsync(cancellationToken);

    public async Task<List<LeaseUtilityServiceResponse>> ListUtilityServicesAsync(
        Guid leaseId, CancellationToken cancellationToken = default) =>
        (await UtilityServices(leaseId).ToListAsync(cancellationToken)).Select(ToUtilityServiceResponse).ToList();

    public async Task<LeaseUtilityServiceResponse?> GetUtilityServiceAsync(
        Guid leaseId, Guid serviceId, CancellationToken cancellationToken = default) =>
        await UtilityServices(leaseId).FirstOrDefaultAsync(s => s.ServiceId == serviceId, cancellationToken) is { } service
            ? ToUtilityServiceResponse(service)
            : null;

    // A soft-deleted room or tenant user still shows on the leases it belonged to
    private IQueryable<Lease> Leases() =>
        context.Leases
            .IgnoreQueryFilters()
            .Where(l => l.DeletedAt == null);

    // Loaded as entities: the effective unit price is LeaseUtilityService's rule, not rewritten here.
    // A soft-deleted service still shows on the leases that use it
    private IQueryable<LeaseUtilityService> UtilityServices(Guid leaseId) =>
        context.LeaseUtilityServices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Include(s => s.Service)
            .Where(s => s.LeaseId == leaseId)
            .OrderBy(s => s.Service!.Name)
            .ThenBy(s => s.ServiceId);

    private static LeaseUtilityServiceResponse ToUtilityServiceResponse(LeaseUtilityService leaseService)
    {
        var service = leaseService.Service!;

        return new LeaseUtilityServiceResponse
        {
            ServiceId = leaseService.ServiceId,
            Name = service.Name,
            Type = service.Type,
            BillingMethod = service.BillingMethod,
            Unit = service.Unit,
            DefaultUnitPrice = service.DefaultUnitPrice,
            UnitPriceOverride = leaseService.UnitPriceOverride,
            EffectiveUnitPrice = leaseService.EffectiveUnitPrice(service),
            Quantity = leaseService.Quantity,
            IsActive = leaseService.IsActive,
            ServiceIsActive = service.IsActive,
            CreatedAt = leaseService.CreatedAt,
            UpdatedAt = leaseService.UpdatedAt
        };
    }
}
