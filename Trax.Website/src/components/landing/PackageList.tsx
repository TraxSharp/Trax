import Link from "next/link";
interface Pkg {
  name: string;
  desc: string;
}

interface Folder {
  folder: string;
  summary: string;
  packages: Pkg[];
}

const folders: Folder[] = [
  {
    folder: "Trax.Core",
    summary: "Workflows and their steps",
    packages: [
      { name: "Trax.Core", desc: "Workflows, steps, decisions and railway error handling" },
      {
        name: "Trax.Core.Testing",
        desc: "Architecture-guard base classes and hygiene checks for NUnit",
      },
    ],
  },
  {
    folder: "Trax.Effect",
    summary: "Run recording, storage and decisions",
    packages: [
      {
        name: "Trax.Effect",
        desc: "Run recording, lifecycle hooks and dependency injection",
      },
      { name: "Trax.Effect.Data", desc: "The data layer the storage providers share" },
      { name: "Trax.Effect.Data.Postgres", desc: "PostgreSQL storage, for production" },
      { name: "Trax.Effect.Data.Sqlite", desc: "SQLite storage for a single process" },
      { name: "Trax.Effect.Data.InMemory", desc: "In-memory storage for tests" },
      { name: "Trax.Effect.Data.Testing", desc: "Architecture guards for the data layer" },
      {
        name: "Trax.Effect.Provider.Parameter",
        desc: "Stores each run's input and output",
      },
      { name: "Trax.Effect.Provider.Json", desc: "Logs state changes as JSON" },
      {
        name: "Trax.Effect.JunctionProvider.Logging",
        desc: "Logs each step as it runs",
      },
      {
        name: "Trax.Effect.JunctionProvider.Progress",
        desc: "Records the running step and checks for cancellation between steps",
      },
      {
        name: "Trax.Effect.Decisions.SystemOne",
        desc: "Answers a workflow's decisions with Nimble or another System One model",
      },
      {
        name: "Trax.Effect.Broadcaster.RabbitMQ",
        desc: "Lifecycle events between processes over RabbitMQ",
      },
      {
        name: "Trax.Effect.Broadcaster.SignalR",
        desc: "Lifecycle events pushed to Blazor and JavaScript clients",
      },
    ],
  },
  {
    folder: "Trax.StateMachine",
    summary: "State machines for the browser and the server",
    packages: [
      {
        name: "Trax.StateMachine",
        desc: "Portable snapshot state-machine engine",
      },
      {
        name: "Trax.Client",
        desc: "The .NET client for any GraphQL schema, typed from its documents",
      },
      {
        name: "Trax.StateMachine.Persistence",
        desc: "Postgres snapshot store and run-once effects",
      },
      {
        name: "Trax.StateMachine.Testing",
        desc: "Conformance tests that hold every engine to the same answers",
      },
      {
        name: "Trax.StateMachine.Gherkin",
        desc: "State machines and their access rules from plain-English features",
      },
      {
        name: "Trax.StateMachine.Gherkin.Reqnroll",
        desc: "Runs the same features as tests against the real host",
      },
    ],
  },
  {
    folder: "Trax.Mediator",
    summary: "Running workflows by their input",
    packages: [
      {
        name: "Trax.Mediator",
        desc: "Dispatch by input type, and the startup check of every workflow's steps",
      },
      {
        name: "Trax.Mediator.Testing",
        desc: "Architecture guards for workflows and their interfaces",
      },
    ],
  },
  {
    folder: "Trax.Scheduler",
    summary: "Schedules, retries and workers",
    packages: [
      {
        name: "Trax.Scheduler",
        desc: "Schedules, retries, dead letters and local workers",
      },
      { name: "Trax.Scheduler.Sqs", desc: "Dispatch jobs through Amazon SQS" },
      { name: "Trax.Scheduler.Lambda", desc: "Dispatch jobs and runs to AWS Lambda" },
      { name: "Trax.Runner.Lambda", desc: "Base class for a Lambda function that runs workflows" },
    ],
  },
  {
    folder: "Trax.Api",
    summary: "GraphQL, authentication and the operations console",
    packages: [
      { name: "Trax.Api", desc: "Workflow catalog, health checks and shared types" },
      { name: "Trax.Api.GraphQL", desc: "Typed GraphQL generated from your workflows" },
      { name: "Trax.Api.Dashboard", desc: "The operations console your API host serves" },
      {
        name: "Trax.Api.GraphQL.PersistedOperations",
        desc: "Server-managed persisted operations",
      },
      { name: "Trax.Api.GraphQL.Audit", desc: "Request audit trail with a batched writer" },
      {
        name: "Trax.Api.GraphQL.Testing",
        desc: "Architecture guards for cross-schema edges",
      },
      { name: "Trax.Api.Auth", desc: "The principal and claim types the auth packages share" },
      { name: "Trax.Api.Auth.ApiKey", desc: "API key authentication" },
      { name: "Trax.Api.Auth.Jwt", desc: "JWT bearer authentication" },
      { name: "Trax.Api.Auth.Jwt.Cognito", desc: "Amazon Cognito user pool tokens" },
      {
        name: "Trax.Api.Auth.Jwt.Cognito.Issuer",
        desc: "Mint Cognito-shaped access and ID tokens",
      },
      {
        name: "Trax.Api.Auth.Jwt.Testing",
        desc: "A local JWKS server and token minters for tests",
      },
      { name: "Trax.Api.Auth.Oidc", desc: "OpenID Connect sign-in with PKCE" },
      { name: "Trax.Api.Auth.Tailscale", desc: "Sign-in by tailnet identity" },
    ],
  },
  {
    folder: "Trax.Cli",
    summary: "The trax command",
    packages: [
      {
        name: "Trax.Cli",
        desc: "Project scaffolding from a schema, and state-machine codegen",
      },
    ],
  },
  {
    folder: "Trax.Samples",
    summary: "Templates",
    packages: [
      { name: "Trax.Samples.Templates", desc: "dotnet new templates for an API, a scheduler or a hub" },
    ],
  },
];

