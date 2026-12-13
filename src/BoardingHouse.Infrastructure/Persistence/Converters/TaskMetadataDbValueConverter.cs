using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BoardingHouse.Infrastructure.Persistence.Converters;

// tasks.metadata (jsonb): a flat { "key": "value" } object whose keys depend on the task kind
public static class TaskMetadataDbValueConverter
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static readonly ValueConverter<IReadOnlyDictionary<string, string>, string> Instance = new(
        metadata => JsonSerializer.Serialize(metadata, JsonOptions),
        json => JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions) ?? new Dictionary<string, string>());

    // Refresh replaces the dictionary on every sync; comparing by content keeps unchanged tasks out of the UPDATE
    public static readonly ValueComparer<IReadOnlyDictionary<string, string>> Comparer = new(
        (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
        metadata => metadata.Aggregate(0, (hash, pair) => hash ^ HashCode.Combine(pair.Key, pair.Value)),
        metadata => new Dictionary<string, string>(metadata));
}
