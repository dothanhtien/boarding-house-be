using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.Organizations;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Organizations;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

// Only the race a request cannot reproduce on demand; the rest is in OrganizationSettingsControllerIntegrationTests
public class OrganizationSettingsServiceTests
{
    [Fact]
    public async Task UpsertAsync_SettingsCreatedConcurrently_AppliesTheRequestToTheOtherRow()
    {
        var organizationId = Guid.NewGuid();
        var createdByTheOther = OrganizationSettings.DefaultsFor(organizationId);
        TestEntities.Set(createdByTheOther, new { InvoiceReminderDaysBefore = 5 });

        var settingsRepository = new Mock<IOrganizationSettingsRepository>();
        settingsRepository
            .SetupSequence(r => r.GetByOrganizationIdAsync(organizationId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((OrganizationSettings?)null)
            .ReturnsAsync(createdByTheOther);
        var organizationRepository = new Mock<IOrganizationRepository>();
        organizationRepository.Setup(r => r.ExistsAsync(organizationId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var scopeAccessor = new Mock<IOrganizationScopeAccessor>();
        scopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.OrganizationSetting, PermissionActions.Update, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizationScope { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() });
        var currentUserAccessor = new Mock<ICurrentUserAccessor>();
        currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(TestEntities.New<User>(new { FullName = "Owner" }));
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .SetupSequence(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException("pk_organization_settings", new Exception("duplicate key")))
            .ReturnsAsync(1);
        var service = new OrganizationSettingsService(
            settingsRepository.Object,
            organizationRepository.Object,
            Mock.Of<IOrganizationQueries>(),
            unitOfWork.Object,
            currentUserAccessor.Object,
            scopeAccessor.Object,
            NullLogger<OrganizationSettingsService>.Instance);

        var response = await service.UpsertAsync(organizationId, new UpdateOrganizationSettingsRequest { VatRate = 8 });

        Assert.Equal((5, 8), (response.InvoiceReminderDaysBefore, response.VatRate));
        Assert.Equal(8, createdByTheOther.VatRate);
        unitOfWork.Verify(u => u.DiscardChanges(), Times.Once);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Exactly(2));
    }
}