const total = folders.reduce((n, f) => n + f.packages.length, 0);

function Badge({ name }: { name: string }) {
  return (
    <img
      src={`https://img.shields.io/nuget/v/${name}?style=flat-square&color=1f5f41&label=`}
      alt={`${name} version`}
      className="h-4 flex-shrink-0 opacity-60 group-hover:opacity-100"
    />
  );
}

export default function PackageList() {
  return (
    <section className="py-24">
      <div className="mx-auto max-w-7xl px-4 sm:px-8">
        <h2 className="text-2xl font-semibold text-text-primary">Packages</h2>
        <p className="mt-2 text-text-muted">
          {total} packages in one repository, released together at one version,
          all on NuGet and all MIT licensed. There is no commercial edition, and
          there will not be one. Trax is maintained by{" "}
          <a href="https://github.com/Theauxm" className="font-medium text-accent hover:text-accent-hover">
            Theauxm
          </a>
          ; issues and pull requests go to{" "}
          <a href="https://github.com/TraxSharp/Trax" className="font-medium text-accent hover:text-accent-hover">
            the repository
          </a>
          .
        </p>
        <p className="mt-2 text-text-muted">
          Trax needs .NET 10. Runs are recorded in Postgres, or in SQLite or memory while you try it. RabbitMQ is only for
          work spread over several processes, and GraphQL only for what you choose to expose. The packages go into an
          ASP.NET Core app you already have, a layer at a time: one workflow needs only Trax.Core. A minor
          release can change public API.
        </p>
        <div className="mt-4 flex flex-wrap gap-x-6 gap-y-1 text-sm">
          <Link href="/docs/getting-started#requirements" className="font-medium text-accent hover:text-accent-hover">
            What it needs &rarr;
          </Link>
          <Link href="/docs/reference/versioning" className="font-medium text-accent hover:text-accent-hover">
            What each release may change &rarr;
          </Link>
          <Link href="/docs/getting-started" className="font-medium text-accent hover:text-accent-hover">
            Install it and write your first workflow &rarr;
          </Link>
        </div>

        <div className="mt-8 divide-y divide-border/50 border-y border-border/50">
          {folders.map((f) => (
            <details key={f.folder} className="group/folder">
              <summary className="flex cursor-pointer list-none items-baseline justify-between gap-4 py-4 [&::-webkit-details-marker]:hidden">
                <div className="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-1">
                  <span className="font-mono text-sm text-text-primary">{f.folder}</span>
                  <span className="text-xs text-text-muted">{f.summary}</span>
                </div>
                <span className="flex-shrink-0 text-xs text-text-muted">
                  {f.packages.length}{" "}
                  {f.packages.length === 1 ? "package" : "packages"}
                  <span className="ml-2 inline-block transition-transform group-open/folder:rotate-90">
                    &rsaquo;
                  </span>
                </span>
              </summary>

              <div className="pb-4 pl-4">
                {f.packages.map((pkg) => (
                  <a
                    key={pkg.name}
                    href={`https://www.nuget.org/packages/${pkg.name}/`}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="group flex items-baseline justify-between gap-4 py-2"
                  >
                    <div className="flex min-w-0 flex-wrap items-baseline gap-x-3 gap-y-1">
                      <span className="break-all font-mono text-[13px] text-text-secondary group-hover:text-accent">
                        {pkg.name}
                      </span>
                      <span className="text-xs text-text-muted">{pkg.desc}</span>
                    </div>
                    <Badge name={pkg.name} />
                  </a>
                ))}
              </div>
            </details>
          ))}
        </div>
      </div>
    </section>
  );
}
