---
authors: [Theauxm]
areas: [platform]
status: accepted
---

# Deploy hardening that could stop a running app is opt-in, and production's security logs outlive it

`trax deploy` updates stacks and clusters that are already serving, so every protection it adds has to be one AWS
documents as safe to apply in place, to stacks whose users and services it cannot see. Where a protection could lock
users out or stop a task from starting, the deploy file opts in to it; where it only records, it is on in production
and kept after a destroy.

## Status

**Accepted.**

## What it decided

- **Required MFA is `"mfa": "required"` on the auth block, not the default.** Cognito changes `MfaConfiguration`
  from OPTIONAL to ON in place, and a user with no authenticator then gets the `MFA_SETUP` challenge at their next
  sign-in. Managed login and Amplify's `signIn` handle it, but trax configures no sign-in page (the app client allows
  SRP and refresh only, and the operations console takes a pasted token), so whether an app's own sign-in handles it
  is not something a deploy can check. Defaulting to ON would lock every user of such an app out on its next deploy.
  Adaptive authentication, the other documented route, needs the Plus tier and MFA optional, which is a cost and a
  choice for the app, not a default.
- **Secrets are scoped per service only when a service names its `secrets`.** Without it a service gets every secret,
  as before: the file cannot tell which service reads which, and guessing would start a service without a key it
  reads at start. With it, the service gets its own ECS execution role or EKS pod role allowed only those, and a file
  where no service names any keeps one shared role, so the template does not churn.
- **The ECS execution role's trust policy carries no condition.** ECS documents `aws:SourceAccount` and
  `aws:SourceArn` for the task role, and the task roles carry them; for the execution role it documents a plain
  trust policy and no conditions, and a role ECS cannot assume stops every task at start, with no rollback for a
  service already running on the old task definition. The Pod Identity roles take the session tags EKS documents
  (cluster, namespace, service account), not `aws:SourceAccount`, which EKS does not document for Pod Identity.
- **Production's access logs and flow logs are kept when the environment is destroyed.** The bucket and the log
  group are `Retain`, unnamed so a redeploy creates new ones, and expire their entries after 90 days. A destroy is
  often what follows an incident, and the logs are what the investigation needs; `--delete-data` does not touch
  them either, and `destroy` names them so they can be removed by hand.

## Considered options

**MFA ON by default for new pools only.** Rejected: the same app's sign-in has to handle `MFA_SETUP` either way, and
two environments of one app would behave differently by when they were first deployed.

**Deriving each service's secrets from its host's export.** Rejected for now: a host does not report which
configuration keys it reads, and a wrong guess fails at start.

**Deleting the logs with the stack, or with `--delete-data`.** Rejected: emptying a bucket needs S3 calls trax does
not otherwise make, and losing the logs of a destroyed environment is the worse failure.

## Exemplars

- `AwsStackHardeningTests` pins MFA optional unless required, the task role's conditions and the execution role's
  plain trust, and the retained, expiring log bucket and flow-log group.
- `DeployScopedSecretsTests` pins one shared role without scoping, a role per service with it, and the Pod Identity
  trust conditions.
- [CLI](/docs/reference/cli#--target-aws) and [Deployment security](/docs/security/deployment-security) state it for
  users.

Not covered: a real deploy on AWS; the templates are checked against the CloudFormation and service documentation.

## Changelog

- **2026-12-04**: Recorded.
