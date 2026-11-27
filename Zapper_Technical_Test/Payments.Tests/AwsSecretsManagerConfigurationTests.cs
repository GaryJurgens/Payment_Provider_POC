using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using System.Text;
using Zapper_Technical_Test.Payments.Infrastructure.AcmePay;
using Zapper_Technical_Test.Payments.Infrastructure.Configuration;

namespace Payments.Tests;

public class AwsSecretsManagerConfigurationTests
{
    [Fact]
    public void Loads_flat_double_underscore_and_nested_json_secrets()
    {
        var client = FakeSecretsManagerClient.Create(new Dictionary<string, GetSecretValueResponse>
        {
            ["prod/zapper/app"] = new()
            {
                SecretString = """
                {
                  "ConnectionStrings__Default": "Host=rds.internal;Port=5432;Database=zapper;Username=app;Password=pw;SSL Mode=Require",
                  "Acme": {
                    "BaseUrl": "https://api.acmepay.example",
                    "ApiKey": "sk_live_123",
                    "TimeoutSeconds": 25
                  },
                  "AcmeCallbacks__SwitchSecret": "switch_secret_xyz",
                  "Reconciliation": {
                    "Enabled": false
                  }
                }
                """
            }
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions { SecretId = "prod/zapper/app" },
                () => client)
            .Build();

        Assert.Equal("Host=rds.internal;Port=5432;Database=zapper;Username=app;Password=pw;SSL Mode=Require",
            config.GetConnectionString("Default"));
        Assert.Equal("https://api.acmepay.example", config["Acme:BaseUrl"]);
        Assert.Equal("sk_live_123", config["Acme:ApiKey"]);
        Assert.Equal("25", config["Acme:TimeoutSeconds"]);
        Assert.Equal("switch_secret_xyz", config["AcmeCallbacks:SwitchSecret"]);
        Assert.Equal("false", config["Reconciliation:Enabled"]);
    }

    [Fact]
    public void Loads_multiple_secrets_in_order_with_later_overriding_earlier()
    {
        var client = FakeSecretsManagerClient.Create(new Dictionary<string, GetSecretValueResponse>
        {
            ["base"] = new() { SecretString = """{"Acme__ApiKey": "old_key", "Acme__MerchantId": "M1"}""" },
            ["env"] = new() { SecretString = """{"Acme__ApiKey": "new_key"}""" }
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions { SecretId = "base, env" },
                () => client)
            .Build();

        Assert.Equal("new_key", config["Acme:ApiKey"]);
        Assert.Equal("M1", config["Acme:MerchantId"]);
    }

    [Fact]
    public void Builds_npgsql_connection_string_from_rds_managed_secret()
    {
        var client = FakeSecretsManagerClient.Create(new Dictionary<string, GetSecretValueResponse>
        {
            ["rds!db-123"] = new()
            {
                SecretString = """
                {
                  "engine": "postgres",
                  "host": "zapper-db.cluster-abc.af-south-1.rds.amazonaws.com",
                  "port": 5432,
                  "username": "zapper_app",
                  "password": "s3cr3t!Password"
                }
                """
            }
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions
                {
                    RdsSecretId = "rds!db-123",
                    RdsDatabaseName = "zapper_payments",
                    RdsSslMode = "Require"
                },
                () => client)
            .Build();

        var cs = config.GetConnectionString("Default");
        Assert.NotNull(cs);
        Assert.Contains("Host=zapper-db.cluster-abc.af-south-1.rds.amazonaws.com", cs);
        Assert.Contains("Database=zapper_payments", cs);
        Assert.Contains("Username=zapper_app", cs);
        Assert.Contains("Password=s3cr3t!Password", cs);
        Assert.Contains("SSL Mode=Require", cs);
    }

    [Fact]
    public void Loads_plain_text_secret_via_secret_mappings_and_binary_secret()
    {
        var client = FakeSecretsManagerClient.Create(new Dictionary<string, GetSecretValueResponse>
        {
            ["prod/switch-secret"] = new() { SecretString = "plain_hmac_secret" },
            ["prod/acme-json"] = new()
            {
                SecretBinary = new MemoryStream(Encoding.UTF8.GetBytes("""{"Acme__ApiKey":"binary_key"}"""))
            }
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions
                {
                    SecretId = "prod/acme-json",
                    SecretMappings = new Dictionary<string, string>
                    {
                        ["prod/switch-secret"] = "AcmeCallbacks__SwitchSecret"
                    }
                },
                () => client)
            .Build();

        Assert.Equal("plain_hmac_secret", config["AcmeCallbacks:SwitchSecret"]);
        Assert.Equal("binary_key", config["Acme:ApiKey"]);
    }

    [Fact]
    public void Disabled_options_skip_aws_calls_entirely()
    {
        var called = false;
        var client = FakeSecretsManagerClient.Create(_ =>
        {
            called = true;
            throw new InvalidOperationException("Should not be called");
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions { Enabled = false, SecretId = "prod/zapper" },
                () => client)
            .Build();

        Assert.False(called);
        Assert.Null(config["Acme:ApiKey"]);
    }

    [Fact]
    public void Required_secret_throws_on_failure_while_optional_does_not()
    {
        var failingClient = FakeSecretsManagerClient.Create(_ =>
            throw new ResourceNotFoundException("Secret not found"));

        Assert.Throws<InvalidOperationException>(() =>
            new ConfigurationBuilder()
                .AddAwsSecretsManager(
                    new AwsSecretsManagerOptions { SecretId = "missing", Optional = false },
                    () => failingClient)
                .Build());

        var optionalConfig = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions { SecretId = "missing", Optional = true },
                () => failingClient)
            .Build();

        Assert.Null(optionalConfig["Acme:ApiKey"]);
    }

    [Fact]
    public void Reload_updates_bound_options_monitor()
    {
        var currentKey = "sk_v1";
        var client = FakeSecretsManagerClient.Create(_ => new GetSecretValueResponse
        {
            SecretString = $"{{\"Acme\":{{\"ApiKey\":\"{currentKey}\"}}}}"
        });

        var config = new ConfigurationBuilder()
            .AddAwsSecretsManager(
                new AwsSecretsManagerOptions { SecretId = "prod/acme" },
                () => client)
            .Build();

        var services = new ServiceCollection();
        services.Configure<AcmePayOptions>(config.GetSection(AcmePayOptions.SectionName));
        using var sp = services.BuildServiceProvider();
        var monitor = sp.GetRequiredService<IOptionsMonitor<AcmePayOptions>>();

        Assert.Equal("sk_v1", monitor.CurrentValue.ApiKey);

        currentKey = "sk_v2";
        config.Reload();

        Assert.Equal("sk_v2", monitor.CurrentValue.ApiKey);
    }

    [Fact]
    public void Enabled_without_secret_targets_throws_when_not_optional()
    {
        var client = FakeSecretsManagerClient.Create(new Dictionary<string, GetSecretValueResponse>());

        Assert.Throws<InvalidOperationException>(() =>
            new ConfigurationBuilder()
                .AddAwsSecretsManager(
                    new AwsSecretsManagerOptions { Enabled = true, Optional = false },
                    () => client)
                .Build());
    }

    public class FakeSecretsManagerClient : DispatchProxy
    {
        private Func<string, GetSecretValueResponse> _handler = _ => throw new NotImplementedException();

        public static IAmazonSecretsManager Create(Dictionary<string, GetSecretValueResponse> secrets) =>
            Create(id => secrets.TryGetValue(id, out var response)
                ? response
                : throw new ResourceNotFoundException($"Secret '{id}' not found."));

        public static IAmazonSecretsManager Create(Func<string, GetSecretValueResponse> handler)
        {
            var proxy = Create<IAmazonSecretsManager, FakeSecretsManagerClient>();
            ((FakeSecretsManagerClient)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name == nameof(IAmazonSecretsManager.GetSecretValueAsync) &&
                args is [GetSecretValueRequest request, ..])
            {
                return Task.FromResult(_handler(request.SecretId));
            }

            if (targetMethod?.Name == nameof(IDisposable.Dispose))
            {
                return null;
            }

            throw new NotSupportedException($"Unexpected call to {targetMethod?.Name}");
        }
    }
}
