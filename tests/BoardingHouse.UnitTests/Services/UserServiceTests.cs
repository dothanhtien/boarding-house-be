using BoardingHouse.Infrastructure.Services.Security;
using BoardingHouse.UnitTests.Common;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using BoardingHouse.Api.Common;
using BoardingHouse.Domain.Common;
using BoardingHouse.Domain.Identity;
using BoardingHouse.Domain.Media;
using BoardingHouse.Application.Common;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Queries;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Application.Services;
using BoardingHouse.Application.Services.Caching;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Common.Listing;
using BoardingHouse.Application.Common.CurrentUser;

namespace BoardingHouse.UnitTests.Services;

public class UserServiceTests
{
    private readonly Mock<IUserRepository> _userRepository = new();
    private readonly Mock<ITenantProfileRepository> _tenantProfileRepository = new();
    private readonly Mock<IRoleRepository> _roleRepository = new();
    private readonly Mock<IPermissionService> _permissionService = new();
    private readonly Mock<IUserQueries> _userQueries = new();
    private readonly Mock<IUserCache> _userCache = new();
    private readonly Mock<ICurrentUserAccessor> _currentUserAccessor = new();
    private readonly Mock<IUnitOfWork> _unitOfWork = new();
    private readonly Mock<IMediaAttachmentService> _mediaAttachmentService = new();
    private readonly Mock<IStorageProvider> _storageProvider = new();
    private readonly UserService _userService;

