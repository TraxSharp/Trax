using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace ShopfrontRecordings;

// The website's copy of the fulfilment recording (Trax.Website/src/data/fulfilment-recordings.json):
// the workflow's code verbatim, and the recording with the minute the hub waits before it gives up
// on the dead worker shortened, as every idle stretch is (WebsiteCopy.Compress).
internal static class FulfilmentCopy
{
    public const string TrainFile = "Shopfront.Core/Trains/FulfilOrder/FulfilOrderTrain.cs";

    public static async Task<JsonObject> Build(JsonObject recording)
    {
        var train = await WebsiteCopy.ShopFile("FulfilOrderTrain.cs.txt").ConfigureAwait(false);
        return new JsonObject
        {
            ["recordedAt"] = recording["startedAt"]?.DeepClone(),
            ["source"] = new JsonObject { ["file"] = TrainFile, ["code"] = train },
            ["labelsBought"] = recording["labelsBought"]?.DeepClone(),
            ["events"] = WebsiteCopy.Compress(recording["events"].NotNull().AsArray()),
        };
    }
}
