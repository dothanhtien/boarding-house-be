using System.Reflection;
using BoardingHouse.Api.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BoardingHouse.UnitTests.Authorization;

/// <summary>
/// A new endpoint must declare its permission. One that needs none is added here on purpose, so the exception shows up
/// in the review.
/// </summary>
public class EndpointPermissionTests
{
    // Only read or change what belongs to the caller
    private static readonly string[] SelfServiceControllers = ["Auth", "MyNotifications", "TenantPortal", "TenantProfile"];

    private static readonly List<(string Controller, string Name, MethodInfo Method)> Actions =
        typeof(RequirePermissionAttribute).Assembly.GetTypes()
            .Where(t => t.IsSubclassOf(typeof(ControllerBase)) && !t.IsAbstract)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => !m.IsDefined(typeof(NonActionAttribute)))
            .Select(m => (Controller: m.DeclaringType!.Name[..^"Controller".Length], m.Name, Method: m))
            .ToList();

    private static List<object> AttributesOf(MethodInfo action) =>
        [.. action.GetCustomAttributes(true), .. action.DeclaringType!.GetCustomAttributes(true)];

    private static bool IsAnonymous(MethodInfo action)
    {
        var attributes = AttributesOf(action);
        return attributes.OfType<IAllowAnonymous>().Any() || !attributes.OfType<IAuthorizeData>().Any();
    }

    private static bool HasPermission(MethodInfo action) =>
        AttributesOf(action).Any(a => a is RequirePermissionAttribute or RequireOrganizationScopedPermissionAttribute);

    [Fact]
    public void AnonymousEndpoints_AreOnlyTheKnownOnes()
    {
        string[] expected =
        [
            "Auth.ForgotPassword",
            "Auth.Login",
            "Auth.Logout",
            "Auth.Refresh",
            "Auth.Register",
            "Auth.ResendVerificationEmail",
            "Auth.ResetPassword",
            "Auth.VerifyEmail",
            "PaymentGatewayCallbacks.Ipn"
        ];

        var anonymous = Actions.Where(a => IsAnonymous(a.Method)).Select(a => $"{a.Controller}.{a.Name}");

        Assert.Equal(expected, anonymous.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SignedInEndpointsWithoutAPermission_AreOnlyTheKnownOnes()
    {
        var withoutPermission = Actions
            .Where(a => !IsAnonymous(a.Method) && !HasPermission(a.Method) && !SelfServiceControllers.Contains(a.Controller))
            .Select(a => $"{a.Controller}.{a.Name}");

        Assert.Equal(["VietQr.GetBanks"], withoutPermission);
    }
}
