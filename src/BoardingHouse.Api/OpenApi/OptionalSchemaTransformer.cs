using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using BoardingHouse.Application.Common;

namespace BoardingHouse.Api.OpenApi;

/// <summary>Shows <see cref="Optional{T}"/> as the wrapped type instead of its IsSet / Value shape.</summary>
public sealed class OptionalSchemaTransformer : IOpenApiSchemaTransformer
{
    // The default id is the same for Optional<int> and Optional<int?>: one of them would get the schema of the other
    public static string? CreateSchemaReferenceId(JsonTypeInfo typeInfo)
    {
        var id = OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
        var type = typeInfo.Type;

        return id is not null
            && type.IsGenericType
            && type.GetGenericTypeDefinition() == typeof(Optional<>)
            && Nullable.GetUnderlyingType(type.GetGenericArguments()[0]) is not null
                ? id.Replace("OptionalOf", "OptionalOfNullable")
                : id;
    }

    public async Task TransformAsync(OpenApiSchema schema, OpenApiSchemaTransformerContext context, CancellationToken cancellationToken)
    {
        var type = context.JsonTypeInfo.Type;

        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Optional<>))
        {
            return;
        }

        // Optional<int?> accepts null, Optional<int> does not (OptionalJsonConverterFactory rejects it)
        var genericArgument = type.GetGenericArguments()[0];
        var isNullable = !genericArgument.IsValueType || Nullable.GetUnderlyingType(genericArgument) is not null;
        var innerType = Nullable.GetUnderlyingType(genericArgument) ?? genericArgument;
        var nullFlag = isNullable ? JsonSchemaType.Null : default;

        schema.Properties?.Clear();
        schema.Required?.Clear();
        schema.AdditionalPropertiesAllowed = true;
        schema.AdditionalProperties = null;

        if (innerType.IsEnum)
        {
            schema.Type = JsonSchemaType.String | nullFlag;
            schema.Enum = Enum.GetNames(innerType)
                .Select(name => (JsonNode)JsonNamingPolicy.CamelCase.ConvertName(name))
                .ToList();
            return;
        }

        // The regular pipeline generates the item schema, so transformers (this one too) still apply to its properties
        if (TryGetCollectionElementType(innerType, out var elementType))
        {
            schema.Type = JsonSchemaType.Array | nullFlag;
            schema.Items = await context.GetOrCreateSchemaAsync(elementType, cancellationToken: cancellationToken);
            return;
        }

        if (innerType == typeof(string))
        {
            schema.Type = JsonSchemaType.String | nullFlag;
        }
        else if (innerType == typeof(bool))
        {
            schema.Type = JsonSchemaType.Boolean | nullFlag;
        }
        else if (innerType == typeof(int) || innerType == typeof(short) || innerType == typeof(byte))
        {
            schema.Type = JsonSchemaType.Integer | nullFlag;
        }
        else if (innerType == typeof(long))
        {
            schema.Type = JsonSchemaType.Integer | nullFlag;
            schema.Format = "int64";
        }
        else if (innerType == typeof(decimal) || innerType == typeof(double) || innerType == typeof(float))
        {
            schema.Type = JsonSchemaType.Number | nullFlag;
        }
        else if (innerType == typeof(Guid))
        {
            schema.Type = JsonSchemaType.String | nullFlag;
            schema.Format = "uuid";
        }
        else if (innerType == typeof(DateTime) || innerType == typeof(DateTimeOffset))
        {
            schema.Type = JsonSchemaType.String | nullFlag;
            schema.Format = "date-time";
        }
        else if (innerType == typeof(DateOnly))
        {
            schema.Type = JsonSchemaType.String | nullFlag;
            schema.Format = "date";
        }
        else if (innerType == typeof(TimeOnly))
        {
            schema.Type = JsonSchemaType.String | nullFlag;
            schema.Format = "time";
        }
        else
        {
            throw new NotSupportedException(
                $"{nameof(OptionalSchemaTransformer)} does not know how to render an OpenAPI schema for Optional<{innerType.Name}>. " +
                "Add a case for this type instead of letting it fall through silently.");
        }
    }

    private static bool TryGetCollectionElementType(Type type, out Type elementType)
    {
        if (type.IsArray)
        {
            elementType = type.GetElementType()!;
            return true;
        }

        // string is IEnumerable<char> but is rendered as a JSON string, handled above.
        var enumerable = type == typeof(string)
            ? null
            : type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>)
                ? type
                : type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>));

        elementType = enumerable?.GetGenericArguments()[0]!;
        return enumerable is not null;
    }
}
