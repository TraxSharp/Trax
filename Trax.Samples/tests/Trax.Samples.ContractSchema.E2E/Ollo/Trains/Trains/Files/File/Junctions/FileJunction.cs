using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Files.File.Junctions;

public sealed class FileJunction(OlloDesk desk) : Junction<FileInput, FileResult>
{
    public override Task<FileResult> Run(FileInput input) =>
        Task.FromResult(
            new FileResult
            {
                Url =
                    "https://acme.example/widgets/issues/"
                    + desk.File().ToString(System.Globalization.CultureInfo.InvariantCulture),
                Title = input.Title,
            }
        );
}
