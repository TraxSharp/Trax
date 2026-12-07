---
title: Deploy permissions
description: "The AWS permissions and Kubernetes RBAC the identity running trax deploy needs, per target: ECS, Kubernetes on EKS, and any other cluster."
type: reference
area: tooling
nav_order: 8
source:
  - Trax.Cli/src/Trax.Cli/Deploy/Aws/AwsDeployClient.cs
  - Trax.Cli/src/Trax.Cli/Deploy/Aws/AwsStack.cs
  - Trax.Cli/src/Trax.Cli/Deploy/Aws/AwsStack.Eks.cs
  - Trax.Cli/src/Trax.Cli/Deploy/Aws/AwsStack.Logs.cs
  - Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/EksClient.cs
  - Trax.Cli/src/Trax.Cli/Deploy/Kubernetes/KubernetesDeployClient.cs
---

# Deploy permissions

What the identity that runs `trax deploy` must be allowed to do, per target. The compose target and the kubernetes
target's `podman` runtime reach no cloud and no cluster API, and need neither.

trax uses the credentials it is given and asks for nothing more: the standard AWS credential chain, and the current
kubeconfig context. It passes no role to CloudFormation, so CloudFormation creates and deletes every resource in a
stack with the deploying identity's own permissions.

The AWS lists below are derived from the resources trax's templates declare and the calls the CLI makes. They are a
starting point to write a policy from, not a minimal least-privilege policy: the IAM actions CloudFormation needs for
each resource type are that type's, listed by its handlers
(`aws cloudformation describe-type --type RESOURCE --type-name AWS::RDS::DBInstance`), and change as AWS changes them.
The Kubernetes RBAC is exact for the calls trax makes.

## AWS (ECS)

An environment with `"target": "aws"` is two stacks, `<app>-<env>-base` (the foundation) and `<app>-<env>` (the
runtime). Names below use `<stack>` for `<app>-<env>`.

### Calls trax makes itself

| Service | Actions | On | When |
|---|---|---|---|
| STS | `GetCallerIdentity` | (needs no permission) | Every deploy, for the account id. |
| CloudFormation | `DescribeStacks`, `DescribeStackEvents`, `CreateChangeSet`, `DescribeChangeSet`, `ExecuteChangeSet`, `DeleteChangeSet`, `DeleteStack` | `<stack>` and `<stack>-base` | `plan` reads, deploy writes, `status` and `destroy`. Change sets ask for `CAPABILITY_IAM`. |
| ECR | `DescribeRepositories`, `CreateRepository`, `TagResource` | `trax/<stack>/*` | Each deploy, once per service. A repository is created immutable, with scan on push. |
| ECR | `GetAuthorizationToken` | `*` | Each deploy, to push. |
| ECR | `BatchCheckLayerAvailability`, `InitiateLayerUpload`, `UploadLayerPart`, `CompleteLayerUpload`, `PutImage`, `BatchGetImage` | `trax/<stack>/*` | The image push `dotnet publish -t:PublishContainer` makes. |
| ECR | `DeleteRepository` | `trax/<stack>/*` | `destroy --delete-data`, with its images. |
| ECS | `RunTask`, `DescribeTasks` | the migrate task definition, `<stack>-migrate` | The migration, the drain and the resume. |
| IAM | `PassRole` | the stack's task execution and task roles | `RunTask`, and CloudFormation registering the task definitions. |
| ECS | `DescribeServices` | the stack's services | `status`. |
| CloudWatch Logs | `FilterLogEvents` | `/trax/<stack>/*` | `logs`, and the end of a failed migrate or drain task's log. |
| Secrets Manager | `ListSecrets` | `*` | Each deploy (every listed secret must have a value), `secret list`. |
| Secrets Manager | `CreateSecret`, `PutSecretValue`, `RestoreSecret`, `TagResource` | `<stack>/app/*` | `secret set`. |
| Secrets Manager | `DeleteSecret` | `<stack>/app/*` | `destroy --delete-data`. |
| Secrets Manager | `GetSecretValue` | `<stack>/database-*` | CloudFormation resolving the database password into the instance. |
| Secrets Manager | `GetSecretValue` | the runtime's origin secret (CloudFormation names it) | A `try` environment: CloudFormation resolving CloudFront's origin header into the distribution and the listener rule. |
| SSM Parameter Store | `GetParameter`, `PutParameter`, `AddTagsToResource`, `DeleteParameter` | `/<stack>/user-pool` | A production environment with Cognito: `destroy` records the pool it keeps, the next deploy reads it, `--delete-data` deletes it. |
| Cognito | `DescribeUserPool`, `UpdateUserPool`, `DeleteUserPool` | the environment's user pool | `destroy`: counts its users, and with `--delete-data` turns off its deletion protection and deletes it. |
| EC2 | `DescribeManagedPrefixLists` | `*` | A `try` environment: the CloudFront origin-facing prefix list its load balancer admits. |
| EC2 | `DescribeNetworkInterfaces` | `*` | `destroy`: refuses while the foundation's network holds an interface trax did not create. |

