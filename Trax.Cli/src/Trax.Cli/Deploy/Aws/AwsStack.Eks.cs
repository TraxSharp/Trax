using System.Text.Json.Nodes;
using Trax.Core.Extensions;

namespace Trax.Cli.Deploy.Aws;

internal static partial class AwsStack
{
    /// <summary>The foundation output naming the role a kubernetes environment's pods assume through Pod Identity.</summary>
    public const string PodRoleOutput = "PodRoleArn";

    /// <summary>The foundation output naming the DNS name of a kubernetes environment's Secrets Manager endpoint.</summary>
    public const string SecretsManagerEndpointOutput = "SecretsManagerEndpoint";

    /// <summary>
    /// The foundation of a kubernetes environment on EKS: the same network, database and secrets an ECS runtime gets,
    /// and for the pods a role they assume through EKS Pod Identity, which may read only this environment's secrets,
    /// with one association per service account. The database admits the group the app's pods wear through Security
    /// Groups for Pods; <paramref name="nodeSecurityGroup"/>, given only for <c>"databaseAccess": "nodes"</c>, is
    /// admitted as well, and every pod on those nodes with it.
    /// </summary>
    public static JsonObject EksFoundation(
        DeployFile file,
        string environmentName,
        string ns,
        string? nodeSecurityGroup
    )
    {
        var env = file.Environment(environmentName);
        var aws = env.Eks.NotNull();
        var production = string.Equals(
            env.Profile,
            DeployEnvironment.Production,
            StringComparison.Ordinal
        );
        var foundation = new DeployEnvironment
        {
            Target = DeployEnvironment.Aws,
            Profile = env.Profile,
            Region = aws.Region,
            Network = aws.Network,
        };
        var template = Foundation(file, environmentName, foundation, production);
        var resources = template["Resources"].NotNull().AsObject();
        var outputs = template["Outputs"].NotNull().AsObject();
        var stack = file.StackName(environmentName);

        var cluster = aws.Cluster.NotNull();
        var shared = file.Services.Where(s => s.Value.Secrets is null).Select(s => s.Key).ToList();
        // The shared role, for every service that names no secrets of its own; with none left, no shared role.
        if (shared.Count > 0)
        {
            resources["PodRole"] = PodRole(file, stack, cluster, ns, shared, only: null);
            outputs[PodRoleOutput] = Output(GetAtt("PodRole", "Arn"));
        }
        AddSecretsManagerEndpoint(resources, outputs, stack);
        foreach (var (service, entry) in file.Services)
        {
            var role = entry.Secrets is null ? "PodRole" : $"{LogicalId(service)}PodRole";
            if (entry.Secrets is { } only)
                resources[role] = PodRole(file, stack, cluster, ns, [service], only);
            resources[$"{LogicalId(service)}PodIdentity"] = Resource(
                "AWS::EKS::PodIdentityAssociation",
                new JsonObject
                {
                    ["ClusterName"] = cluster,
                    ["Namespace"] = ns,
                    ["ServiceAccount"] = service,
                    ["RoleArn"] = GetAtt(role, "Arn"),
                }
            );
        }
        if (nodeSecurityGroup is not null)
            resources["DatabaseFromNodes"] = Resource(
                "AWS::EC2::SecurityGroupIngress",
                new JsonObject
                {
                    ["GroupId"] = Ref("DatabaseSecurityGroup"),
                    ["IpProtocol"] = "tcp",
                    ["FromPort"] = 5432,
                    ["ToPort"] = 5432,
                    ["SourceSecurityGroupId"] = nodeSecurityGroup,
                    ["Description"] = "Every pod on the cluster's nodes (databaseAccess: nodes)",
                }
            );
        return template;
    }

    /// <summary>
    /// An interface endpoint for Secrets Manager in the foundation's service subnets, which the pods read their secrets
    /// through. Secrets Manager's public addresses serve every account, so a pod held to an egress list that allowed
    /// them could reach any account's secrets with credentials of its own; the endpoint's policy lets only this
    /// account's principals read this account's secrets. Its own DNS name (the output) resolves to its private
    /// addresses alone, and the held pods are allowed that name. Private DNS stays off: it would send every workload in
    /// the VPC through this policy, and a VPC holds one such zone per service, so a second environment in the same VPC
    /// could not create its endpoint.
    /// </summary>
    private static void AddSecretsManagerEndpoint(
        JsonObject resources,
        JsonObject outputs,
        string stack
    )
    {
        var vpc = outputs["VpcId"].NotNull()["Value"].NotNull();
        var cidr = outputs["VpcCidr"].NotNull()["Value"].NotNull();
        var subnets = outputs["ServiceSubnets"].NotNull()["Value"].NotNull();
        var group = SecurityGroup(
            stack,
            vpc,
            "Secrets Manager endpoint",
            [Rule("-1", from: null, to: null, cidr: "127.0.0.1/32", description: "No egress")]
        );
        ((JsonObject)group["Properties"].NotNull())["SecurityGroupIngress"] = new JsonArray(
            Rule("tcp", 443, 443, cidr: cidr.GetValue<string>(), description: "The VPC")
        );
        resources["SecretsManagerEndpointSecurityGroup"] = group;
        resources["SecretsManagerEndpoint"] = Resource(
            "AWS::EC2::VPCEndpoint",
            new JsonObject
            {
                ["VpcEndpointType"] = "Interface",
                ["ServiceName"] = Sub("com.amazonaws.${AWS::Region}.secretsmanager"),
                ["VpcId"] = vpc.DeepClone(),
                ["SubnetIds"] = new JsonObject
                {
                    ["Fn::Split"] = new JsonArray(",", subnets.DeepClone()),
                },
                ["SecurityGroupIds"] = new JsonArray(Ref("SecretsManagerEndpointSecurityGroup")),
                ["PrivateDnsEnabled"] = false,
                ["PolicyDocument"] = ThisAccountsSecrets(),
            }
        );
        outputs[SecretsManagerEndpointOutput] = Output(EndpointName("SecretsManagerEndpoint"));
    }

