using System.Text.Json.Nodes;

namespace Trax.Cli.Deploy.Aws;

internal static partial class AwsStack
{
    /// <summary>The runtime output naming the bucket production's load balancer writes its access logs to.</summary>
    public const string AccessLogBucketOutput = "AccessLogBucket";

    /// <summary>The foundation output naming the log group production's VPC flow logs go to.</summary>
    public const string FlowLogGroupOutput = "FlowLogGroup";

    /// <summary>How long the access logs and the flow logs are kept.</summary>
    public const int SecurityLogDays = 90;

    /// <summary>The prefix the load balancer writes its access logs under, before <c>AWSLogs/&lt;account&gt;/</c>.</summary>
    private const string AccessLogPrefix = "alb";

    /// <summary>
    /// Production's access-log bucket: private, encrypted with S3-managed keys (the only encryption Elastic Load
    /// Balancing writes to), reached over TLS alone, each object expiring after <see cref="SecurityLogDays"/>. Only
    /// Elastic Load Balancing's log delivery may write to it, only under this account's prefix, and only for a load
    /// balancer of this account and region. The bucket outlives the stack, so the logs of an environment survive its
    /// destroy; CloudFormation names it, so the next deploy creates another rather than colliding.
    /// </summary>
    private static void AddAccessLogBucket(JsonObject resources, JsonObject outputs, string stack)
    {
        var bucket = Resource(
            "AWS::S3::Bucket",
            new JsonObject
            {
                ["PublicAccessBlockConfiguration"] = new JsonObject
                {
                    ["BlockPublicAcls"] = true,
                    ["BlockPublicPolicy"] = true,
                    ["IgnorePublicAcls"] = true,
                    ["RestrictPublicBuckets"] = true,
                },
                ["OwnershipControls"] = new JsonObject
                {
                    ["Rules"] = new JsonArray(
                        new JsonObject { ["ObjectOwnership"] = "BucketOwnerEnforced" }
                    ),
                },
                ["BucketEncryption"] = new JsonObject
                {
                    ["ServerSideEncryptionConfiguration"] = new JsonArray(
                        new JsonObject
                        {
                            ["ServerSideEncryptionByDefault"] = new JsonObject
                            {
                                ["SSEAlgorithm"] = "AES256",
                            },
                        }
                    ),
                },
                ["LifecycleConfiguration"] = new JsonObject
                {
                    ["Rules"] = new JsonArray(
                        new JsonObject
                        {
                            ["Id"] = "expire",
                            ["Status"] = "Enabled",
                            ["ExpirationInDays"] = SecurityLogDays,
                        }
                    ),
                },
                ["Tags"] = NameTag($"{stack}-access-logs"),
            }
        );
        bucket["DeletionPolicy"] = "Retain";
        bucket["UpdateReplacePolicy"] = "Retain";
        resources["AccessLogBucket"] = bucket;
        resources["AccessLogBucketPolicy"] = AccessLogBucketPolicy();
        outputs[AccessLogBucketOutput] = Output(Ref("AccessLogBucket"));
    }

    /// <summary>
    /// Only Elastic Load Balancing's log delivery may write to the bucket, only under this account's prefix, and only
    /// for a load balancer of this account and region; nothing reaches it but over TLS.
    /// </summary>
    private static JsonObject AccessLogBucketPolicy()
    {
        var arn = GetAtt("AccessLogBucket", "Arn");
        return Resource(
            "AWS::S3::BucketPolicy",
            new JsonObject
            {
                ["Bucket"] = Ref("AccessLogBucket"),
                ["PolicyDocument"] = new JsonObject
                {
                    ["Version"] = "2012-10-17",
                    ["Statement"] = new JsonArray(
                        new JsonObject
                        {
                            ["Effect"] = "Allow",
                            ["Principal"] = new JsonObject
                            {
                                ["Service"] = "logdelivery.elasticloadbalancing.amazonaws.com",
                            },
                            ["Action"] = "s3:PutObject",
                            ["Resource"] = Sub(
                                $"${{AccessLogBucket.Arn}}/{AccessLogPrefix}/AWSLogs/${{AWS::AccountId}}/*"
                            ),
                            ["Condition"] = new JsonObject
                            {
                                ["ArnLike"] = new JsonObject
                                {
                                    ["aws:SourceArn"] = Sub(
                                        "arn:${AWS::Partition}:elasticloadbalancing:${AWS::Region}:"
                                            + "${AWS::AccountId}:loadbalancer/*"
                                    ),
                                },
                            },
                        },
                        new JsonObject
                        {
                            ["Effect"] = "Deny",
                            ["Principal"] = "*",
                            ["Action"] = "s3:*",
                            ["Resource"] = new JsonArray(
                                arn.DeepClone(),
                                Sub("${AccessLogBucket.Arn}/*")
                            ),
                            ["Condition"] = new JsonObject
                            {
                                ["Bool"] = new JsonObject { ["aws:SecureTransport"] = "false" },
                            },
                        }
                    ),
                },
            }
        );
    }

