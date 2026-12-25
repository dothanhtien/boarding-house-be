using System.ComponentModel;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using BoardingHouse.Application.Common;

namespace BoardingHouse.Api.Common.ModelBinding;

/// <summary>
/// Same PATCH semantics as the JSON converter for form, query and route values: missing = unset, empty = <c>null</c>.
/// The built-in <c>SimpleTypeModelBinder</c> rejects an empty value for a struct instead of clearing the field.
/// </summary>
public sealed class OptionalModelBinder<T> : IModelBinder
{
    public Task BindModelAsync(ModelBindingContext bindingContext)
    {
        var result = bindingContext.ValueProvider.GetValue(bindingContext.ModelName);
        if (result == ValueProviderResult.None)
        {
            return Task.CompletedTask;
        }

        bindingContext.ModelState.SetModelValue(bindingContext.ModelName, result);

        // Culture-invariant, like InvariantCultureFormValueProviderFactory and JSON bodies
        var raw = result.FirstValue ?? string.Empty;
        try
        {
            var value = (Optional<T>)TypeDescriptor.GetConverter(typeof(Optional<T>)).ConvertFromInvariantString(raw)!;
            bindingContext.Result = ModelBindingResult.Success(value);
        }
        catch (Exception exception) when (exception is FormatException or NotSupportedException or ArgumentException)
        {
            bindingContext.ModelState.TryAddModelError(
                bindingContext.ModelName, $"The value '{raw}' is not valid for {bindingContext.ModelMetadata.Name}.");
        }

        return Task.CompletedTask;
    }
}

/// <summary>Inserted at index 0 in <c>AddApiControllers</c> so it wins over the built-in providers.</summary>
public sealed class OptionalModelBinderProvider : IModelBinderProvider
{
    public IModelBinder? GetBinder(ModelBinderProviderContext context)
    {
        var type = context.Metadata.ModelType;
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Optional<>))
        {
            return null;
        }

        var innerType = type.GetGenericArguments()[0];
        if (!OptionalTypeConverter.SupportsString(innerType))
        {
            return null;
        }

        // [FromBody] goes through OptionalJsonConverterFactory; null / ModelBinding = no explicit [From*] attribute
        var source = context.BindingInfo.BindingSource;
        if (source is not null
            && source != BindingSource.Form
            && source != BindingSource.Query
            && source != BindingSource.Path
            && source != BindingSource.ModelBinding)
        {
            return null;
        }

        var binderType = typeof(OptionalModelBinder<>).MakeGenericType(innerType);
        return (IModelBinder)Activator.CreateInstance(binderType)!;
    }
}
