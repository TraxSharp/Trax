---
title: "19.5 Test it"
description: "Chapter 19 of the Trax book, section 5: Test it."
type: tutorial
area: general
parent: "19. Require persisted operations"
grand_parent: The Trax book
nav_order: 5
snippet_context: none
follows: book/require-persisted-operations/what-stops-working
---

# 19.5 Test it

Most host tests now send the storefront's documents by id, through the generated client. The rest
still write a document as text, for what no client asks: an order's owner, a run's progress by
hand, the operators' queries. A fixture for the folder sets the Development-only switch for the
whole run:

`tests/Shopfront.Tests/IntegrationTests/DocumentsAsText.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/DocumentsAsText.cs
namespace Shopfront.Tests.IntegrationTests;

// The host tests write their documents as text, which the hub refuses. For the whole run they set
// the Development-only switch that lets text run; a test that checks the refusal sets it back.
[SetUpFixture]
public class DocumentsAsText
{
    private const string Switch = "PersistedOperations__Require";

    [OneTimeSetUp]
    public void LetTextRun() => Environment.SetEnvironmentVariable(Switch, "false");

    [OneTimeTearDown]
    public void Restore() => Environment.SetEnvironmentVariable(Switch, value: null);
}
```

The returns features (chapter 14) need no switch. The Trax bindings send each step by the
persisted id the client manifest holds for it, so their hub runs as it ships. The hook that starts it
reads the manifest from the copy the test project makes (below):

`tests/Shopfront.Tests/FeatureHooks.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/FeatureHooks.cs
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Reqnroll;
using Trax.Api.Auth.Jwt;
using Trax.Core.Extensions;
using Trax.StateMachine;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Shopfront.Tests;

// Starts the hub once for the features and points the Trax bindings at it. Every person of every
// scenario signs in as a user of their own, so no scenario sees another's returns.
[Binding]
public sealed class FeatureHooks
{
    // A database of their own, new for each run: the other tests drop theirs before each test,
    // which would pull it out from under a running hub.
    private const string Database =
        "Host=localhost;Database=shopfront_features;Username=postgres;Password=shopfront";

    private static WebApplicationFactory<Program>? hub;

    [BeforeTestRun]
    public static async Task StartTheHub()
    {
        await TestDatabase.Reset(Database).ConfigureAwait(false);

        hub = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development").UseSetting("ConnectionStrings:Shopfront", Database)
        );
        var client = hub.CreateClient();
        var features = Path.Combine(AppContext.BaseDirectory, "features");
        // The hub runs only the documents it registered, so the bindings send each step by the
        // persisted id the storefront's client manifest holds for it.
        var manifest = ClientManifest.Read(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "manifest.json"))
                .ConfigureAwait(false)
        );

        // The lexicon is read with the trains' records, as the hub reads them.
        var lexicon = Lexicon
            .ReadDirectory(
                features,
                [typeof(Shopfront.Trains.ReturnOrder.IReturnOrderTrain).Assembly]
            )
            .NotNull();

        var tokens = hub.Services.GetRequiredService<TraxDevTokenIssuer>();
        TraxFeatures.Configure(trax =>
        {
            trax.Host = hub.Services;
            trax.Client = client;
            trax.Glossary = lexicon.GlossaryOrThrow();
            trax.Manifest = manifest;
            trax.Credential = (actor, person, scenario) =>
                new FeatureCredential(
                    new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["Authorization"] =
                            "Bearer " + tokens.Mint(UserOf(person, scenario), actor.Roles[0]),
                    }
                );
        });
    }

    // The hub hands every job to the worker, and these tests start none: a scenario that waits for
    // the check's answer runs in memory only (ReturnFeaturesTests).
    [BeforeScenario("in-memory")]
    public void InMemoryOnly() =>
        Assert.Ignore("Runs in memory only: no worker answers the check here.");

    [AfterTestRun]
    public static async Task StopTheHub()
    {
        if (hub is not null)
            await hub.DisposeAsync().ConfigureAwait(false);
    }

    // A user of the person's own in this scenario. A token's name is letters, digits and dashes,
    // and the scenario's id holds its title, so the id goes in as a hash.
    private static string UserOf(string person, string scenario) =>
        $"{person}-{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scenario)))[..16]}";
}
```