    /// <summary>The load balancer attributes that send its access logs to <c>AccessLogBucket</c>.</summary>
    private static IEnumerable<JsonNode> AccessLogAttributes() =>
        [
            Attribute("access_logs.s3.enabled", "true"),
            new JsonObject
            {
                ["Key"] = "access_logs.s3.bucket",
                ["Value"] = Ref("AccessLogBucket"),
            },
            Attribute("access_logs.s3.prefix", AccessLogPrefix),
        ];

    /// <summary>
    /// Production's VPC flow logs: every accepted and rejected flow in the VPC the foundation creates, to a log group
    /// kept <see cref="SecurityLogDays"/> days, written with a role only VPC Flow Logs may assume, and only for a flow
    /// log of this account in this region. The log group outlives the stack, as the access logs do.
    /// </summary>
    private static void AddFlowLog(JsonObject resources, JsonObject outputs, string stack)
    {
        var group = Resource(
            "AWS::Logs::LogGroup",
            new JsonObject { ["RetentionInDays"] = SecurityLogDays }
        );
        group["DeletionPolicy"] = "Retain";
        group["UpdateReplacePolicy"] = "Retain";
        resources["FlowLogGroup"] = group;
        resources["FlowLogRole"] = FlowLogRole(stack);
        resources["FlowLog"] = Resource(
            "AWS::EC2::FlowLog",
            new JsonObject
            {
                ["ResourceId"] = Ref("Vpc"),
                ["ResourceType"] = "VPC",
                ["TrafficType"] = "ALL",
                ["LogDestinationType"] = "cloud-watch-logs",
                ["LogGroupName"] = Ref("FlowLogGroup"),
                ["DeliverLogsPermissionArn"] = GetAtt("FlowLogRole", "Arn"),
                ["Tags"] = NameTag(stack),
            }
        );
        outputs[FlowLogGroupOutput] = Output(Ref("FlowLogGroup"));
    }

    /// <summary>
    /// The role VPC Flow Logs writes with: only it may assume it, only for a flow log of this account in this region
    /// (the confused-deputy conditions the VPC guide documents), and it may write only to the flow-log group.
    /// </summary>
    private static JsonObject FlowLogRole(string stack) =>
        Resource(
            "AWS::IAM::Role",
            new JsonObject
            {
                ["AssumeRolePolicyDocument"] = AssumedByFlowLogs(),
                ["Policies"] = new JsonArray(
                    new JsonObject
                    {
                        ["PolicyName"] = "write-the-flow-logs",
                        ["PolicyDocument"] = new JsonObject
                        {
                            ["Version"] = "2012-10-17",
                            ["Statement"] = new JsonArray(
                                new JsonObject
                                {
                                    ["Effect"] = "Allow",
                                    ["Action"] = new JsonArray(
                                        "logs:CreateLogGroup",
                                        "logs:CreateLogStream",
                                        "logs:PutLogEvents",
                                        "logs:DescribeLogStreams"
                                    ),
                                    ["Resource"] = GetAtt("FlowLogGroup", "Arn"),
                                },
                                new JsonObject
                                {
                                    ["Effect"] = "Allow",
                                    ["Action"] = new JsonArray("logs:DescribeLogGroups"),
                                    ["Resource"] = "*",
                                }
                            ),
                        },
                    }
                ),
                ["Tags"] = NameTag($"{stack}-flow-logs"),
            }
        );

    private static JsonObject AssumedByFlowLogs() =>
        new JsonObject
        {
            ["Version"] = "2012-10-17",
            ["Statement"] = new JsonArray(
                new JsonObject
                {
                    ["Effect"] = "Allow",
                    ["Principal"] = new JsonObject { ["Service"] = "vpc-flow-logs.amazonaws.com" },
                    ["Action"] = "sts:AssumeRole",
                    ["Condition"] = new JsonObject
                    {
                        ["StringEquals"] = new JsonObject
                        {
                            ["aws:SourceAccount"] = Ref("AWS::AccountId"),
                        },
                        ["ArnLike"] = new JsonObject
                        {
                            ["aws:SourceArn"] = Sub(
                                "arn:${AWS::Partition}:ec2:${AWS::Region}:${AWS::AccountId}:vpc-flow-log/*"
                            ),
                        },
                    },
                }
            ),
        };
}
