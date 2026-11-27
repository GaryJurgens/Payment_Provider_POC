using Amazon;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Npgsql;
using System.Text;
using System.Text.Json;

namespace Zapper_Technical_Test.Payments.Infrastructure.Configuration
{
    public static class AwsSecretsManagerConfigurationExtensions
    {
        public static IConfigurationBuilder AddAwsSecretsManager(
            this IConfigurationBuilder builder,
            IConfiguration currentConfiguration,
            Func<IAmazonSecretsManager>? clientFactory = null)
        {
            var options = currentConfiguration
                .GetSection(AwsSecretsManagerOptions.SectionName)
                .Get<AwsSecretsManagerOptions>() ?? new AwsSecretsManagerOptions();

            return builder.AddAwsSecretsManager(options, clientFactory);
        }

        public static IConfigurationBuilder AddAwsSecretsManager(
            this IConfigurationBuilder builder,
            AwsSecretsManagerOptions options,
            Func<IAmazonSecretsManager>? clientFactory = null)
        {
            ArgumentNullException.ThrowIfNull(builder);
            ArgumentNullException.ThrowIfNull(options);

            if (!options.IsEnabled())
            {
                return builder;
            }

            return builder.Add(new AwsSecretsManagerConfigurationSource(options, clientFactory));
        }
    }

    public sealed class AwsSecretsManagerConfigurationSource : IConfigurationSource
    {
        private readonly AwsSecretsManagerOptions _options;
        private readonly Func<IAmazonSecretsManager>? _clientFactory;

        public AwsSecretsManagerConfigurationSource(
            AwsSecretsManagerOptions options,
            Func<IAmazonSecretsManager>? clientFactory = null)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _clientFactory = clientFactory;
        }