The test project copies the manifest beside the tests:

`tests/Shopfront.Tests/Shopfront.Tests.csproj`:

```xml file=tests/Shopfront.Tests/Shopfront.Tests.csproj
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>

  <ItemGroup>
    <!-- The client manifest the storefront is generated from, for the persisted ids it holds. -->
    <None
      Include="..\..\web\src\trax\manifest.json"
      Link="manifest.json"
      CopyToOutputDirectory="PreserveNewest"
    />
  </ItemGroup>

  <ItemGroup>
    <ProjectReference Include="..\..\Shopfront.Hub\Shopfront.Hub.csproj" />
  </ItemGroup>

  <ItemGroup>
    <!-- The returns features, run against the hub by the Trax bindings, and the lexicon they
         read. Reqnroll writes a test class for each feature file. -->
    <ReqnrollFeatureFiles Include="..\..\features\*.feature" Link="Features\%(Filename)%(Extension)" />
    <None Include="..\..\features\*" LinkBase="features" CopyToOutputDirectory="PreserveNewest" />
    <None Include="reqnroll.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="AwesomeAssertions" />
    <PackageReference Include="Microsoft.AspNetCore.Mvc.Testing" />
    <PackageReference Include="Microsoft.Extensions.TimeProvider.Testing" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="NUnit" />
    <PackageReference Include="NUnit.Analyzers" />
    <PackageReference Include="NUnit3TestAdapter" />
    <PackageReference Include="Reqnroll.NUnit" />
    <PackageReference Include="Trax.Api.GraphQL.Testing" />
    <PackageReference Include="Trax.Client" />
    <PackageReference Include="Trax.Core.Testing" />
    <PackageReference Include="Trax.Effect.Data.InMemory" />
    <PackageReference Include="Trax.Effect.Data.Testing" />
    <PackageReference Include="Trax.StateMachine.Gherkin.Reqnroll" />
    <PackageReference Include="Trax.StateMachine.Testing" />
    <PackageReference Include="Trax.Mediator.Testing" />
  </ItemGroup>
</Project>
```

One test class checks the refusal itself, with the switch set back in its own hub. The generated
client sends a registered document by its id, and `ShopDocuments` holds each document's text, to
send the same one as text.

`tests/Shopfront.Tests/IntegrationTests/PersistedOperationsTests.cs`:

```csharp compile=tests file=tests/Shopfront.Tests/IntegrationTests/PersistedOperationsTests.cs
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Shopfront.Auth;
using Shopfront.Tests.Generated;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class PersistedOperationsTests : ShopHubTests
{
    // As deployed: only registered documents run.
    protected override void ConfigureHost(IWebHostBuilder host)
    {
        base.ConfigureHost(host);
        host.UseSetting("PersistedOperations:Require", "true");
    }

    [Test]
    public async Task ARegisteredDocument_SentByItsId_Runs()
    {
        var started = await Shop("ada", Roles.Customer).Checkout.StartAsync(requestId: "s");

        started.Data.NotNull().State.Should().Be(CheckoutMachineState.Cart);
    }

    [Test]
    public async Task TheSameDocument_SentAsText_IsRefused()
    {
        using var ada = Hub.As("ada", Roles.Customer);

        var response = await ada.PostAsJsonAsync(
            "/trax/graphql",
            new { query = ShopDocuments.CheckoutStart.Text, variables = new { requestId = "s" } }
        );

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        body.ErrorCodes().Should().Equal("PERSISTED_OPERATION_REQUIRED");
    }
}
```

```bash
dotnet test
```

```text
Passed!  - Failed:     0, Passed:    76, Skipped:     0, Total:    76 - Shopfront.Tests.dll (net10.0)
```

## What we have

The hub runs the documents it registered and nothing else: the storefront's, the ones it generates
for its machines and for following runs, and the console's. A document sent as text is refused in
every environment, unless a developer turns that off on their own machine.

The next chapter deploys Shopfront.

## SDK Reference

> [Turn on persisted operations](/docs/api/turn-on-persisted-operations) | [Persisted operations](/docs/api/persisted-operations) | [PersistedOperationsBuilder](/docs/sdk-reference/persisted-operations/persisted-operations-builder)

---

Next: [20. Deploy](/docs/book/deploy)