    public UserServiceTests()
    {
        MapsterTestSupport.EnsureUserMappingRegistered();

        _userQueries
            .Setup(q => q.GetTenantOrganizationsAsync(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        _storageProvider
            .Setup(p => p.GetUrl(It.IsAny<string>(), It.IsAny<string>()))
            .Returns((string key, string _) => $"https://storage.test/{key}");

        _userService = new UserService(
            _userRepository.Object,
            _tenantProfileRepository.Object,
            _roleRepository.Object,
            _permissionService.Object,
            _userQueries.Object,
            _unitOfWork.Object,
            _userCache.Object,
            _mediaAttachmentService.Object,
            _storageProvider.Object,
            _currentUserAccessor.Object,
            new BcryptPasswordHasher(workFactor: 4),
            NullLogger<UserService>.Instance);
    }

    private static User NewUser(string email = "user@test.com") => TestEntities.New<User>(new
    {
        Email = email,
        PasswordHash = "hashed-password",
        FullName = "Test User",
        CreatedBy = SentinelActors.System
    });

    private static MediaAsset NewAvatarAsset(string storageKey) => TestEntities.New<MediaAsset>(new
    {
        FileName = "avatar.png",
        StorageProvider = StorageProvider.Cloudinary,
        StorageKey = storageKey,
        FileUrl = $"https://cdn.test/{storageKey}",
        MimeType = "image/png",
        EntityType = MediaAssetEntityType.UserAvatar,
        CreatedBy = SentinelActors.System
    });

    [Fact]
    public async Task GetAllAsync_ReturnsReadModelResult()
    {
        var query = new UserListQuery { Search = "a" };
        var expected = new PagedResult<UserResponse> { Items = [], Page = 1, PageSize = 20, TotalItems = 0 };
        _userQueries.Setup(q => q.SearchAsync(query, It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(expected);

        var result = await _userService.GetAllAsync(query);

        Assert.Same(expected, result);
    }

    [Fact]
    public async Task GetByIdAsync_ExistingId_ReturnsUserResponse()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));

        var result = await _userService.GetByIdAsync(user.Id);

        Assert.Equal(user.Id, result.Id);
        Assert.Equal(user.Email, result.Email);
    }

    [Fact]
    public async Task GetByIdAsync_UnknownId_ThrowsAppNotFoundException()
    {
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((EntityWithMedia<User>?)null);

        await Assert.ThrowsAsync<AppNotFoundException>(() => _userService.GetByIdAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task CreateAsync_EmailOrPhoneAlreadyInUse_ThrowsAppConflictException()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync("taken@test.com", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var request = new CreateUserRequest
        {
            Email = "taken@test.com",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        await Assert.ThrowsAsync<AppConflictException>(() => _userService.CreateAsync(request));
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_NewEmail_NormalizesEmail_HashesPassword_AndPersists()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync("new@test.com", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var request = new CreateUserRequest
        {
            Email = "  New@Test.com  ",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        var response = await _userService.CreateAsync(request);

        Assert.Equal("new@test.com", response.Email);
        _userRepository.Verify(r => r.AddAsync(
            It.Is<User>(u => u.Email == "new@test.com" && u.PasswordHash != "password" && u.PasswordHash != string.Empty),
            It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_WithPlatformRole_CallerCanAssign_PersistsUserRole()
    {
        var caller = NewUser("admin@test.com");
        var role = NewRole(RoleScope.Platform);
        _currentUserAccessor.SetupGet(a => a.User).Returns(caller);
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(caller);
        _permissionService
            .Setup(p => p.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _roleRepository.Setup(r => r.GetByIdAsync(role.Id, It.IsAny<CancellationToken>())).ReturnsAsync(role);

        var response = await _userService.CreateAsync(NewCreateRequest() with { PlatformRoleId = role.Id });

        Assert.Equal(role.Slug, response.PlatformRole?.Slug);
        _userRepository.Verify(r => r.AddAsync(
            It.Is<User>(u => u.UserRoles.Count == 1 && u.UserRoles.Single().RoleId == role.Id && u.UserRoles.Single().UserId == u.Id),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_WithPlatformRole_CallerCannotAssign_ThrowsAppForbiddenException()
    {
        var caller = NewUser("staff@test.com");
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(caller);
        _permissionService
            .Setup(p => p.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        await Assert.ThrowsAsync<AppForbiddenException>(
            () => _userService.CreateAsync(NewCreateRequest() with { PlatformRoleId = Guid.NewGuid() }));
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_WithUnknownPlatformRole_ThrowsAppNotFoundException()
    {
        var caller = NewUser("admin@test.com");
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(caller);
        _permissionService
            .Setup(p => p.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        await Assert.ThrowsAsync<AppNotFoundException>(
            () => _userService.CreateAsync(NewCreateRequest() with { PlatformRoleId = Guid.NewGuid() }));
    }

    [Fact]
    public async Task CreateAsync_WithOrganizationScopedRole_ThrowsDomainException()
    {
        var caller = NewUser("admin@test.com");
        var role = NewRole(RoleScope.Organization);
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(caller);
        _permissionService
            .Setup(p => p.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _roleRepository.Setup(r => r.GetByIdAsync(role.Id, It.IsAny<CancellationToken>())).ReturnsAsync(role);

        await Assert.ThrowsAsync<DomainException>(
            () => _userService.CreateAsync(NewCreateRequest() with { PlatformRoleId = role.Id }));
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CreateAsync_WithInactivePlatformRole_ThrowsDomainException()
    {
        var caller = NewUser("admin@test.com");
        var role = NewRole(RoleScope.Platform);
        TestEntities.Set(role, new { IsActive = false });
        _currentUserAccessor.SetupGet(a => a.RequiredUser).Returns(caller);
        _permissionService
            .Setup(p => p.HasPermissionAsync(caller.Id, PermissionResources.Role, PermissionActions.Assign, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _roleRepository.Setup(r => r.GetByIdAsync(role.Id, It.IsAny<CancellationToken>())).ReturnsAsync(role);

        var ex = await Assert.ThrowsAsync<DomainException>(
            () => _userService.CreateAsync(NewCreateRequest() with { PlatformRoleId = role.Id }));
        Assert.Equal("Role is inactive", ex.Message);
        _userRepository.Verify(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static CreateUserRequest NewCreateRequest() => new()
    {
        Email = "new@test.com",
        FullName = "Test User",
        Password = "password",
        PasswordConfirmation = "password"
    };

    private static Role NewRole(RoleScope scope) => TestEntities.New<Role>(new
    {
        Name = "Platform Staff",
        Slug = scope == RoleScope.Platform ? RoleSlugs.PlatformStaff : RoleSlugs.OrganizationStaff,
        Scope = scope,
        CreatedBy = SentinelActors.System
    });

    [Fact]
    public async Task CreateAsync_PhoneWithoutEmail_PersistsUserWithoutEmail()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync(null, "0900000000", It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var request = new CreateUserRequest
        {
            Phone = "0900000000",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        var response = await _userService.CreateAsync(request);

        Assert.Null(response.Email);
        Assert.Equal("0900000000", response.Phone);
        _userRepository.Verify(r => r.AddAsync(
            It.Is<User>(u => u.Email == null && u.Phone == "0900000000"),
            It.IsAny<CancellationToken>()), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAsync_NoCurrentUser_SetsCreatedByToSystemActor()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        User? added = null;
        _userRepository
            .Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Returns<User, CancellationToken>((u, _) =>
            {
                added = u;
                return Task.CompletedTask;
            });

        var request = new CreateUserRequest
        {
            Email = "new@test.com",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        await _userService.CreateAsync(request);

        Assert.NotNull(added);
        Assert.Equal(SentinelActors.System, added!.CreatedBy);
    }

    [Fact]
    public async Task CreateAsync_WithCurrentUser_SetsCreatedByToCurrentUserId()
    {
        var currentUser = NewUser("actor@test.com");
        _currentUserAccessor.Setup(a => a.User).Returns(currentUser);
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        User? added = null;
        _userRepository
            .Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Returns<User, CancellationToken>((u, _) =>
            {
                added = u;
                return Task.CompletedTask;
            });

        var request = new CreateUserRequest
        {
            Email = "new@test.com",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        await _userService.CreateAsync(request);

        Assert.NotNull(added);
        Assert.Equal(currentUser.Id, added!.CreatedBy);
    }

    [Fact]
    public async Task CreateAsync_ConcurrentUniqueViolation_ThrowsAppConflictException()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _userRepository
            .Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        SetupSaveChangesThrows(new UniqueConstraintViolationException(UniqueIndexNames.UserEmail, new Exception("duplicate key")));

        var request = new CreateUserRequest
        {
            Email = "new@test.com",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        await Assert.ThrowsAsync<AppConflictException>(() => _userService.CreateAsync(request));
    }

    [Fact]
    public async Task CreateAsync_NonUniqueViolationPersistenceException_PropagatesException()
    {
        _userRepository
            .Setup(r => r.ExistsByEmailOrPhoneAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        _userRepository
            .Setup(r => r.AddAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        SetupSaveChangesThrows(new PersistenceException("Saving changes to the database failed", new Exception("connection failure")));

        var request = new CreateUserRequest
        {
            Email = "new@test.com",
            FullName = "Test User",
            Password = "password",
            PasswordConfirmation = "password"
        };

        await Assert.ThrowsAsync<PersistenceException>(() => _userService.CreateAsync(request));
    }

    [Fact]
    public async Task UpdateAsync_UnknownId_ThrowsAppNotFoundException()
    {
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((EntityWithMedia<User>?)null);

        var request = new UpdateUserRequest { FullName = "New Name", IsActive = true };

        await Assert.ThrowsAsync<AppNotFoundException>(() => _userService.UpdateAsync(Guid.NewGuid(), request));
    }

    [Fact]
    public async Task UpdateAsync_ExistingUser_UpdatesFields_SavesChanges_AndInvalidatesCache()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        _userRepository.Setup(r => r.ExistsByEmailExcludingUserAsync("new@test.com", user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var request = new UpdateUserRequest { Email = "new@test.com", Phone = "0900000000", FullName = "New Name", IsActive = false };

        var response = await _userService.UpdateAsync(user.Id, request);

        Assert.Equal("new@test.com", response.Email);
        Assert.Equal("New Name", response.FullName);
        Assert.Equal("0900000000", user.Phone);
        Assert.False(user.IsActive);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _userCache.Verify(c => c.InvalidateAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task UpdateAsync_ConcurrentUniqueViolation_ThrowsAppConflictException()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        _userRepository.Setup(r => r.ExistsByEmailExcludingUserAsync("new@test.com", user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        SetupSaveChangesThrows(new UniqueConstraintViolationException(UniqueIndexNames.UserEmail, new Exception("duplicate key")));

        var request = new UpdateUserRequest { Email = "new@test.com" };

        await Assert.ThrowsAsync<AppConflictException>(() => _userService.UpdateAsync(user.Id, request));
        _userCache.Verify(c => c.InvalidateAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_OnlyIsActiveProvided_KeepsEmailAndFullNameUnchanged()
    {
        var user = NewUser();
        var originalEmail = user.Email;
        var originalFullName = user.FullName;
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));

        var request = new UpdateUserRequest { IsActive = false };

        var response = await _userService.UpdateAsync(user.Id, request);

        Assert.Equal(originalEmail, response.Email);
        Assert.Equal(originalFullName, response.FullName);
        Assert.False(response.IsActive);
        _userRepository.Verify(r => r.ExistsByEmailExcludingUserAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_PhoneNotProvided_KeepsExistingPhone()
    {
        var user = NewUser();
        user.ChangePhone(PhoneNumber.Create("0900000000"));
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));

        var request = new UpdateUserRequest { FullName = "New Name" };

        var response = await _userService.UpdateAsync(user.Id, request);

        Assert.Equal("0900000000", user.Phone);
        Assert.Equal("New Name", response.FullName);
    }

    [Fact]
    public async Task UpdateAsync_SameEmailAsCurrent_DoesNotCheckDuplicate()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));

        var request = new UpdateUserRequest { Email = user.Email, FullName = "New Name" };

        await _userService.UpdateAsync(user.Id, request);

        _userRepository.Verify(r => r.ExistsByEmailExcludingUserAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_EmailAlreadyUsedByAnotherUser_ThrowsAppConflictException()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        _userRepository.Setup(r => r.ExistsByEmailExcludingUserAsync("taken@test.com", user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var request = new UpdateUserRequest { Email = "taken@test.com" };

        await Assert.ThrowsAsync<AppConflictException>(() => _userService.UpdateAsync(user.Id, request));
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_SamePhoneAsCurrent_DoesNotCheckDuplicate()
    {
        var user = NewUser();
        user.ChangePhone(PhoneNumber.Create("0900000000"));
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));

        var request = new UpdateUserRequest { Phone = "0900000000", FullName = "New Name" };

        await _userService.UpdateAsync(user.Id, request);

        _userRepository.Verify(r => r.ExistsByPhoneExcludingUserAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAsync_PhoneAlreadyUsedByAnotherUser_ThrowsAppConflictException()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        _userRepository.Setup(r => r.ExistsByPhoneExcludingUserAsync("0911111111", user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var request = new UpdateUserRequest { Phone = "0911111111" };

        await Assert.ThrowsAsync<AppConflictException>(() => _userService.UpdateAsync(user.Id, request));
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAsync_UnknownId_ThrowsAppNotFoundException()
    {
        _userRepository.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);

        await Assert.ThrowsAsync<AppNotFoundException>(() => _userService.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task DeleteAsync_ExistingUser_SoftDeletes_SavesChanges_AndInvalidatesCache()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        await _userService.DeleteAsync(user.Id);

        _userRepository.Verify(r => r.SoftDelete(user), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _userCache.Verify(c => c.InvalidateAsync(user.Id, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_UserWithTenantProfile_SoftDeletesProfileInSameSave()
    {
        var user = NewUser();
        var profile = TenantProfile.Create(user.Id, TenantProfileDetails.Empty with { Gender = Gender.Male }, user.Id);
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        _tenantProfileRepository.Setup(r => r.GetByUserIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(profile);

        await _userService.DeleteAsync(user.Id);

        _tenantProfileRepository.Verify(r => r.SoftDelete(profile), Times.Once);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DeleteAsync_UserWithoutTenantProfile_DoesNotSoftDeleteAnyProfile()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        await _userService.DeleteAsync(user.Id);

        _tenantProfileRepository.Verify(r => r.SoftDelete(It.IsAny<TenantProfile>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAsync_ExistingUser_KeepsAvatar()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(user);

        await _userService.DeleteAsync(user.Id);

        _mediaAttachmentService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task GetByIdAsync_UserWithAvatar_ReturnsDerivedAvatarUrl()
    {
        var user = NewUser();
        _userRepository
            .Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EntityWithMedia<User>(user, new MediaLocation("root/users/x/avatar", "image/png")));

        var result = await _userService.GetByIdAsync(user.Id);

        Assert.Equal("https://storage.test/root/users/x/avatar", result.AvatarUrl);
    }

    [Fact]
    public async Task UpdateAsync_KeepsCurrentAvatarUrl_AndDoesNotTouchMedia()
    {
        var user = NewUser();
        _userRepository
            .Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new EntityWithMedia<User>(user, new MediaLocation("root/users/x/current", "image/png")));

        var response = await _userService.UpdateAsync(user.Id, new UpdateUserRequest { FullName = "New Name" });

        Assert.Equal("https://storage.test/root/users/x/current", response.AvatarUrl);
        _mediaAttachmentService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdateAvatarAsync_UnknownUser_ThrowsAppNotFoundException_AndUploadsNothing()
    {
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((EntityWithMedia<User>?)null);

        await Assert.ThrowsAsync<AppNotFoundException>(() =>
            _userService.UpdateAvatarAsync(Guid.NewGuid(), NewAvatarFile()));

        _mediaAttachmentService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UpdateAvatarAsync_StagesReplace_SavesThenCompletes_AndReturnsNewUrl()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        var file = NewAvatarFile();
        var change = new MediaAttachmentChange(NewAvatarAsset("root/users/x/new"), NewAvatarAsset("root/users/x/old"));
        _mediaAttachmentService
            .Setup(s => s.StageReplaceAsync(
                MediaAssetEntityType.UserAvatar, user.Id, It.Is<IFileUpload>(f => f.FileName == file.FileName), $"users/{user.Id}", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(change);

        var response = await _userService.UpdateAvatarAsync(user.Id, file);

        Assert.Equal("https://storage.test/root/users/x/new", response.AvatarUrl);
        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mediaAttachmentService.Verify(s => s.CompleteAsync(change), Times.Once);
        _mediaAttachmentService.Verify(s => s.DiscardAsync(It.IsAny<MediaAttachmentChange>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAvatarAsync_UserIsTenant_ReturnsTenantOrganizations()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        _mediaAttachmentService
            .Setup(s => s.StageReplaceAsync(
                MediaAssetEntityType.UserAvatar, user.Id, It.IsAny<IFileUpload>(), $"users/{user.Id}", null, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MediaAttachmentChange(NewAvatarAsset("root/users/x/new"), null));
        var tenantOrganization = new UserTenantOrganizationResponse { OrganizationId = Guid.NewGuid(), OrganizationName = "Org A", HasActiveLease = true };
        _userQueries
            .Setup(q => q.GetTenantOrganizationsAsync(It.Is<IReadOnlyCollection<Guid>>(ids => ids.Single() == user.Id), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, List<UserTenantOrganizationResponse>> { [user.Id] = [tenantOrganization] });

        var response = await _userService.UpdateAvatarAsync(user.Id, NewAvatarFile());

        Assert.Equal(tenantOrganization, Assert.Single(response.TenantOrganizations));
    }

    [Fact]
    public async Task UpdateAvatarAsync_SaveFails_DiscardsStagedAvatar_AndRethrows()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        var change = new MediaAttachmentChange(NewAvatarAsset("root/users/x/new"), null);
        SetupStageReplaceReturns(change);
        var original = new InvalidOperationException("db down");
        _unitOfWork.Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>())).ThrowsAsync(original);

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _userService.UpdateAvatarAsync(user.Id, NewAvatarFile()));

        Assert.Same(original, thrown);
        _mediaAttachmentService.Verify(s => s.DiscardAsync(change), Times.Once);
        _mediaAttachmentService.Verify(s => s.CompleteAsync(It.IsAny<MediaAttachmentChange>()), Times.Never);
    }

    [Fact]
    public async Task UpdateAvatarAsync_ConcurrentAvatarChange_ThrowsAvatarConflict_AndDiscardsStagedAvatar()
    {
        var user = NewUser();
        _userRepository.Setup(r => r.GetByIdWithRolesAndOrganizationsAsync(user.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new EntityWithMedia<User>(user, null));
        var change = new MediaAttachmentChange(NewAvatarAsset("root/users/x/new"), null);
        SetupStageReplaceReturns(change);
        SetupSaveChangesThrows(new UniqueConstraintViolationException(
            UniqueIndexNames.MediaAssetEntityTypeEntityId, new Exception("duplicate key")));

        var ex = await Assert.ThrowsAsync<AppConflictException>(() =>
            _userService.UpdateAvatarAsync(user.Id, NewAvatarFile()));

        Assert.Contains("Avatar", ex.Message);
        _mediaAttachmentService.Verify(s => s.DiscardAsync(change), Times.Once);
        _mediaAttachmentService.Verify(s => s.CompleteAsync(It.IsAny<MediaAttachmentChange>()), Times.Never);
    }

    [Fact]
    public async Task DeleteAvatarAsync_UnknownUser_ThrowsAppNotFoundException()
    {
        _userRepository.Setup(r => r.ExistsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        await Assert.ThrowsAsync<AppNotFoundException>(() => _userService.DeleteAvatarAsync(Guid.NewGuid()));

        _mediaAttachmentService.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task DeleteAvatarAsync_WithAvatar_StagesRemove_SavesThenCompletes()
    {
        var userId = Guid.NewGuid();
        _userRepository.Setup(r => r.ExistsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var change = new MediaAttachmentChange(null, NewAvatarAsset("root/users/x/old"));
        _mediaAttachmentService
            .Setup(s => s.StageRemoveAsync(MediaAssetEntityType.UserAvatar, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(change);

        await _userService.DeleteAvatarAsync(userId);

        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _mediaAttachmentService.Verify(s => s.CompleteAsync(change), Times.Once);
    }

    [Fact]
    public async Task DeleteAvatarAsync_WithoutAvatar_DoesNotSave()
    {
        var userId = Guid.NewGuid();
        _userRepository.Setup(r => r.ExistsAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _mediaAttachmentService
            .Setup(s => s.StageRemoveAsync(MediaAssetEntityType.UserAvatar, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(MediaAttachmentChange.None);

        await _userService.DeleteAvatarAsync(userId);

        _unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _mediaAttachmentService.Verify(s => s.CompleteAsync(It.IsAny<MediaAttachmentChange>()), Times.Never);
    }

    private void SetupStageReplaceReturns(MediaAttachmentChange change) =>
        _mediaAttachmentService
            .Setup(s => s.StageReplaceAsync(
                It.IsAny<MediaAssetEntityType>(), It.IsAny<Guid>(), It.IsAny<IFileUpload>(), It.IsAny<string>(), It.IsAny<Guid?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(change);

    private static IFileUpload NewAvatarFile() =>
        new FormFile(Stream.Null, 0, 12, "file", "me.png")
        {
            Headers = new HeaderDictionary(),
            ContentType = "image/png"
        }.ToFileUpload();

    // Services only see the Application exceptions; translating EF Core failures is UnitOfWork's job (see the
    // UnitOfWork integration tests).
    private void SetupSaveChangesThrows(PersistenceException exception) =>
        _unitOfWork
            .Setup(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(exception);
}