        public IConfigurationProvider Build(IConfigurationBuilder builder) =>
            new AwsSecretsManagerConfigurationProvider(_options, _clientFactory);
    }

    public sealed class AwsSecretsManagerConfigurationProvider : ConfigurationProvider, IDisposable
    {
        private readonly AwsSecretsManagerOptions _options;
        private readonly Func<IAmazonSecretsManager> _clientFactory;
        private readonly Timer? _reloadTimer;
        private readonly SemaphoreSlim _reloadLock = new(1, 1);
        private bool _disposed;

        public AwsSecretsManagerConfigurationProvider(
            AwsSecretsManagerOptions options,
            Func<IAmazonSecretsManager>? clientFactory = null)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
            _clientFactory = clientFactory ?? (() => CreateDefaultClient(_options));

            if (_options.ReloadIntervalMinutes > 0)
            {
                var interval = TimeSpan.FromMinutes(_options.ReloadIntervalMinutes);
                _reloadTimer = new Timer(_ => ReloadSafely(), null, interval, interval);
            }
        }

        public override void Load()
        {
            LoadInternalAsync(throwOnError: !_options.Optional)
                .GetAwaiter()
                .GetResult();
        }

        internal async Task<bool> LoadInternalAsync(bool throwOnError, CancellationToken cancellationToken = default)
        {
            await _reloadLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var secretIds = _options.GetAllSecretIds();
                var hasAnyTarget = secretIds.Count > 0
                    || !string.IsNullOrWhiteSpace(_options.RdsSecretId)
                    || _options.SecretMappings.Count > 0;

                if (!hasAnyTarget)
                {
                    if (throwOnError)
                    {
                        throw new InvalidOperationException(
                            "AwsSecretsManager is enabled, but no SecretId, SecretIds, RdsSecretId, or SecretMappings were configured.");
                    }

                    return false;
                }

                var nextData = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

                using var client = _clientFactory();

                foreach (var secretId in secretIds)
                {
                    var rawSecret = await FetchSecretStringAsync(client, secretId, throwOnError, cancellationToken)
                        .ConfigureAwait(false);
                    if (rawSecret is null)
                    {
                        continue;
                    }

                    ParseJsonSecretIntoDictionary(secretId, rawSecret, nextData);
                }

                foreach (var mapping in _options.SecretMappings)
                {
                    if (string.IsNullOrWhiteSpace(mapping.Key) || string.IsNullOrWhiteSpace(mapping.Value))
                    {
                        continue;
                    }

                    var rawSecret = await FetchSecretStringAsync(client, mapping.Key.Trim(), throwOnError, cancellationToken)
                        .ConfigureAwait(false);
                    if (rawSecret is null)
                    {
                        continue;
                    }

                    nextData[NormalizeKey(mapping.Value.Trim())] = rawSecret;
                }

                if (!string.IsNullOrWhiteSpace(_options.RdsSecretId))
                {
                    var rdsSecretId = _options.RdsSecretId.Trim();
                    var rawRdsSecret = await FetchSecretStringAsync(client, rdsSecretId, throwOnError, cancellationToken)
                        .ConfigureAwait(false);
                    if (rawRdsSecret is not null)
                    {
                        nextData["ConnectionStrings:Default"] = BuildRdsConnectionString(rdsSecretId, rawRdsSecret, _options);
                    }
                }

                var changed = !DictionariesEqual(Data, nextData);
                Data = nextData;
                return changed;
            }
            catch (Exception ex) when (!throwOnError)
            {
                Console.Error.WriteLine($"[AwsSecretsManager] Failed to load secrets: {ex.Message}");
                return false;
            }
            finally
            {
                _reloadLock.Release();
            }
        }

        private void ReloadSafely()
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                var changed = LoadInternalAsync(throwOnError: false).GetAwaiter().GetResult();
                if (changed)
                {
                    OnReload();
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[AwsSecretsManager] Secret reload failed: {ex.Message}");
            }
        }

        private static async Task<string?> FetchSecretStringAsync(
            IAmazonSecretsManager client,
            string secretId,
            bool throwOnError,
            CancellationToken cancellationToken)
        {
            try
            {
                var response = await client.GetSecretValueAsync(
                    new GetSecretValueRequest { SecretId = secretId },
                    cancellationToken).ConfigureAwait(false);

                if (response.SecretString is not null)
                {
                    return response.SecretString;
                }

                if (response.SecretBinary is { Length: > 0 })
                {
                    return Encoding.UTF8.GetString(response.SecretBinary.ToArray());
                }

                if (throwOnError)
                {
                    throw new InvalidOperationException(
                        $"AWS Secrets Manager secret '{secretId}' had neither SecretString nor SecretBinary.");
                }

                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (throwOnError)
                {
                    throw new InvalidOperationException(
                        $"Failed to load AWS Secrets Manager secret '{secretId}': {ex.Message}",
                        ex);
                }

                Console.Error.WriteLine($"[AwsSecretsManager] Failed to load secret '{secretId}': {ex.Message}");
                return null;
            }
        }

        internal static void ParseJsonSecretIntoDictionary(
            string secretId,
            string rawJson,
            IDictionary<string, string?> target)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidOperationException(
                        $"Secret '{secretId}' must be a JSON object when loaded via SecretId/SecretIds (use SecretMappings for plain-text secrets).");
                }

                FlattenElement(doc.RootElement, prefix: null, target);
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    $"Secret '{secretId}' does not contain valid JSON: {ex.Message}",
                    ex);
            }
        }

        private static void FlattenElement(
            JsonElement element,
            string? prefix,
            IDictionary<string, string?> target)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        var segment = NormalizeKey(prop.Name);
                        var key = string.IsNullOrEmpty(prefix) ? segment : $"{prefix}:{segment}";
                        FlattenElement(prop.Value, key, target);
                    }
                    break;

                case JsonValueKind.Array:
                    var index = 0;
                    foreach (var item in element.EnumerateArray())
                    {
                        var key = string.IsNullOrEmpty(prefix) ? index.ToString() : $"{prefix}:{index}";
                        FlattenElement(item, key, target);
                        index++;
                    }
                    break;

                case JsonValueKind.String:
                    if (!string.IsNullOrEmpty(prefix))
                    {
                        target[prefix] = element.GetString();
                    }
                    break;

                case JsonValueKind.Number:
                    if (!string.IsNullOrEmpty(prefix))
                    {
                        target[prefix] = element.GetRawText();
                    }
                    break;

                case JsonValueKind.True:
                case JsonValueKind.False:
                    if (!string.IsNullOrEmpty(prefix))
                    {
                        target[prefix] = element.GetBoolean() ? "true" : "false";
                    }
                    break;

                case JsonValueKind.Null:
                    if (!string.IsNullOrEmpty(prefix))
                    {
                        target[prefix] = null;
                    }
                    break;
            }
        }

        internal static string BuildRdsConnectionString(
            string secretId,
            string rawJson,
            AwsSecretsManagerOptions options)
        {
            try
            {
                using var doc = JsonDocument.Parse(rawJson);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    throw new InvalidOperationException($"RDS secret '{secretId}' must be a JSON object.");
                }

                var host = GetStringProperty(root, "host");
                var username = GetStringProperty(root, "username");
                var password = GetStringProperty(root, "password");
                var database = !string.IsNullOrWhiteSpace(options.RdsDatabaseName)
                    ? options.RdsDatabaseName.Trim()
                    : GetStringProperty(root, "dbname") ?? GetStringProperty(root, "database");

                if (string.IsNullOrWhiteSpace(host) ||
                    string.IsNullOrWhiteSpace(username) ||
                    string.IsNullOrWhiteSpace(password) ||
                    string.IsNullOrWhiteSpace(database))
                {
                    throw new InvalidOperationException(
                        $"RDS secret '{secretId}' is missing required fields (host, username, password, dbname or RdsDatabaseName).");
                }

                var port = 5432;
                if (root.TryGetProperty("port", out var portProp))
                {
                    if (portProp.ValueKind == JsonValueKind.Number && portProp.TryGetInt32(out var parsedPort))
                    {
                        port = parsedPort;
                    }
                    else if (portProp.ValueKind == JsonValueKind.String && int.TryParse(portProp.GetString(), out var strPort))
                    {
                        port = strPort;
                    }
                }

                var sslMode = Enum.TryParse<SslMode>(options.RdsSslMode, ignoreCase: true, out var parsedSsl)
                    ? parsedSsl
                    : SslMode.Require;

                var builder = new NpgsqlConnectionStringBuilder
                {
                    Host = host,
                    Port = port,
                    Database = database,
                    Username = username,
                    Password = password,
                    SslMode = sslMode
                };

                return builder.ConnectionString;
            }
            catch (JsonException ex)
            {
                throw new InvalidOperationException(
                    $"RDS secret '{secretId}' does not contain valid JSON: {ex.Message}",
                    ex);
            }
        }

        private static string? GetStringProperty(JsonElement root, string name)
        {
            if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
            {
                return prop.GetString();
            }

            return null;
        }

        private static string NormalizeKey(string key) =>
            key.Replace("__", ":", StringComparison.Ordinal);

        private static IAmazonSecretsManager CreateDefaultClient(AwsSecretsManagerOptions options)
        {
            if (!string.IsNullOrWhiteSpace(options.Region))
            {
                return new AmazonSecretsManagerClient(RegionEndpoint.GetBySystemName(options.Region.Trim()));
            }

            return new AmazonSecretsManagerClient();
        }

        private static bool DictionariesEqual(
            IDictionary<string, string?> left,
            IDictionary<string, string?> right)
        {
            if (left.Count != right.Count)
            {
                return false;
            }

            foreach (var (key, value) in left)
            {
                if (!right.TryGetValue(key, out var other) ||
                    !string.Equals(value, other, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _reloadTimer?.Dispose();
            _reloadLock.Dispose();
        }
    }
}
