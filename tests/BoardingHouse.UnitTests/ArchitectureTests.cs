using System.Reflection;
using BoardingHouse.Application.Persistence;
using BoardingHouse.Application.Repositories;
using BoardingHouse.Domain.Common;
using BoardingHouse.Infrastructure.Persistence;

namespace BoardingHouse.UnitTests;

/// <summary>
/// Guards the Clean Architecture layering: dependencies point inward (Api → Application, Infrastructure;
/// Infrastructure → Application; Application → Domain; Domain → nothing). Checks the compiled assembly references,
/// so a stray <c>using</c> of a forbidden namespace fails here even when the package arrives transitively.
/// </summary>
public class ArchitectureTests
{
    private static readonly Assembly Domain = typeof(Entity).Assembly;
    private static readonly Assembly Application = typeof(UniqueIndexNames).Assembly;
    private static readonly Assembly Infrastructure = typeof(UnitOfWork).Assembly;

    private static IEnumerable<string> ReferencedAssemblyNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(a => a.Name!);

    private static bool IsFrameworkAssembly(string name) =>
        name is "netstandard" or "mscorlib" || name == "System" || name.StartsWith("System.", StringComparison.Ordinal);

    [Fact]
    public void Domain_ReferencesOnlyTheBaseClassLibrary()
    {
        var offending = ReferencedAssemblyNames(Domain).Where(name => !IsFrameworkAssembly(name));

        Assert.Empty(offending);
    }

    [Theory]
    [InlineData("BoardingHouse.Api")]
    [InlineData("BoardingHouse.Infrastructure")]
    [InlineData("Microsoft.AspNetCore")]
    [InlineData("Microsoft.EntityFrameworkCore")]
    [InlineData("Npgsql")]
    [InlineData("StackExchange.Redis")]
    [InlineData("CloudinaryDotNet")]
    public void Application_DoesNotReferenceOuterLayersOrInfrastructurePackages(string forbiddenPrefix)
    {
        var offending = ReferencedAssemblyNames(Application)
            .Where(name => name == forbiddenPrefix || name.StartsWith(forbiddenPrefix + ".", StringComparison.Ordinal));

        Assert.Empty(offending);
    }

    [Fact]
    public void Application_ReferencesDomain()
    {
        Assert.Contains(Domain.GetName().Name, ReferencedAssemblyNames(Application));
    }

    private static bool IsHostAgnosticAspNetCoreLibrary(string name) =>
        name.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal);

    [Theory]
    [InlineData("BoardingHouse.Api")]
    [InlineData("Microsoft.AspNetCore")]
    public void Infrastructure_DoesNotReferenceTheApi(string forbiddenPrefix)
    {
        var offending = ReferencedAssemblyNames(Infrastructure)
            .Where(name => name == forbiddenPrefix || name.StartsWith(forbiddenPrefix + ".", StringComparison.Ordinal))
            .Where(name => !IsHostAgnosticAspNetCoreLibrary(name));

        Assert.Empty(offending);
    }

    // A child entity is read through its aggregate root's repository: a repository of its own is how child writes
    // start to bypass the root. A repository without IRepository<T> (aggregates on Entity, not BaseEntity) is
    // matched by name: I{Aggregate}Repository.
    [Fact]
    public void EveryRepository_BelongsToAnAggregateRoot()
    {
        var aggregateRootNames = Domain.GetTypes()
            .Where(t => t.IsClass && typeof(IAggregateRoot).IsAssignableFrom(t))
            .Select(t => t.Name)
            .ToHashSet();

        var offending = Application.GetTypes()
            .Where(t => t.IsInterface
                && t.Namespace == typeof(IRepository<>).Namespace
                && t.Name.EndsWith("Repository", StringComparison.Ordinal))
            .Where(t => !t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRepository<>)))
            .Where(t => !aggregateRootNames.Contains(t.Name[1..^"Repository".Length]))
            .Select(t => t.Name);

        Assert.Empty(offending);
    }
}
