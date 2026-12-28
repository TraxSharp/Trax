export const SITE_URL = "https://traxsharp.net";

export const SITE_DESCRIPTION =
  "One description of your app, for the whole team. You write what your app does; Trax, an MIT set of .NET packages, handles who may call it, checks every request on the server before your code runs, and records every run. Behaviour can be written as plain-English features, and Trax derives the state machines, access rules, API and tests from them.";

/**
 * What llms.txt says after the site description: the vocabulary, and the packages an agent looks for first. Every
 * package it names is one the Packages page lists (tests/llms.test.ts), so a package that is renamed or removed
 * cannot stay here.
 */
export const LLMS_PREAMBLE =
  'Logic is written as typed pipelines ("trains") of single-purpose steps ("junctions") in which a failure short-circuits the rest. The NuGet packages build on each other, each adding one layer: Trax.Core (trains), Trax.Effect (run records and data providers), Trax.StateMachine (machines, and machines derived from features), Trax.Mediator (the train bus), Trax.Scheduler (jobs and the work queue) and Trax.Api.GraphQL (the API), with Trax.Api.Dashboard for the operations console and Trax.Cli for the `trax` tool. Every package is listed at ' +
  `${SITE_URL}/docs/reference/packages.`;