    /// <summary>An endpoint policy that lets only this account's principals read this account's secrets.</summary>
    private static JsonObject ThisAccountsSecrets() =>
        new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = "*",
                    ["Action"] = new JsonArray("secretsmanager:GetSecretValue"),
                    ["Resource"] = Sub(
                        "arn:${AWS::Partition}:secretsmanager:${AWS::Region}:${AWS::AccountId}:secret:*"
                    ),
                    ["Condition"] = new JsonObject
                    {
                        ["StringEquals"] = new JsonObject
                        {
                            ["aws:PrincipalAccount"] = Ref("AWS::AccountId"),
                        },
                    },
                }
            ),
        };

    /// <summary>
    /// The regional DNS name of interface endpoint <paramref name="endpoint"/>. Each of its DNS entries is
    /// "&lt;hosted zone&gt;:&lt;name&gt;", the regional one first.
    /// </summary>
    private static JsonObject EndpointName(string endpoint) =>
        new()
        {
            ["Fn::Select"] = new JsonArray(
                1,
                new JsonObject
                {
                    ["Fn::Split"] = new JsonArray(
                        ":",
                        new JsonObject
                        {
                            ["Fn::Select"] = new JsonArray(0, GetAtt(endpoint, "DnsEntries")),
                        }
                    ),
                }
            ),
        };

    /// <summary>
    /// A role pods assume: trusted only by EKS Pod Identity, and only for <paramref name="serviceAccounts"/> in
    /// <paramref name="ns"/> on <paramref name="cluster"/>, which Pod Identity states in the session tags it sets on
    /// every assumption. It may read only the database's secret and, of the app's, <paramref name="only"/>, or every
    /// one of this environment's when that is null.
    /// </summary>
    private static JsonObject PodRole(
        DeployFile file,
        string stack,
        string cluster,
        string ns,
        IReadOnlyList<string> serviceAccounts,
        IReadOnlyList<string>? only
    )
    {
        var secrets = new JsonArray(Ref("DatabaseSecret"));
        foreach (var arn in AppSecretArns(file, stack, only))
            secrets.Add(arn);
        return Resource(
            "AWS::IAM::Role",
            new JsonObject
            {
                ["AssumeRolePolicyDocument"] = new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(
                        new JsonObject
                        {
                            ["Effect"] = "Allow",
                            ["Principal"] = new JsonObject
                            {
                                ["Service"] = "pods.eks.amazonaws.com",
                            },
                            ["Action"] = new JsonArray("sts:AssumeRole", "sts:TagSession"),
                            ["Condition"] = new JsonObject
                            {
                                ["StringEquals"] = new JsonObject
                                {
                                    ["aws:RequestTag/eks-cluster-arn"] = Sub(
                                        $"arn:${{AWS::Partition}}:eks:${{AWS::Region}}:${{AWS::AccountId}}:cluster/{cluster}"
                                    ),
                                    ["aws:RequestTag/kubernetes-namespace"] = ns,
                                    ["aws:RequestTag/kubernetes-service-account"] = new JsonArray([
                                        .. serviceAccounts.Select(a => (JsonNode)a),
                                    ]),
                                },
                            },
                        }
                    ),
                },
                ["Policies"] = new JsonArray(
                    new JsonObject
                    {
                        ["PolicyName"] = "read-the-environments-secrets",
                        ["PolicyDocument"] = new JsonObject
                        {
                            ["Version"] = "2012-10-17",
                            ["Statement"] = new JsonArray(
                                new JsonObject
                                {
                                    ["Effect"] = "Allow",
                                    ["Action"] = new JsonArray("secretsmanager:GetSecretValue"),
                                    ["Resource"] = secrets,
                                }
                            ),
                        },
                    }
                ),
                ["Tags"] = NameTag(
                    only is null ? $"{stack}-pods" : $"{stack}-{serviceAccounts[0]}-pods"
                ),
            }
        );
    }
}
