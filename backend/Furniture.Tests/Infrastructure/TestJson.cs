using System.Text.Json;
using System.Text.Json.Serialization;

namespace Furniture.Tests.Infrastructure;

/// <summary>Same JSON settings as the API: camelCase names and enums as text ("Due", "Advance").</summary>
public static class TestJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
}
