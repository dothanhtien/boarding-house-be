using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.Common.CurrentOrganization;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.DTOs.TenantProfiles;
using BoardingHouse.Application.DTOs.Tenants;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.EmailVerification;
using BoardingHouse.Application.Services.Security;
using BoardingHouse.Application.Services.Throttling;
using BoardingHouse.Domain.Identity;

namespace BoardingHouse.UnitTests.Services;

// Only the race a request cannot reproduce on demand; the rest is in TenantsControllerIntegrationTests
public class TenantServiceTests
{
    [Theory]
    [InlineData(UniqueIndexNames.UserEmail)]
    [InlineData(UniqueIndexNames.UserPhone)]
    public async Task CreateAsync_EmailOrPhoneTakenAfterTheCheck_ThrowsConflictWithoutQueuingAnEmail(string constraintName)
    {
        var organizationRepository = new Mock<IOrganizationRepository>();
        organizationRepository.Setup(r => r.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var scopeAccessor = new Mock<IOrganizationScopeAccessor>();
        scopeAccessor
            .Setup(a => a.GetScopeAsync(PermissionResources.Tenant, PermissionActions.Create, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new OrganizationScope { IsUnrestricted = true, OrganizationIds = new HashSet<Guid>() });
        var unitOfWork = new Mock<IUnitOfWork>();
        unitOfWork
            .Setup(u => u.ExecuteInTransactionAsync(
                It.IsAny<Func<CancellationToken, Task<(User, TenantProfileResponse?, VerificationEmail?)>>>(),
                It.IsAny<CancellationToken>()))
            .ThrowsAsync(new UniqueConstraintViolationException(constraintName, new Exception("duplicate key")));
        var emailVerificationService = new Mock<IEmailVerificationService>();
        var service = new TenantService(
            Mock.Of<IUserRepository>(),
            Mock.Of<ITenantProfileRepository>(),
            Mock.Of<ILeaseRepository>(),
            organizationRepository.Object,
            Mock.Of<ITenantProfileService>(),
            Mock.Of<ITenantQueries>(),
            unitOfWork.Object,
            scopeAccessor.Object,
            Mock.Of<ICurrentUserAccessor>(),
            Mock.Of<ICurrentOrganizationAccessor>(),
            Mock.Of<IAttemptLimiter>(),
            Mock.Of<IPasswordHasher>(),
            emailVerificationService.Object,
            NullLogger<TenantService>.Instance);

        var ex = await Assert.ThrowsAsync<AppConflictException>(() => service.CreateAsync(new CreateTenantRequest
        {
            OrganizationId = Guid.NewGuid(),
            FullName = "Tenant",
            Email = "tenant@test.com",
            Phone = "0900000001",
            Password = "password",
            PasswordConfirmation = "password"
        }));

        Assert.Contains("already exists", ex.Message);
        emailVerificationService.Verify(s => s.Queue(It.IsAny<VerificationEmail>()), Times.Never);
    }
}
