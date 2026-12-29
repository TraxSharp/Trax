using System.Text.Json.Nodes;
using AwesomeAssertions;
using Trax.Cli.Deploy;
using Trax.Cli.Deploy.Aws;
using Trax.Core.Extensions;

namespace Trax.Cli.Tests.UnitTests;

/// <summary>
/// What the AWS stacks add beyond the network rules <see cref="AwsStackTemplateTests"/> holds: production's HSTS
/// header, its load balancer's access logs and its VPC's flow logs, the confused-deputy conditions on the roles AWS
/// services assume, the opt-in required MFA, an existing database reached at its own range, and try's load balancer
/// forwarding only what carries CloudFront's origin header.
/// <para>Enforces <c>docs/adr/0008-deploy-hardening-never-stops-a-running-app.md</c>.</para>
/// </summary>
[Property("adr", "docs/adr/0008-deploy-hardening-never-stops-a-running-app.md")]
public class AwsStackHardeningTests
{
    private const string Adr =
        "see cli/0008 (docs/adr/0008-deploy-hardening-never-stops-a-running-app.md)";

    private static AwsTemplates Templates(DeployFile? file = null) =>
        AwsStackTemplateTests.Templates(file);

    private static AwsTemplates Try() =>
        Templates(AwsStackTemplateTests.File_(DeployEnvironment.Try));

    private static JsonObject Resource(JsonObject template, string id) =>
        (JsonObject)template["Resources"].NotNull()[id].NotNull();

    private static JsonObject Properties(JsonObject template, string id) =>
        (JsonObject)Resource(template, id)["Properties"].NotNull();

    private static bool Has(JsonObject template, string id) =>
        ((JsonObject)template["Resources"].NotNull()).ContainsKey(id);

    private static Dictionary<string, JsonNode?> Attributes(JsonObject properties, string key) =>
        properties[key]
            .NotNull()
            .AsArray()
            .ToDictionary(
                a => a.NotNull()["Key"].NotNull().GetValue<string>(),
                a => a.NotNull()["Value"],
                StringComparer.Ordinal
            );

    [Test]
    public void Production_https_sets_strict_transport_security_for_a_year_with_subdomains()
    {
        var listener = Properties(Templates().Runtime, "HttpsListener");

        Attributes(listener, "ListenerAttributes")[
            "routing.http.response.strict_transport_security.header_value"
        ]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("max-age=31536000; includeSubDomains");
    }

