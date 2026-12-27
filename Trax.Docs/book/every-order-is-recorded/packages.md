---
title: "3.2 Packages"
description: "Chapter 3 of the Trax book, section 2: Packages."
type: tutorial
area: general
parent: "3. Every order is recorded"
grand_parent: The Trax book
nav_order: 2
snippet_context: none
follows: book/every-order-is-recorded/start-postgres
---

# 3.2 Packages

The application swaps in-memory storage for Postgres and records more of each run. The train tests
keep in-memory storage, which `Trax.Mediator.Testing` brings with it. Add the new versions to
`Directory.Packages.props`:

```xml file=Directory.Packages.props
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
    <CentralPackageTransitivePinningEnabled>true</CentralPackageTransitivePinningEnabled>
  </PropertyGroup>

  <ItemGroup>
    <PackageVersion Include="Trax.Core" Version="1.69.0" />
    <PackageVersion Include="Trax.Core.Testing" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect.Data.InMemory" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect.Data.Postgres" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect.JunctionProvider.Logging" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect.JunctionProvider.Progress" Version="1.69.0" />
    <PackageVersion Include="Trax.Effect.Provider.Parameter" Version="1.69.0" />
    <PackageVersion Include="Trax.Mediator" Version="1.69.0" />
    <PackageVersion Include="Trax.Mediator.Testing" Version="1.69.0" />
  </ItemGroup>

  <ItemGroup>
    <PackageVersion Include="AwesomeAssertions" Version="9.6.0" />
    <PackageVersion Include="Microsoft.AspNetCore.Mvc.Testing" Version="10.0.12" />
    <PackageVersion Include="Microsoft.NET.Test.Sdk" Version="18.10.1" />
    <!-- NUnit3TestAdapter pulls these at versions deprecated as Legacy; pin newer ones. -->
    <PackageVersion Include="Microsoft.Testing.Extensions.VSTestBridge" Version="2.5.3" />
    <PackageVersion Include="Microsoft.Testing.Platform.MSBuild" Version="2.5.3" />
    <PackageVersion Include="NUnit" Version="5.0.0" />
    <PackageVersion Include="NUnit.Analyzers" Version="4.15.0" />
    <PackageVersion Include="NUnit3TestAdapter" Version="6.3.0" />
  </ItemGroup>
</Project>
```

`Shopfront.csproj`:

```xml file=Shopfront.csproj
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <!-- The tests live under tests/, in a project of their own. -->
    <DefaultItemExcludes>$(DefaultItemExcludes);tests/**</DefaultItemExcludes>
  </PropertyGroup>

  <ItemGroup>
    <!-- The junctions are internal; their tests are the one project that may see them. -->
    <InternalsVisibleTo Include="Shopfront.Tests" />
  </ItemGroup>

  <ItemGroup>
    <PackageReference Include="Trax.Core" />
    <PackageReference Include="Trax.Effect" />
    <PackageReference Include="Trax.Effect.Data.Postgres" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Logging" />
    <PackageReference Include="Trax.Effect.JunctionProvider.Progress" />
    <PackageReference Include="Trax.Effect.Provider.Parameter" />
    <PackageReference Include="Trax.Mediator" />
  </ItemGroup>
</Project>
```

## SDK Reference

> [UsePostgres](/docs/sdk-reference/configuration/use-postgres) | [RecordRuns](/docs/sdk-reference/configuration/record-runs) | [TraxSensitive](/docs/sdk-reference/attributes/trax-sensitive) | [IFailureClassifier](/docs/sdk-reference/configuration/i-failure-classifier) | [Metadata](/docs/effect/metadata)

---

Next: [3.3 Record runs in Postgres](/docs/book/every-order-is-recorded/record-runs-in-postgres)
