using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.PaymentGateways;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Payments;
using BoardingHouse.UnitTests.Fixtures;

namespace BoardingHouse.UnitTests.Services;

// Only the race a request cannot reproduce on demand; the rest is in OrganizationPaymentGatewaysControllerIntegrationTests
public class OrganizationPaymentGatewayServiceTests
{
    [Fact]
    public async Task UpsertAsync_CredentialsChangedConcurrently_AsksToReload()
    {
        var organizationRepository = new Mock<IOrganizationRepository>();
        organizationRepository.Setup(r => r.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var scopeAccessor = new Mock<IOrganizationScopeAccessor>();
        scopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.OrganizationSetting, PermissionActions.Update, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizationScope { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() });
        var currentUserAccessor = new Mock<ICurrentUserAccessor>();
        currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(TestEntities.New<User>(new { FullName = "Owner" }));
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(
                UniqueIndexNames.OrganizationPaymentGatewayCredentialHistoryGatewayIdVersion, new Exception("duplicate key")));
        var service = new OrganizationPaymentGatewayService(
            Mock.Of<IOrganizationPaymentGatewayRepository>(),
            organizationRepository.Object,
            Mock.Of<IPaymentQueries>(),
            Mock.Of<ISecretProtector>(p => p.Protect(It.IsAny<string>()) == "encrypted"),
            unitOfWork.Object,
            currentUserAccessor.Object,
            scopeAccessor.Object,
            NullLogger<OrganizationPaymentGatewayService>.Instance);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() => service.UpsertAsync(
            Guid.NewGuid(),
            PaymentGateway.VnPay,
            new UpsertOrganizationPaymentGatewayRequest { MerchantCode = "MERCHANT", Secret = "secret", IsActive = true }));

        Assert.Equal(OrganizationPaymentGatewayService.ConcurrentChangeMessage, ex.Message);
    }
}