    [Test]
    public void Production_load_balancer_logs_every_request_to_a_private_encrypted_bucket_it_keeps()
    {
        var runtime = Templates().Runtime;

        var attributes = Attributes(Properties(runtime, "LoadBalancer"), "LoadBalancerAttributes");
        attributes["access_logs.s3.enabled"].NotNull().GetValue<string>().Should().Be("true");
        attributes["access_logs.s3.bucket"]
            .NotNull()["Ref"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("AccessLogBucket");
        attributes["access_logs.s3.prefix"].NotNull().GetValue<string>().Should().Be("alb");
        Resource(runtime, "LoadBalancer")["DependsOn"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("AccessLogBucketPolicy");

        var bucket = Resource(runtime, "AccessLogBucket");
        bucket["DeletionPolicy"].NotNull().GetValue<string>().Should().Be("Retain", Adr);
        var properties = (JsonObject)bucket["Properties"].NotNull();
        foreach (
            var block in new[]
            {
                "BlockPublicAcls",
                "BlockPublicPolicy",
                "IgnorePublicAcls",
                "RestrictPublicBuckets",
            }
        )
            properties["PublicAccessBlockConfiguration"]
                .NotNull()[block]
                .NotNull()
                .GetValue<bool>()
                .Should()
                .BeTrue();
        properties["BucketEncryption"]
            .NotNull()["ServerSideEncryptionConfiguration"]
            .NotNull()[0]
            .NotNull()["ServerSideEncryptionByDefault"]
            .NotNull()["SSEAlgorithm"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("AES256");
        properties["LifecycleConfiguration"]
            .NotNull()["Rules"]
            .NotNull()[0]
            .NotNull()["ExpirationInDays"]
            .NotNull()
            .GetValue<int>()
            .Should()
            .Be(AwsStack.SecurityLogDays);
        runtime["Outputs"].NotNull().AsObject().Should().ContainKey(AwsStack.AccessLogBucketOutput);
    }

    [Test]
    public void The_access_log_bucket_admits_only_elb_log_delivery_for_this_account_and_only_over_tls()
    {
        var statements = Properties(Templates().Runtime, "AccessLogBucketPolicy")["PolicyDocument"]
            .NotNull()["Statement"]
            .NotNull()
            .AsArray();

        var allow = statements
            .Single(s =>
                string.Equals(
                    s.NotNull()["Effect"].NotNull().GetValue<string>(),
                    "Allow",
                    StringComparison.Ordinal
                )
            )
            .NotNull();
        allow["Principal"]
            .NotNull()["Service"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("logdelivery.elasticloadbalancing.amazonaws.com");
        allow["Action"].NotNull().GetValue<string>().Should().Be("s3:PutObject");
        allow["Resource"]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("${AccessLogBucket.Arn}/alb/AWSLogs/${AWS::AccountId}/*");
        allow["Condition"]
            .NotNull()["ArnLike"]
            .NotNull()["aws:SourceArn"]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be(
                "arn:${AWS::Partition}:elasticloadbalancing:${AWS::Region}:${AWS::AccountId}:loadbalancer/*"
            );

        var deny = statements
            .Single(s =>
                string.Equals(
                    s.NotNull()["Effect"].NotNull().GetValue<string>(),
                    "Deny",
                    StringComparison.Ordinal
                )
            )
            .NotNull();
        deny["Condition"]
            .NotNull()["Bool"]
            .NotNull()["aws:SecureTransport"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("false");
    }

    [Test]
    public void Production_vpc_flow_logs_go_to_a_kept_log_group_with_a_role_only_flow_logs_of_this_account_assume()
    {
        var foundation = Templates().Foundation;

        var flowLog = Properties(foundation, "FlowLog");
        flowLog["ResourceType"].NotNull().GetValue<string>().Should().Be("VPC");
        flowLog["ResourceId"].NotNull()["Ref"].NotNull().GetValue<string>().Should().Be("Vpc");
        flowLog["TrafficType"].NotNull().GetValue<string>().Should().Be("ALL");
        flowLog["LogDestinationType"].NotNull().GetValue<string>().Should().Be("cloud-watch-logs");

        var group = Resource(foundation, "FlowLogGroup");
        group["DeletionPolicy"].NotNull().GetValue<string>().Should().Be("Retain", Adr);
        group["Properties"]
            .NotNull()["RetentionInDays"]
            .NotNull()
            .GetValue<int>()
            .Should()
            .Be(AwsStack.SecurityLogDays);

        var trust = Properties(foundation, "FlowLogRole")["AssumeRolePolicyDocument"]
            .NotNull()["Statement"]
            .NotNull()[0]
            .NotNull();
        trust["Principal"]
            .NotNull()["Service"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("vpc-flow-logs.amazonaws.com");
        trust["Condition"]
            .NotNull()["StringEquals"]
            .NotNull()["aws:SourceAccount"]
            .NotNull()["Ref"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("AWS::AccountId");
        trust["Condition"]
            .NotNull()["ArnLike"]
            .NotNull()["aws:SourceArn"]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .EndWith(":vpc-flow-log/*");
    }

    [Test]
    public void Try_and_a_given_network_get_no_flow_logs_and_try_no_access_logs()
    {
        var @try = Try();
        Has(@try.Foundation, "FlowLog").Should().BeFalse();
        Has(@try.Runtime, "AccessLogBucket").Should().BeFalse();
        Attributes(Properties(@try.Runtime, "LoadBalancer"), "LoadBalancerAttributes")
            .Should()
            .NotContainKey("access_logs.s3.enabled");

        var file = AwsStackTemplateTests.File_();
        file.Environments["production"].Network = new DeployNetwork
        {
            VpcId = "vpc-1",
            Cidr = "10.1.0.0/16",
            PublicSubnets = ["subnet-a", "subnet-b"],
            PrivateSubnets = ["subnet-c", "subnet-d"],
        };
        Has(Templates(file).Foundation, "FlowLog").Should().BeFalse();
    }

    [Test]
    public void A_task_role_is_assumed_only_by_ecs_for_this_account_and_the_execution_role_keeps_its_documented_trust()
    {
        // The shared execution role exists only while a service names no secrets, which production refuses.
        var runtime = Try().Runtime;

        var trust = Properties(runtime, "HubTaskRole")["AssumeRolePolicyDocument"]
            .NotNull()["Statement"]
            .NotNull()[0]
            .NotNull();
        trust["Condition"]
            .NotNull()["StringEquals"]
            .NotNull()["aws:SourceAccount"]
            .NotNull()["Ref"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("AWS::AccountId");
        trust["Condition"]
            .NotNull()["ArnLike"]
            .NotNull()["aws:SourceArn"]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("arn:${AWS::Partition}:ecs:${AWS::Region}:${AWS::AccountId}:*");

        Properties(runtime, "TaskExecutionRole")["AssumeRolePolicyDocument"]
            .NotNull()["Statement"]
            .NotNull()[0]
            .NotNull()
            .AsObject()
            .Should()
            .NotContainKey("Condition", Adr);
    }

    [Test]
    public void The_user_pool_keeps_mfa_optional_unless_the_file_requires_it()
    {
        Properties(Templates().Foundation, "UserPool")["MfaConfiguration"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("OPTIONAL", Adr);

        var file = AwsStackTemplateTests.File_();
        file.Environments["production"].Auth = new DeployAuth { Mfa = DeployAuth.MfaRequired };
        Properties(Templates(file).Foundation, "UserPool")["MfaConfiguration"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("ON");

        file.Environments["production"].Auth = new DeployAuth { Mfa = "sometimes" };
        var act = () => file.Environment("production");
        act.Should().Throw<InvalidOperationException>().WithMessage("*mfa 'sometimes'*");
    }

    private static DeployFile ExistingDatabase(string? cidr)
    {
        var file = AwsStackTemplateTests.File_();
        file.Environments["production"].DatabaseSecretArn =
            "arn:aws:secretsmanager:us-west-2:123:secret:orders-db";
        file.Environments["production"].DatabaseCidr = cidr;
        return file;
    }

    private static string DatabaseEgress(DeployFile file) =>
        Properties(Templates(file).Foundation, "DatabaseClientSecurityGroup")["SecurityGroupEgress"]
            .NotNull()[0]
            .NotNull()["CidrIp"]
            .NotNull()
            .GetValue<string>();

    [Test]
    public void An_existing_database_is_reached_only_at_its_range_when_the_file_names_it()
    {
        DatabaseEgress(ExistingDatabase("10.20.0.0/24")).Should().Be("10.20.0.0/24");
        DatabaseEgress(ExistingDatabase(cidr: null)).Should().Be("0.0.0.0/0");
    }

    [TestCase("10.20.0.0", "*not an IPv4 address range*")]
    [TestCase("not-a-range", "*not an IPv4 address range*")]
    [TestCase("fd00::/8", "*not an IPv4 address range*")]
    [TestCase("0.0.0.0/0", "*every address*")]
    public void A_database_range_that_narrows_nothing_is_refused(string cidr, string message)
    {
        var act = () => ExistingDatabase(cidr).Environment("production");

        act.Should().Throw<InvalidOperationException>().WithMessage(message);
    }

    [Test]
    public void A_database_range_without_an_existing_database_is_refused()
    {
        var file = AwsStackTemplateTests.File_();
        file.Environments["production"].DatabaseCidr = "10.20.0.0/24";

        var act = () => file.Environment("production");

        act.Should().Throw<InvalidOperationException>().WithMessage("*databaseSecretArn*");
    }

    [Test]
    public void Try_forwards_only_requests_carrying_the_origin_header_cloudfront_sends()
    {
        var runtime = Try().Runtime;

        Properties(runtime, "OriginSecret")["GenerateSecretString"]
            .NotNull()["ExcludePunctuation"]
            .NotNull()
            .GetValue<bool>()
            .Should()
            .BeTrue();
        const string value = "{{resolve:secretsmanager:${OriginSecret}:SecretString:value}}";

        var deny = Properties(runtime, "HttpListener")["DefaultActions"].NotNull()[0].NotNull();
        deny["Type"].NotNull().GetValue<string>().Should().Be("fixed-response");
        deny["FixedResponseConfig"]
            .NotNull()["StatusCode"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("403");

        var rule = Properties(runtime, "FromCloudFront");
        var header = rule["Conditions"].NotNull()[0].NotNull()["HttpHeaderConfig"].NotNull();
        header["HttpHeaderName"].NotNull().GetValue<string>().Should().Be(AwsStack.OriginHeader);
        header["Values"]
            .NotNull()[0]
            .NotNull()["Fn::Sub"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be(value);
        rule["Actions"]
            .NotNull()[0]
            .NotNull()["Type"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("forward");

        var origin = Properties(runtime, "Distribution")["DistributionConfig"]
            .NotNull()["Origins"]
            .NotNull()[0]
            .NotNull();
        origin["CustomOriginConfig"]
            .NotNull()["OriginProtocolPolicy"]
            .NotNull()
            .GetValue<string>()
            .Should()
            .Be("http-only");
        var sent = origin["OriginCustomHeaders"].NotNull()[0].NotNull();
        sent["HeaderName"].NotNull().GetValue<string>().Should().Be(AwsStack.OriginHeader);
        sent["HeaderValue"].NotNull()["Fn::Sub"].NotNull().GetValue<string>().Should().Be(value);

        Resource(runtime, "HubService")["DependsOn"]
            .NotNull()
            .AsArray()
            .Select(d => d.NotNull().GetValue<string>())
            .Should()
            .Contain("FromCloudFront");
    }

    [Test]
    public void Both_profiles_stay_within_the_inline_template_limit()
    {
        foreach (var templates in new[] { Templates(), Try() })
        foreach (var template in new[] { templates.Foundation, templates.Runtime })
            AwsStack.Compact(template).Length.Should().BeLessThan(AwsDeployer.InlineTemplateLimit);
    }
}
