using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace BoardingHouse.Api.Common.ModelBinding;

/// <summary>
/// Parses form fields with the invariant culture, like JSON bodies: the built-in
/// <see cref="FormValueProviderFactory"/> uses the server's, where <c>"1.5"</c> may not mean 1.5 (<c>vi-VN</c>).
/// </summary>
public sealed class InvariantCultureFormValueProviderFactory : IValueProviderFactory
{
    public Task CreateValueProviderAsync(ValueProviderFactoryContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return context.ActionContext.HttpContext.Request.HasFormContentType
            ? AddValueProviderAsync(context)
            : Task.CompletedTask;
    }

    private static async Task AddValueProviderAsync(ValueProviderFactoryContext context)
    {
        var request = context.ActionContext.HttpContext.Request;

        // Same error handling as the built-in factory: a malformed or truncated body surfaces as a
        // ValueProviderException, which MVC turns into a 400 rather than an unhandled 500.
        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(context.ActionContext.HttpContext.RequestAborted);
        }
        catch (InvalidDataException exception)
        {
            throw new ValueProviderException(exception.Message, exception);
        }
        catch (IOException exception)
        {
            throw new ValueProviderException(exception.Message, exception);
        }

        context.ValueProviders.Add(new FormValueProvider(BindingSource.Form, form, CultureInfo.InvariantCulture));
    }
}
