using System.Net;
using System.Text.Json;
using BoardingHouse.IntegrationTests.Fixtures;

namespace BoardingHouse.IntegrationTests.Controllers;

public class OpenApiIntegrationTests(PostgresApiFactory factory) : IClassFixture<PostgresApiFactory>
{
    // One Optional<T> of a type the schema transformer does not know makes the whole document fail
    [Fact]
    public async Task Document_IsGeneratedWithTheCustomTransformers()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        var paths = root.GetProperty("paths");

        var listLeases = paths.GetProperty("/api/leases").GetProperty("get");
        Assert.Equal("Bearer", Assert.Single(listLeases.GetProperty("security").EnumerateArray()).EnumerateObject().Single().Name);
        Assert.Empty(paths.GetProperty("/api/auth/login").GetProperty("post").GetProperty("security").EnumerateArray());
        Assert.All(
            listLeases.GetProperty("parameters").EnumerateArray().Select(p => p.GetProperty("name").GetString()!),
            name => Assert.True(char.IsLower(name[0]), name));
    }

    [Theory]
    [InlineData("startDate", false, "string", "date")]
    [InlineData("endDate", true, "string", "date")]
    [InlineData("monthlyRent", false, "number", null)]
    [InlineData("billingDay", true, "integer", null)]
    [InlineData("previousLeaseId", true, "string", "uuid")]
    public async Task OptionalField_IsShownAsTheWrappedType(string field, bool nullable, string type, string? format)
    {
        using var client = factory.CreateClient();
        using var document = JsonDocument.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var schemas = document.RootElement.GetProperty("components").GetProperty("schemas");

        var reference = schemas.GetProperty("UpdateLeaseRequest").GetProperty("properties").GetProperty(field).GetProperty("$ref");
        var schema = schemas.GetProperty(reference.GetString()!.Split('/')[^1]);

        var types = schema.GetProperty("type");
        Assert.Equal(
            nullable ? ["null", type] : [type],
            types.ValueKind == JsonValueKind.Array ? types.EnumerateArray().Select(t => t.GetString()!) : [types.GetString()!]);
        Assert.Equal(format, schema.TryGetProperty("format", out var value) ? value.GetString() : null);
        Assert.False(schema.TryGetProperty("properties", out _));
    }
}