### Resources CloudFormation creates for you

The deploying identity needs create, update, delete, describe and tag permissions for each of these resource types.

| Stack | Resource types | When |
|---|---|---|
| Foundation | `AWS::EC2::VPC`, `Subnet`, `InternetGateway`, `VPCGatewayAttachment`, `RouteTable`, `Route`, `SubnetRouteTableAssociation` | No `network` given. |
| Foundation | `AWS::EC2::EIP`, `AWS::EC2::NatGateway` | No `network`, `production` profile. |
| Foundation | `AWS::EC2::FlowLog` (`ec2:CreateFlowLogs`, `DescribeFlowLogs`, `DeleteFlowLogs`), `AWS::Logs::LogGroup` (kept on delete, 90 days), and `AWS::IAM::Role` for VPC Flow Logs, with `iam:PassRole` on it | No `network`, `production` profile: the VPC's flow logs. |
| Foundation | `AWS::EC2::SecurityGroup`, `SecurityGroupIngress`, `SecurityGroupEgress` | Always. |
| Foundation | `AWS::SecretsManager::Secret` (`<stack>/database`), `AWS::RDS::DBSubnetGroup`, `AWS::RDS::DBInstance` | No `databaseSecretArn`. `destroy` updates the stack to turn off a production database's deletion protection first. |
| Foundation | `AWS::Cognito::UserPool`, `UserPoolClient`, `UserPoolGroup` | `"auth": { "kind": "cognito" }`. |
| Runtime | `AWS::EC2::SecurityGroup`, `SecurityGroupIngress`, `SecurityGroupEgress` | Always. |
| Runtime | `AWS::ElasticLoadBalancingV2::LoadBalancer`, `TargetGroup`, `Listener` | A service serves the API. Production's HTTPS listener sets its HSTS header as a listener attribute (`elasticloadbalancing:ModifyListenerAttributes`, `DescribeListenerAttributes`). |
| Runtime | `AWS::S3::Bucket`, `AWS::S3::BucketPolicy`: `s3:CreateBucket`, `PutBucketPolicy`, `PutBucketPublicAccessBlock`, `PutEncryptionConfiguration`, `PutLifecycleConfiguration`, `PutBucketOwnershipControls`, `PutBucketTagging` and their `Get` counterparts | `production` with a service serving the API: the load balancer's access-log bucket, kept on delete. Emptying and deleting it afterwards is yours (`s3:ListBucket`, `DeleteObject`, `DeleteBucket`). |
| Runtime | `AWS::SecretsManager::Secret`, `AWS::ElasticLoadBalancingV2::ListenerRule` | `try` with a service serving the API: CloudFront's origin header, and the rule forwarding only requests that carry it. |
| Runtime | `AWS::CertificateManager::Certificate` | `production`. |
| Runtime | `AWS::Route53::RecordSet` | `production` with `hostedZoneId`. |
| Runtime | `AWS::CloudFront::Distribution` | `try`. |
| Runtime | `AWS::ECS::Cluster`, `TaskDefinition`, `Service` | Always. |
| Runtime | `AWS::IAM::Role`: the task execution role (the managed `AmazonECSTaskExecutionRolePolicy` and an inline policy reading the stack's secrets), one execution role per task whose service names its `secrets` (reading only those), and one task role per task with no permissions | Always. |
| Runtime | `AWS::Logs::LogGroup` (`/trax/<stack>/<service>`, 30 days) | Always. |

CloudFormation names the roles `<stack>-<logical id>-<suffix>`, so `arn:aws:iam::<account>:role/<stack>-*` covers them
(and `iam:PassRole` on them), unless a long stack name makes CloudFormation shorten it. An account where ECS, Elastic
Load Balancing or RDS has never been used also needs `iam:CreateServiceLinkedRole` once, for the service-linked role
each creates on first use.

## Kubernetes on EKS

A kubernetes environment with an `aws` block needs both: AWS permissions for the foundation, the images and the
secrets, and Kubernetes RBAC for the namespace ([below](#kubernetes-rbac)).

The calls trax makes itself are the ECS target's, less ECS, CloudWatch Logs, SSM, Cognito and the prefix list, plus:

| Service | Actions | On | When |
|---|---|---|---|
| EKS | `DescribeCluster` | the cluster named in `aws.cluster` | Each deploy: the cluster must be `ACTIVE`, the kubeconfig context its, its VPC the one named. |

The foundation, `<stack>-base`, is the ECS foundation without Cognito, plus:

| Resource types | What for |
|---|---|
| `AWS::IAM::Role` | The role the pods assume through Pod Identity, allowed `secretsmanager:GetSecretValue` on the database's secret and `<stack>/app/*`, and one per service that names its `secrets`, allowed only those. Needs `iam:PassRole` on each. |
| `AWS::EKS::PodIdentityAssociation` | One per service account, binding it to that role. |
| `AWS::EC2::VPCEndpoint`, with its own `AWS::EC2::SecurityGroup` | The interface endpoint for Secrets Manager the pods read through. |
| `AWS::EC2::SecurityGroupIngress` | With `"databaseAccess": "nodes"`: the database admitting the cluster's security group. |

The identity must also be able to sign in to the cluster: an EKS access entry, or an `aws-auth` mapping on an older
cluster, that grants it the RBAC below. What the cluster itself needs (the Pod Identity Agent add-on, the VPC CNI with
`ENABLE_POD_ENI` under `"databaseAccess": "pods"`, nodes that may pull from the environment's ECR repositories) is
the cluster's own configuration, not the deploying identity's.

## Kubernetes RBAC

On any cluster, EKS included, trax talks to the API server as the current kubeconfig context's user. It applies
objects server-side (field manager `trax`), which needs `create` for an object that does not exist yet and `patch`
for one that does.

Cluster-scoped:

| API group | Resource | Verbs | What for |
|---|---|---|---|
| (core) | `namespaces` | `get`, `create` | Reading the namespace's labels, and creating it when it does not exist. Without `create`, make the namespace yourself first. |
| `admissionregistration.k8s.io` | `validatingadmissionpolicies`, `validatingadmissionpolicybindings` | `get`, `create`, `patch`, `delete` | `trax-egress-<namespace>`, when a service names `egress`. |

In the app's namespace:

| API group | Resource | Verbs | What for |
|---|---|---|---|
| (core) | `secrets` | `get` | The app's Secret `<app>-<env>` and the database's, checked for every key before anything is applied. |
| (core) | `secrets` | `create`, `patch`, `delete` | `<app>-<env>-tailnet`, the proxy secret a tailnet exposure writes each deploy and `destroy` deletes. |
| (core) | `services`, `configmaps` | `list`, `create`, `patch`, `delete` | The hubs' Services, Postgres's and RabbitMQ's in `try`, the tailnet edge and its listeners. |
| (core) | `serviceaccounts` | `list`, `create`, `patch`, `delete` | On EKS, one per service, for Pod Identity. |
| (core) | `pods` | `list` | Following Jobs and rollouts, `status`, and finding a pod that cannot start. |
| (core) | `pods/log` | `get` | `logs`, and the end of a failed Job's log. |
| (core) | `events` | `list` | Why a pod cannot be scheduled or started. |
| (core) | `persistentvolumeclaims` | `list`, `delete` | `destroy --delete-data`, the in-cluster database's volume. |
| `apps` | `deployments` | `get`, `list`, `create`, `patch`, `delete` | Each service, the tailnet edge and listeners, RabbitMQ in `try`; `delete` for a rollback of one this deploy created, and `destroy`. |
| `apps` | `deployments/status` | `get` | Waiting for a rollout. |
| `apps` | `statefulsets` | `list`, `create`, `patch`, `delete` | Postgres in `try`. |
| `apps` | `statefulsets/status` | `get` | Waiting for Postgres. |
| `apps` | `replicasets` | `list` | Reading a rollout's progress. |
| `batch` | `jobs` | `list`, `create`, `delete` | The migrate, drain, resume and tailnet probe Jobs. |
| `batch` | `jobs/status` | `get` | Waiting for a Job. |
| `networking.k8s.io` | `networkpolicies` | `list`, `create`, `patch`, `delete` | `<app>-deny`, `<app>-within`, and the tailnet policies. |
| `networking.k8s.io` | `ingresses` | `list`, `create`, `patch`, `delete` | The tailnet Ingress. |
| `vpcresources.k8s.aws` | `securitygrouppolicies` | `list`, `create`, `patch`, `delete` | On EKS with `"databaseAccess": "pods"`. |

As a Role and a ClusterRole to bind the deploying user to:

```yaml
apiVersion: rbac.authorization.k8s.io/v1
kind: ClusterRole
metadata:
  name: trax-deploy
rules:
  - apiGroups: [""]
    resources: [namespaces]
    verbs: [get, create]
  - apiGroups: [admissionregistration.k8s.io]
    resources: [validatingadmissionpolicies, validatingadmissionpolicybindings]
    verbs: [get, create, patch, delete]
---
apiVersion: rbac.authorization.k8s.io/v1
kind: Role
metadata:
  name: trax-deploy
  namespace: orders-staging
rules:
  - apiGroups: [""]
    resources: [secrets]
    verbs: [get, create, patch, delete]
  - apiGroups: [""]
    resources: [services, configmaps, serviceaccounts]
    verbs: [list, create, patch, delete]
  - apiGroups: [""]
    resources: [pods, events]
    verbs: [list]
  - apiGroups: [""]
    resources: [pods/log]
    verbs: [get]
  - apiGroups: [""]
    resources: [persistentvolumeclaims]
    verbs: [list, delete]
  - apiGroups: [apps]
    resources: [deployments]
    verbs: [get, list, create, patch, delete]
  - apiGroups: [apps]
    resources: [statefulsets]
    verbs: [list, create, patch, delete]
  - apiGroups: [apps]
    resources: [deployments/status, statefulsets/status]
    verbs: [get]
  - apiGroups: [apps]
    resources: [replicasets]
    verbs: [list]
  - apiGroups: [batch]
    resources: [jobs]
    verbs: [list, create, delete]
  - apiGroups: [batch]
    resources: [jobs/status]
    verbs: [get]
  - apiGroups: [networking.k8s.io]
    resources: [networkpolicies, ingresses]
    verbs: [list, create, patch, delete]
  - apiGroups: [vpcresources.k8s.aws]
    resources: [securitygrouppolicies]
    verbs: [list, create, patch, delete]
```

The ClusterRole is needed only to create the namespace and, with `egress`, the admission policy. A Role in a
namespace cannot be granted before the namespace exists, so with the Role alone create the namespace first. `get` on
`secrets` returns their values; a Role scoped by `resourceNames` to `<app>-<env>`, the database's Secret and
`<app>-<env>-tailnet` narrows it, at the cost of naming each.

Pushing images to a `registry` uses the login docker or podman holds for it, not the cluster.

## SDK Reference

> [DeployManifest](/docs/sdk-reference/configuration/deploy-manifest) | [AddTraxAwsSecretsAsync](/docs/sdk-reference/configuration/add-trax-aws-secrets)
