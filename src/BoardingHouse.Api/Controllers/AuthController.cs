using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using BoardingHouse.Api.Common;
using BoardingHouse.Api.Common.RateLimiting;
using BoardingHouse.Api.DTOs.Users;
using BoardingHouse.Api.Extensions;
using BoardingHouse.Application.DTOs.Auth;
using BoardingHouse.Application.DTOs.Users;
using BoardingHouse.Application.Services.Storage;
using BoardingHouse.Application.Common.CurrentUser;
using BoardingHouse.Application.Services;

namespace BoardingHouse.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(
    IAuthService authService,
    IUserService userService,
    IEmailVerificationService emailVerificationService,
    IPasswordResetService passwordResetService,
    ICurrentUserAccessor currentUserAccessor) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<UserResponse>>> Register(RegisterRequest request, CancellationToken cancellationToken)
    {
        var response = await authService.RegisterAsync(request, GetIpAddress(), cancellationToken);
        return Ok(new ApiResponse<UserResponse> { Data = response });
    }

    // POST, not GET: mail scanners open every GET link they find and would use the token up before the user clicks
    [HttpPost("verify-email")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request, CancellationToken cancellationToken)
    {
        await emailVerificationService.VerifyAsync(request, cancellationToken);
        return NoContent();
    }

    [HttpPost("verify-email/resend")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> ResendVerificationEmail(
        ResendVerificationEmailRequest request, CancellationToken cancellationToken)
    {
        await emailVerificationService.ResendAsync(request, GetIpAddress(), cancellationToken);
        return NoContent();
    }

    [HttpPost("password/forgot")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordResetService.RequestAsync(request, GetIpAddress(), cancellationToken);
        return NoContent();
    }

    // POST from the frontend page, not GET on the link: mail scanners open every link they find
    [HttpPost("password/reset")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken cancellationToken)
    {
        await passwordResetService.ResetAsync(request, cancellationToken);
        return NoContent();
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicies.Auth)]
    public async Task<ActionResult<ApiResponse<UserResponse>>> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var (user, tokens) = await authService.LoginAsync(request, GetIpAddress(), GetUserAgent(), cancellationToken);

        Response.AppendAuthTokenCookies(tokens);

        return Ok(new ApiResponse<UserResponse> { Data = user });
    }

    [HttpPost("refresh-token")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!Request.TryGetRefreshTokenCookie(out var refreshToken))
        {
            return Unauthorized();
        }

        Response.OnStarting(() =>
        {
            if (Response.StatusCode == StatusCodes.Status401Unauthorized)
            {
                Response.DeleteAccessTokenCookie();
                Response.DeleteRefreshTokenCookie();
            }

            return Task.CompletedTask;
        });

        var tokens = await authService.RefreshTokenAsync(refreshToken, GetIpAddress(), GetUserAgent(), cancellationToken);

        Response.AppendAuthTokenCookies(tokens);

        return NoContent();
    }

    [DisableRateLimiting]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (Request.TryGetRefreshTokenCookie(out var refreshToken))
        {
            await authService.LogoutAsync(refreshToken, cancellationToken);
        }

        Response.DeleteAccessTokenCookie();
        Response.DeleteRefreshTokenCookie();

        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<UserResponse>>> Me(CancellationToken cancellationToken)
    {
        var response = await authService.GetCurrentUserAsync(currentUserAccessor.RequiredUser.Id, cancellationToken);
        return Ok(new ApiResponse<UserResponse> { Data = response });
    }

    [HttpPatch("me")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<UserResponse>>> UpdateMe(UpdateMyProfileRequest request, CancellationToken cancellationToken)
    {
        var response = await userService.UpdateProfileAsync(currentUserAccessor.RequiredUser.Id, request, cancellationToken);
        return Ok(new ApiResponse<UserResponse> { Data = response });
    }

    [HttpPut("me/password")]
    [Authorize]
    public async Task<IActionResult> ChangeMyPassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var tokens = await authService.ChangePasswordAsync(
            currentUserAccessor.RequiredUser.Id, request, GetIpAddress(), GetUserAgent(), cancellationToken);

        Response.AppendAuthTokenCookies(tokens);

        return NoContent();
    }

    [HttpPut("me/avatar")]
    [Authorize]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(MediaLimits.MaxRequestBodyBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = MediaLimits.MaxRequestBodyBytes)]
    public async Task<ActionResult<ApiResponse<UserResponse>>> UpdateMyAvatar(
        [FromForm] UpdateUserAvatarRequest request, CancellationToken cancellationToken)
    {
        var user = await userService.UpdateAvatarAsync(currentUserAccessor.RequiredUser.Id, request.File!.ToFileUpload(), cancellationToken);
        return Ok(new ApiResponse<UserResponse> { Data = user });
    }

    [HttpDelete("me/avatar")]
    [Authorize]
    public async Task<IActionResult> DeleteMyAvatar(CancellationToken cancellationToken)
    {
        await userService.DeleteAvatarAsync(currentUserAccessor.RequiredUser.Id, cancellationToken);
        return NoContent();
    }

    private string? GetIpAddress()
    {
        var ip = HttpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return null;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.ToString();
    }
    private string? GetUserAgent() => Request.Headers.UserAgent.ToString();
}
