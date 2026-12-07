using AwesomeAssertions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Storage.Exceptions;
using Trax.Api.GraphQL.PersistedOperations.Storage.Validation;

namespace Trax.Api.Tests;

/// <summary>
/// On a host that serves only contracts there is no trax schema, so what reads it refuses with a
/// message naming why: the client manifest export, and a persisted operation whose id names no
/// contract.
/// </summary>
public partial class AddContractSchemaTests
{
    [Test]
    public async Task The_client_manifest_export_on_a_host_that_serves_only_contracts_refuses()
    {
        await using var host = Build(Full, trains: InTheContract);
        var path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "trax-contract-only-" + Guid.NewGuid().ToString("N") + ".json"
        );

        var act = () => host.RunTraxAsync(["--trax-export-client", path]);

        (
            await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false)
        ).WithMessage("*client manifest*serves no trax schema*");
        File.Exists(path).Should().BeFalse();
    }

    [Test]
    public async Task A_persisted_operation_id_with_no_contract_prefix_on_a_host_that_serves_only_contracts_is_refused()
    {
        await using var host = Build(Full, trains: InTheContract);
        var validator = new HotChocolateSchemaValidator(host.Services);

        var act = () => validator.ValidateAsync("Q", "{ server { name } }", CancellationToken.None);

        (
            await act.Should()
                .ThrowAsync<PersistedOperationValidationException>()
                .ConfigureAwait(false)
        )
            .Which.Message.Should()
            .Contain("serves no trax schema");
        await validator
            .ValidateAsync("tracker:Q", "{ server { name } }", CancellationToken.None)
            .ConfigureAwait(false);
    }
}
