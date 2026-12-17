using System.Text.Json;

namespace ShopfrontPlain.Runs;

// How inputs, outputs and the checkout's lines are written as JSON: camelCase, as the API serves.
public static class RunJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };
}
