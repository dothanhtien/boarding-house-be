using Mapster;
using System.Linq.Expressions;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.DTOs.Properties;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.Domain.Properties;

namespace BoardingHouse.Application.Services;

public class PropertyService(
    IPropertyRepository propertyRepository,
    IOrganizationRepository organizationRepository,
    IRoomRepository roomRepository,
    IUtilityServiceRepository utilityServiceRepository,
    IUnitOfWork unitOfWork,
    IOrganizationScopeAccessor organizationScopeAccessor,
    ICurrentOrganizationAccessor currentOrganizationAccessor,
    ICurrentUserAccessor currentUserAccessor,
    ILogger<PropertyService> logger) : IPropertyService
{
    private static readonly Dictionary<string, Expression<Func<Property, object>>> SortableFields = new(StringComparer.OrdinalIgnoreCase)
    {
        [""] = p => p.Name,
        ["name"] = p => p.Name,
        ["createdAt"] = p => p.CreatedAt,
        ["isActive"] = p => p.IsActive
    };

    public async Task<PagedResult<PropertyResponse>> GetAllAsync(PropertyListQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId;

        var scope = await organizationScopeAccessor.GetScopeAsync(PermissionResources.Property, PermissionActions.Read, cancellationToken);
        if (organizationId is not null && !scope.Allows(organizationId.Value))
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId.Value));
        }

        var allowedOrganizationIds = organizationId is null && !scope.IsUnrestricted ? scope.OrganizationIds : null;

        var sortField = SortableFields.GetValueOrDefault(query.SortBy ?? "", SortableFields[""]);
        var paged = await propertyRepository.SearchAsync(
            organizationId, allowedOrganizationIds, query.IsActive, query.Search, query, sortField, query.SortOrder, cancellationToken);

        return new PagedResult<PropertyResponse>
        {
            Items = paged.Items.Adapt<List<PropertyResponse>>(),
            Page = paged.Page,
            PageSize = paged.PageSize,
            TotalItems = paged.TotalItems
        };
    }

    public async Task<List<PropertyLookupResponse>> LookupAsync(PropertyLookupQuery query, CancellationToken cancellationToken = default)
    {
        var organizationId = query.OrganizationId ?? currentOrganizationAccessor.OrganizationId
            ?? throw new AppValidationException("OrganizationId is required — pass it explicitly or set the X-Organization-Id header");

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Property, PermissionActions.Read, cancellationToken: cancellationToken);

        var properties = await propertyRepository.ListActiveByOrganizationIdAsync(organizationId, cancellationToken);
        return properties.Select(p => new PropertyLookupResponse { Id = p.Id, Name = p.Name }).ToList();
    }

    public async Task<PropertyResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var property = await propertyRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Property(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            property.OrganizationId, PermissionResources.Property, PermissionActions.Read, NotFoundMessages.Property(id), cancellationToken);

        return property.Adapt<PropertyResponse>();
    }

    public async Task<PropertyResponse> CreateAsync(CreatePropertyRequest request, CancellationToken cancellationToken = default)
    {
        var organizationId = request.OrganizationId ?? currentOrganizationAccessor.OrganizationId
            ?? throw new AppValidationException("OrganizationId is required — pass it explicitly or set the X-Organization-Id header");

        var organizationExists = await organizationRepository.ExistsAsync(organizationId, cancellationToken);
        if (!organizationExists)
        {
            throw new AppNotFoundException(NotFoundMessages.Organization(organizationId));
        }

        await organizationScopeAccessor.EnsureScopeAsync(
            organizationId, PermissionResources.Property, PermissionActions.Create, cancellationToken: cancellationToken);

        var property = Property.Create(
            organizationId,
            new PropertyDetails(
                request.Name,
                request.Description,
                request.Province,
                request.District,
                request.Ward,
                request.Address,
                IsActive: true,
                request.DefaultBillingDay,
                new LateFeePolicy(request.LateFeeType, request.LateFeeValue, request.LateFeeGraceDays)),
            currentUserAccessor.RequiredUser.Id);

        try
        {
            await propertyRepository.AddAsync(property, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            logger.LogWarning("Create property failed: name already in use in organization ({OrganizationId})", organizationId);
            throw new AppConflictException("A property with this name already exists in the organization");
        }

        logger.LogInformation("Property created ({PropertyId})", property.Id);

        return property.Adapt<PropertyResponse>();
    }

    public async Task<PropertyResponse> UpdateAsync(Guid id, UpdatePropertyRequest request, CancellationToken cancellationToken = default)
    {
        var property = await propertyRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new AppNotFoundException(NotFoundMessages.Property(id));

        await organizationScopeAccessor.EnsureScopeAsync(
            property.OrganizationId,
            PermissionResources.Property,
            PermissionActions.Update,
            NotFoundMessages.Property(id),
            cancellationToken);

        var current = property.Details;
        property.Update(new PropertyDetails(
            request.Name.OrKeep(current.Name)!,
            request.Description.OrKeep(current.Description),
            request.Province.OrKeep(current.Province),
            request.District.OrKeep(current.District),
            request.Ward.OrKeep(current.Ward),
            request.Address.OrKeep(current.Address),
            request.IsActive.OrKeep(current.IsActive),
            request.DefaultBillingDay.OrKeep(current.DefaultBillingDay),
            new LateFeePolicy(
                request.LateFeeType.OrKeep(current.LateFee.Type),
                request.LateFeeValue.OrKeep(current.LateFee.Value),
                request.LateFeeGraceDays.OrKeep(current.LateFee.GraceDays))));

        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (UniqueConstraintViolationException)
        {
            logger.LogWarning("Update property failed: name already in use in organization ({PropertyId})", id);
            throw new AppConflictException("A property with this name already exists in the organization");
        }

        logger.LogInformation("Property updated ({PropertyId})", property.Id);

        return property.Adapt<PropertyResponse>();
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var property = await propertyRepository.GetByIdForUpdateAsync(id, ct)
                ?? throw new AppNotFoundException(NotFoundMessages.Property(id));

            await organizationScopeAccessor.EnsureScopeAsync(
                property.OrganizationId,
                PermissionResources.Property,
                PermissionActions.Delete,
                NotFoundMessages.Property(id),
                ct);

            if (await roomRepository.ExistsByPropertyIdAsync(id, ct))
            {
                logger.LogWarning("Delete property failed: property still has rooms ({PropertyId})", id);
                throw new AppConflictException("Cannot delete a property that still has rooms — delete its rooms first");
            }

            // FOR UPDATE serializes with a concurrent UtilityServiceService.UpdateAsync so the soft-delete below
            // can't overwrite an update committed after our read
            var utilityServices = await utilityServiceRepository.ListByPropertyIdAsync(
                id, type: null, isActive: null, forUpdate: true, ct);
            foreach (var utilityService in utilityServices)
            {
                utilityServiceRepository.SoftDelete(utilityService);
            }

            propertyRepository.SoftDelete(property);
        }, cancellationToken);

        logger.LogInformation("Property soft-deleted ({PropertyId})", id);
    }
}
