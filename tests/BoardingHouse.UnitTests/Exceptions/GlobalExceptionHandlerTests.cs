using System.Text.Json;
using BoardingHouse.Api.Exceptions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using BoardingHouse.Application.Exceptions;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.UnitTests.Exceptions;

public class GlobalExceptionHandlerTests
{
    private static (DefaultHttpContext context, MemoryStream body) CreateHttpContext()
    {
        var context = new DefaultHttpContext();
        var body = new MemoryStream();
        context.Response.Body = body;
        return (context, body);
    }

    private static JsonElement ReadBodyAsJson(MemoryStream body)
    {
        body.Seek(0, SeekOrigin.Begin);
        using var document = JsonDocument.Parse(body);
        return document.RootElement.Clone();
    }

    private static GlobalExceptionHandler CreateHandler(string environmentName)
    {
        var env = new FakeHostEnvironment(environmentName);
        return new GlobalExceptionHandler(env, NullLogger<GlobalExceptionHandler>.Instance);
    }

    [Fact]
    public async Task TryHandleAsync_AppNotFoundException_Returns404WithMessageAndCorrelationId()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();
        context.Items["CorrelationId"] = "test-correlation-id";

        var handled = await handler.TryHandleAsync(context, new AppNotFoundException("User not found"), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);

        var json = ReadBodyAsJson(body);
        Assert.Equal("User not found", json.GetProperty("title").GetString());
        Assert.Equal("test-correlation-id", json.GetProperty("correlationId").GetString());
    }

    [Theory]
    [InlineData(DomainErrorKind.Validation, StatusCodes.Status400BadRequest)]
    [InlineData(DomainErrorKind.Conflict, StatusCodes.Status409Conflict)]
    [InlineData(DomainErrorKind.NotFound, StatusCodes.Status404NotFound)]
    public async Task TryHandleAsync_DomainException_MapsKindToStatusCode(DomainErrorKind kind, int expectedStatusCode)
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new DomainException("Rule broken", kind), CancellationToken.None);

        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
        Assert.Equal("Rule broken", ReadBodyAsJson(body).GetProperty("title").GetString());
    }

    public static TheoryData<AppException, int> AppExceptionStatusCodes => new()
    {
        { new AppNotFoundException("x"), StatusCodes.Status404NotFound },
        { new AppConflictException("x"), StatusCodes.Status409Conflict },
        { new AppValidationException("x"), StatusCodes.Status400BadRequest },
        { new AppUnauthorizedException("x"), StatusCodes.Status401Unauthorized },
        { new AppForbiddenException("x"), StatusCodes.Status403Forbidden },
        { new AppInternalException("x"), StatusCodes.Status500InternalServerError },
        { new AppTooManyRequestsException("x"), StatusCodes.Status429TooManyRequests },
        { new AppBadGatewayException("x"), StatusCodes.Status502BadGateway }
    };

    [Theory]
    [MemberData(nameof(AppExceptionStatusCodes))]
    public async Task TryHandleAsync_AppException_MapsErrorKindToStatusCode(AppException exception, int expectedStatusCode)
    {
        var handler = CreateHandler(Environments.Production);
        var (context, _) = CreateHttpContext();

        await handler.TryHandleAsync(context, exception, CancellationToken.None);

        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
    }

    [Fact]
    public async Task TryHandleAsync_UniqueConstraintViolationException_Returns409WithGenericTitle()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        var handled = await handler.TryHandleAsync(
            context, new UniqueConstraintViolationException("ix_users_email", new Exception()), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        Assert.Equal("A record with the same value already exists", ReadBodyAsJson(body).GetProperty("title").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_AppConflictException_Returns409WithMessage()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        var handled = await handler.TryHandleAsync(context, new AppConflictException("Email already exists"), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);

        var json = ReadBodyAsJson(body);
        Assert.Equal("Email already exists", json.GetProperty("title").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_AppValidationExceptionWithErrors_IncludesErrors()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();
        var errors = new Dictionary<string, string[]> { ["items[1].CurrentValue"] = ["CurrentValue is too low"] };

        await handler.TryHandleAsync(context, new AppValidationException("Invalid readings", errors), CancellationToken.None);

        Assert.Equal(StatusCodes.Status400BadRequest, context.Response.StatusCode);
        var json = ReadBodyAsJson(body);
        Assert.Equal("Invalid readings", json.GetProperty("title").GetString());
        Assert.Equal(
            "CurrentValue is too low",
            json.GetProperty("errors").GetProperty("items[1].CurrentValue")[0].GetString());
    }

    [Fact]
    public async Task TryHandleAsync_AppValidationExceptionWithoutErrors_HasNoErrorsField()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new AppValidationException("Invalid"), CancellationToken.None);

        Assert.False(ReadBodyAsJson(body).TryGetProperty("errors", out _));
    }

    [Fact]
    public async Task TryHandleAsync_UnknownException_Returns500WithGenericMessage()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        var handled = await handler.TryHandleAsync(context, new InvalidOperationException("secret detail"), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);

        var json = ReadBodyAsJson(body);
        var title = json.GetProperty("title").GetString();
        Assert.NotEqual("secret detail", title);
        Assert.DoesNotContain("secret detail", title);
    }

    [Fact]
    public async Task TryHandleAsync_UnknownException_InDevelopment_IncludesExceptionField()
    {
        var handler = CreateHandler(Environments.Development);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new InvalidOperationException("secret detail"), CancellationToken.None);

        var json = ReadBodyAsJson(body);
        Assert.True(json.TryGetProperty("exception", out var exceptionField));
        Assert.Contains("secret detail", exceptionField.GetString());
    }

    [Fact]
    public async Task TryHandleAsync_UnknownException_InProduction_DoesNotIncludeExceptionField()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new InvalidOperationException("secret detail"), CancellationToken.None);

        var json = ReadBodyAsJson(body);
        Assert.False(json.TryGetProperty("exception", out _));
    }

    [Fact]
    public async Task TryHandleAsync_AppExceptionWithErrorCode_AddsIt()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(
            context, new AppForbiddenException("Email is not verified") { ErrorCode = ErrorCodes.EmailNotVerified },
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.Equal("email_not_verified", ReadBodyAsJson(body).GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_AppExceptionWithoutErrorCode_OmitsIt()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new AppConflictException("Taken"), CancellationToken.None);

        Assert.False(ReadBodyAsJson(body).TryGetProperty("errorCode", out _));
    }

    [Fact]
    public async Task TryHandleAsync_TooManyRequestsWithRetryAfter_SetsTheHeaderInWholeSeconds()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(
            context, new AppTooManyRequestsException("Slow down", TimeSpan.FromSeconds(41.2)), CancellationToken.None);

        Assert.Equal(StatusCodes.Status429TooManyRequests, context.Response.StatusCode);
        Assert.Equal("42", context.Response.Headers.RetryAfter.ToString());
        var json = ReadBodyAsJson(body);
        Assert.Equal(42, json.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Equal("rate_limited", json.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task TryHandleAsync_TooManyRequestsWithoutRetryAfter_SendsNoHeader()
    {
        var handler = CreateHandler(Environments.Production);
        var (context, body) = CreateHttpContext();

        await handler.TryHandleAsync(context, new AppTooManyRequestsException("Slow down"), CancellationToken.None);

        Assert.False(context.Response.Headers.ContainsKey("Retry-After"));
        Assert.False(ReadBodyAsJson(body).TryGetProperty("retryAfterSeconds", out _));
    }

    private class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "BoardingHouse.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
