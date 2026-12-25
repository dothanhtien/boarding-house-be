using System.ComponentModel;
using System.Text.Json.Serialization;
using BoardingHouse.Application.Common.Json;
using BoardingHouse.Domain.Common;

namespace BoardingHouse.Application.Common;

/// <summary>
/// Tells a field the client sent (possibly as <c>null</c>) from one it omitted, for PATCH requests. The converter is
/// attached here, not to a JsonSerializerOptions, so it also applies where default options are used (HttpClient in
/// tests).
/// </summary>
[JsonConverter(typeof(OptionalJsonConverterFactory))]
[TypeConverter(typeof(OptionalTypeConverter))]
public readonly struct Optional<T>(T? value)
{
    public bool IsSet { get; } = true;
    public T? Value { get; } = value;

    public static implicit operator Optional<T>(T? value) => new(value);

    public T? OrKeep(T? current) => IsSet ? Value : current;

    public Change<T> ToChange() => IsSet ? new Change<T>(Value) : default;

    public void ApplyIfSet(Action<T?> apply)
    {
        if (IsSet)
        {
            apply(Value);
        }
    }
}
