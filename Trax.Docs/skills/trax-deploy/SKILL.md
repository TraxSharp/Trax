---
name: trax-deploy
description: Use when deploying or running a Trax app anywhere but a developer's machine, or preparing one to be. Covers trax deploy (init, plan, secret, status, logs, destroy, and --json for plan and status), trax.deploy.json (services, count, settings, secrets, each service's egress and secrets, acceptUnenforced, environments), the compose, aws and kubernetes targets (podman, docker, ECS, EKS, Quadlet), container images without a Dockerfile, --trax-export-deploy and the DeployManifest, RunTraxAsync, --trax-check before a deploy, --trax-migrate, TRAX_MIGRATIONS=skip and MigrateOnDeploy, the drain before a rollout and --force, per-service egress lists, health probes, scaling hubs and workers, secrets and signing keys, proxies and load balancers, serving the operations console in production, and the startup refusals a host meets outside Development.
metadata:
  internal: true
---

# Deploy a Trax app

`trax deploy` turns the Trax hosts in a solution into a deployment: a compose stack for one machine, an AWS
environment, or a Kubernetes namespace. You write only the choices nobody else can make in `trax.deploy.json`.
Everything else (the database, the roles, the endpoints, the sign-in, RabbitMQ) the CLI learns by running each host
once with `--trax-export-deploy`, in Production, and reading what it reports.
[Deploy a Trax app](https://traxsharp.net/docs/reference/deploy-a-trax-app) walks through it, and
[the CLI reference](https://traxsharp.net/docs/reference/cli#deployments-trax-deploy) has every key and flag.

## Ask before you act

Deploying changes shared systems, and some of it cannot be undone. Ask the user first, every time, before:

- `trax deploy --env <name>` to any environment that is not the user's own throwaway one, and anything aimed at
  `production`;
- `trax deploy destroy`, on any target. With `--delete-data` it deletes the database's data and, on AWS, the
  Cognito user pool with every user in it, the images and the app's secrets;
- `podman compose down -v`, which drops the database volume;
- `trax deploy secret set`, or creating or replacing a Kubernetes Secret;
- `trax deploy --force`, or `TRAX_DRAIN_FORCE=true` in a compose `.env`. Either replaces the hosts while work is
  still busy, cutting off the runs and machine instances the drain listed. When a drain times out, show the user
  what it listed first.

`plan` writes files and changes nothing; run it freely to show the user what a deploy would do.

**Never get past a refusal by weakening security.** A host that refuses to start in Production refuses the deploy
the same way, before anything is written. Do not switch the environment to Development, remove `[TraxAuthorize]`,
add `[TraxAllowAnonymous]` to make a call work, turn on unsigned messages or requests, or move a demo key out of its
`IsDevelopment()` check. Each refusal names what it wants; give it that (a real credential, a gate, a key), and if
the honest fix is to open something, ask the user.
[Startup refusals](https://traxsharp.net/docs/security/startup-refusals) lists every one.

## Decide first

1. **Which target.** Each environment in `trax.deploy.json` names its `target`.

   | Target | What you get | Will refuse |
   |---|---|---|
   | `compose` | `compose.yaml` and `.env.example` for rootless podman (or docker with `"engine": "docker"`), on one machine | a `compose.yaml` trax did not write |
   | `aws` | Two CloudFormation stacks: `<app>-<env>-base` (network, RDS Postgres, secrets, Cognito) and `<app>-<env>` (ECS services) | RabbitMQ (`UseRabbitMq`, `UseRabbitMqInvalidation`), runs anywhere but Postgres, more than one API service, an API with no health check, more than one copy of the API or scheduler |
   | `kubernetes` | Objects in a namespace of the cluster the current kubeconfig context names; trax never creates a cluster | in `production` (the default profile): Postgres or RabbitMQ in the cluster |
   | `kubernetes` on EKS (`aws` block) | The AWS foundation beside a cluster you created; pods read secrets from Secrets Manager | RabbitMQ, `database`, `registry`, a host without `AddTraxAwsSecretsAsync` |
   | `kubernetes` with `"runtime": "podman"` | Pod YAML and Quadlet units for systemd on one host | `namespace`, `registry` |

   Every target refuses a host that keeps its runs anywhere but Postgres. An app whose hub and workers broadcast over RabbitMQ (like the book's Shopfront) deploys with `compose` or to
   Kubernetes on the `try` profile, not to AWS yet.

2. **The topology.** A hub (a service that serves the API or runs the scheduler) runs **one** copy:
   every target refuses a `count` above 1 for it. Every deploy drains first: it stops every host starting new work
   and waits, up to the environment's `drainTimeout` (ten minutes by default), for what is busy. On Kubernetes and
   AWS the hub's new copy then starts beside the old one and the old one stops once the new one is ready, so the API
   stays up; under compose and the podman runtime the hub stops before its new version starts. Work still busy at
   the timeout refuses the deploy with a list of it
   ([Drain before a rollout](https://traxsharp.net/docs/reference/cli#drain-before-a-rollout)). Scale with workers (`count` on the worker service, or `counts` per environment). Pick the shape with
   [Deployment topologies](https://traxsharp.net/docs/reference/deployment-topologies).

3. **What each service may reach.** A service's `egress` lists the domains it may call; with it, the service
   reaches those, the deployment's own Postgres and RabbitMQ, and nothing else (no instance metadata, no LAN). A
   service without `egress` is left open under the `try` profile and refused under `production`, naming the
   service. `trax deploy init` writes `"egress": []` for each service; ask the user for each service's list rather
   than deleting the key:

   ```json
   "services": {
     "hub": { "project": "Orders/Orders.csproj", "egress": ["login.example.com"], "secrets": ["Auth__ClientSecret"] },
     "worker": { "project": "Orders.Worker/Orders.Worker.csproj", "egress": [], "secrets": [] }
   }
   ```

   A hub that checks JWTs lists the host in its `Auth__Authority`, where its signing keys come from. An empty list
   allows only the deployment's own services. Entries are domains, reached over TLS on 443 or on the port after
   them; no wildcard, scheme, path or address. The `aws` target refuses `egress`, even `[]` (Fargate gives a task no
   `NET_ADMIN`), so `init` writes none there, and a `production` aws environment is refused until it lists
   `"acceptUnenforced": ["egress"]`, which says in the file that its services can reach any host. Ask the user
   before adding it; use `kubernetes` on EKS for a held service. Under `compose` a held service runs one copy, so a
   `count` above 1 on it is refused. The app must not run as uid 61000, which the rules let out: give its image a
   numeric `ContainerUser` other than that.
   [Egress](https://traxsharp.net/docs/reference/cli#egress) has every rule and
   [the egress image](https://traxsharp.net/docs/reference/egress-image) what holds it.
4. **Which secrets each service reads.** A service's `secrets` names the entries of the top-level `secrets` it is
   given (`[]` for none). Without it the service gets every one, so under `production` a service with no `secrets`
   key is refused whenever the file lists any secrets. `init` writes `[]` for each service; add only what the host
   reads.

## Get the host ready

Do these before the first `trax deploy`. Each one is a refusal or a ten-minute timeout otherwise.

1. **End every host with `RunTraxAsync`**, workers included:

   ```csharp fragment
   builder.Services.AddTraxHealthChecks().AddTraxHealthCheck(tags: "ready");
   var app = builder.Build();
   app.MapTraxHealthChecks();
   await app.RunTraxAsync(args);
   ```

   `RunTraxAsync` writes the deploy manifest and exits when the CLI asks (`--trax-export-deploy`), migrates and
   exits for `--trax-migrate`, drains or ends the drain and exits for `--trax-drain` and `--trax-resume`, and
   otherwise runs the host. A host started with any of these flags that calls `app.Run()`
   or `RunAsync()` refuses to start, and the CLI reports that the host did not report what it needs, or stops it
   after ten minutes. [DeployManifest](https://traxsharp.net/docs/sdk-reference/configuration/deploy-manifest)
   has what a host reports.
2. **Keep runs in Postgres** when `ConnectionStrings:Trax` is set
   ([Switch a template to Postgres](https://traxsharp.net/docs/reference/switch-a-template-to-postgres)). Every
   target refuses a host on SQLite or in memory.
3. **Map a health check on the API host.** AWS refuses an API without one. `AddTraxHealthChecks()` and
   `MapTraxHealthChecks()`, on the hub and on a worker, serve `/health/live` (the scheduler's liveness on a hub, the
   process answering on a worker) and `/health/ready` (what is tagged `ready`), anonymous and status only
   ([AddTraxHealthChecks](https://traxsharp.net/docs/sdk-reference/scheduler-api/add-trax-health-checks)).
   Kubernetes gives a service readiness and liveness probes on the **first** endpoint `MapHealthChecks` mapped under
   its default name, the same path for both, which with `MapTraxHealthChecks()` is `/health/live`. A renamed endpoint
   is not reported, and gets no probes.
4. **Replace the demo credentials and the console's posture** as
   [Prepare a template for deployment](https://traxsharp.net/docs/reference/prepare-a-template-for-deployment)
   says: register real keys or JWT auth first, then remove the `IsDevelopment()` check with the demo keys gone
   from it. A host refuses to start outside Development with a key containing `do-not-use-in-production`.
5. **List every setting and secret the host reads at startup** in `trax.deploy.json`. The export runs in
   Production with a placeholder for each listed name and nothing else, so an unlisted value the host requires
   makes the export fail. Startup code of your own that opens a database or calls out must skip when
   `TraxDeployExport.Requested` is true; the export connects to nothing.
6. **Run the startup checks in Production.** `dotnet run --no-launch-profile -- --trax-check --environment Production`
   runs every check the host runs before it serves and exits, non-zero with the refusal when there is one. Nothing
   listens and no database is opened, so it needs no services beside it. A refusal here is one the deploy meets too
   ([TraxCheck](https://traxsharp.net/docs/sdk-reference/configuration/trax-check)).
7. **Migrate in a deploy step, not at every start.** The CLI runs the API service's image once with
   `--trax-migrate`, then every service with `TRAX_MIGRATIONS=skip` (any other value refuses to start). Name the
   app's own contexts with `MigrateOnDeploy<TContext>()` so that step migrates them too, rather than calling
   `MigrateAsync()` in `Program.cs`, which every replica would run
   ([TraxMigrate](https://traxsharp.net/docs/sdk-reference/configuration/trax-migrate)). `SkipMigrations()` in
   code together with `--trax-migrate` refuses to start. `trax-own-your-data` covers the app's own contexts.

## Steps

```bash
trax deploy init --app orders                    # writes trax.deploy.json; --target aws or kubernetes adds an environment
trax deploy plan --env staging                   # writes templates or manifests under .trax/deploy/, changes nothing
trax deploy --target compose --build             # compose.yaml, .env.example, and each service's image
trax deploy --env staging                        # one environment, to the target it names
trax deploy status --env staging
trax deploy plan --env staging --json            # one JSON object on stdout: environment, target, files, objects
trax deploy status --env staging --json          # environment, target, deployed, url, stacks, services
trax deploy logs hub --env staging --follow      # or migrate
```

1. `trax deploy init --app <name>` makes a service of every web or console project under the directory that
   references a `Trax.*` package. `app` is lower case, a letter first. It refuses to replace a file without
   `--force`.
2. Fill in `settings` and `secrets`, as environment names with `__` for `:` (`Auth__Authority`). Every listed name
   is required. **Secrets never go under `settings`**: on Kubernetes, setting values are written into the
   manifests in plain text.
3. Fill in each service's `egress` and `secrets` (Decide first, 3 and 4). `init` writes both as `[]`.
4. Run the startup checks in Production, run `plan`, show the user what it writes, then deploy.

Read `plan` and `status` with `--json` rather than parsing their text. Every key is always present, `null` where
the target has none; the exit code is 0 when the command ran, whatever it found, and 1 when it was refused, with an
empty stdout and the reason on stderr
([Machine-readable output](https://traxsharp.net/docs/reference/cli#machine-readable-output)).

Images need no Dockerfile: `--build` and the AWS and Kubernetes targets run `dotnet publish -t:PublishContainer`.

## Per target

- **compose.** Never commit `.env`; copy `.env.example` and fill it in. Release every version with
  `podman compose up -d migrate drain && podman compose wait drain && podman compose up -d`: the migration and
  the drain run while the old containers still serve. A plain `podman compose up -d` stops the old containers
  first, mid-run. Every password reaches the hosts as its own
  value, never inside a connection string: Postgres as `PGPASSWORD`, RabbitMQ as `RabbitMq__Host`,
  `RabbitMq__UserName` and `RabbitMq__Password`, which `UseRabbitMq(builder.Configuration)` and
  `UseRabbitMqInvalidation(builder.Configuration, ...)` read. Every service gets every setting and secret. The hub
  is published on `127.0.0.1` only, and a `port` on any other service is refused. Nothing is reachable from other
  machines until a reverse proxy or similar sits in front: do not widen the binding.
- **aws.** Credentials come from the standard AWS chain; trax stores none. Set each secret with
  `trax deploy secret set <NAME> --env <env>` (from standard input); `trax deploy secret list --env <env>` shows
  which are set and when each changed, never a value. `try` is for throwaway environments: CloudFront
  reaches the load balancer over plain HTTP. `production` needs `domain` (and `hostedZoneId` to validate the
  certificate without a manual record). With `"auth": { "kind": "cognito" }`, invite the first user in the Cognito
  console and put operators in its `Operator` group. A production user pool survives `destroy` unless
  `--delete-data` is given.
- **kubernetes.** Check `kubectl config current-context` names the cluster the user means. Create the namespace and
  one Secret `<app>-<env>` yourself, from a file, never `--from-literal` (it lands in shell history), holding every
  name under `secrets` and `POSTGRES_PASSWORD` (and `RABBITMQ_PASSWORD`) for what runs in the cluster. A deploy
  refuses before touching anything while a key is missing. `production` names an existing database with
  `"database": { "secret": ..., "key": ... }`. Without `registry`, images go to the local container runtime.
  kind is not supported: every Trax pod asks for a user namespace of its own (`hostUsers: false`), which a kind
  node cannot give, so no pod starts. On one machine use k3s in a virtual machine
  ([A zero-downtime deploy on k3s](https://traxsharp.net/docs/reference/a-zero-downtime-deploy-on-k3s)) or
  `"runtime": "podman"`. Nothing is exposed outside the cluster; reach the hub with
  `kubectl port-forward -n <namespace> service/hub 8080`.
- **EKS.** The host references `Trax.Effect.Configuration.Aws` and calls
  [`AddTraxAwsSecretsAsync`](https://traxsharp.net/docs/sdk-reference/configuration/add-trax-aws-secrets) before it
  is built; secrets are set with `trax deploy secret set`, as on ECS. The cluster needs the Pod Identity Agent
  add-on.
- **podman runtime.** The deploy starts nothing; it prints the `systemctl --user` commands that do, and `status`,
  `logs` and `destroy` do not reach it.

## Signing keys and broadcasting

Keys every process must share are secrets: list them under `secrets` so each service gets the same value.

- The broadcast signing key a host passes to `UseRabbitMq` and `UseRabbitMqInvalidation` (the config name is the
  app's own choice). Inside compose or a cluster the broker is reached by name over plain `amqp://`, which both
  refuse to a non-loopback host unless the app sets `AllowInsecureTransport`, or uses `amqps://`. Decide which with
  the user; `trax-broadcast-events` covers the rest.
- A runner's `SigningKey`: 32 or more random bytes, the same on the scheduler and the runner
  ([Runner authorization](https://traxsharp.net/docs/scheduler/runner-authorization)).

## Behind a load balancer, and the console

- A load balancer that ends TLS calls the host over HTTP. Set `Trax__Proxy__KnownNetworks` to its network's CIDR,
  or the host sees every request as `http` from one address
  ([Behind a load balancer](https://traxsharp.net/docs/reference/prepare-a-template-for-deployment#behind-a-load-balancer)).
  The AWS target sets it.
- The operations console is not mapped outside Development in the templates. A page load carries no API key or
  bearer token, so gating the page needs a cookie or OpenID Connect sign-in with `RequireRoles` or `RequirePolicy`
  (and `HostAuthenticates()` when the host's own scheme authorizes the GraphQL requests).
  `AllowAnonymousShell()` leaves the page open to anyone who can reach it; use it only behind a network gate the
  user has chosen ([Add the console to a host](https://traxsharp.net/docs/dashboard/add-the-console-to-a-host#3-choose-who-may-load-the-page)).
  Cookie sign-in needs data-protection keys stored somewhere that outlives the container.

## Known mistakes

- **Writing compose files, Dockerfiles or Kubernetes YAML by hand,** or copying the book's chapter 20 stack. The
  generated stack drops capabilities, binds loopback only and keeps passwords out of connection strings; a
  hand-written one usually does none of it, and `trax deploy` refuses to overwrite a `compose.yaml` it did not
  write.
- **`app.Run()` at the end of `Program.cs`.** The export and `--trax-migrate` refuse or time out. Use
  `await app.RunTraxAsync(args)`.
- **A second hub for availability.** Refused on every target. A second copy that restarted with no drain before
  it would fail the runs live on the first; the deploy's own roll overlaps two hubs only after draining. Scale
  workers.
- **Retrying a refused drain with `--force`** (or `TRAX_DRAIN_FORCE=true`) without asking. Let the work finish,
  cancel it, or raise `drainTimeout`; forcing is the user's call.
- **`MigrateAsync()` in `Program.cs`.** Every replica migrates at once. Use `MigrateOnDeploy<TContext>()`.
- **Secrets under `settings`,** or secret values in `trax.deploy.json`, `--from-literal` or a committed `.env`.
- **Expecting separate readiness and liveness probes on Kubernetes.** Both probe the first health endpoint
  mapped under its default name: with `/health/live` mapped before `/health/ready`, readiness is the liveness
  check too. Map first the check whose failure a restart fixes; a database check there restarts pods whenever
  the database is slow.
- **Deleting `egress` or `secrets` from a service** to get past a production refusal. Without them the service
  reaches any host and reads every secret. Give the list it needs; `[]` when it needs none.
- **A setting the host reads at startup, not listed.** The export fails with the host's own error about it.
- **Running `destroy` to "start clean"** without asking. It is the only command here that deletes data.

## Read next

- [Deploy a Trax app](https://traxsharp.net/docs/reference/deploy-a-trax-app) and
  [the CLI reference](https://traxsharp.net/docs/reference/cli#deployments-trax-deploy).
- [Run migrations outside startup](https://traxsharp.net/docs/effect/run-migrations-outside-startup).
- [Secure a GraphQL host](https://traxsharp.net/docs/security/secure-a-graphql-host#before-production).
- [19. Deploy](https://traxsharp.net/docs/book/deploy): the book deploys Shopfront by hand, then with
  `trax deploy`.
- A host that refuses to start and the cause is unclear: `trax-troubleshoot`.
