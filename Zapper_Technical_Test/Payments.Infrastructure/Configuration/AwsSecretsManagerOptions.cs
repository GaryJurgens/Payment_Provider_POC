namespace Zapper_Technical_Test.Payments.Infrastructure.Configuration
{
    public sealed class AwsSecretsManagerOptions
    {
        public const string SectionName = "AwsSecretsManager";

        /// <summary>
        /// Enables loading secrets from AWS Secrets Manager.
        /// When null, automatically enabled if SecretId, SecretIds, RdsSecretId, or SecretMappings is configured.
        /// </summary>
        public bool? Enabled { get; set; }

        /// <summary>
        /// Optional AWS region (e.g. "af-south-1"). When omitted, the AWS SDK resolves the
        /// region from AWS_REGION / AWS_DEFAULT_REGION or the EC2 instance metadata service.
        /// </summary>
        public string? Region { get; set; }

        /// <summary>
        /// Single secret name or ARN (or comma-separated list) containing JSON configuration key/value pairs.
        /// </summary>
        public string? SecretId { get; set; }

        /// <summary>
        /// Multiple secret names or ARNs loaded in order (later entries override earlier ones).
        /// </summary>
        public List<string> SecretIds { get; set; } = new();

        /// <summary>
        /// Optional AWS RDS-managed secret name or ARN (username, password, host, port, dbname)
        /// mapped to ConnectionStrings:Default.
        /// </summary>
        public string? RdsSecretId { get; set; }

        /// <summary>Optional database name override when using RdsSecretId.</summary>
        public string? RdsDatabaseName { get; set; }

        /// <summary>Npgsql SSL Mode for connections built from RdsSecretId (default: Require).</summary>
        public string RdsSslMode { get; set; } = "Require";

        /// <summary>Optional mapping of single-value (non-JSON) SecretId/ARN -> IConfiguration key.</summary>
        public Dictionary<string, string> SecretMappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>If true, missing secrets or AWS errors do not fail startup.</summary>
        public bool Optional { get; set; }

        /// <summary>Optional background refresh interval in minutes (0 = load at startup only).</summary>
        public int ReloadIntervalMinutes { get; set; }

        public bool IsEnabled()
        {
            if (Enabled.HasValue)
            {
                return Enabled.Value;
            }

            return !string.IsNullOrWhiteSpace(SecretId)
                || SecretIds.Any(s => !string.IsNullOrWhiteSpace(s))
                || !string.IsNullOrWhiteSpace(RdsSecretId)
                || SecretMappings.Count > 0;
        }

        public IReadOnlyList<string> GetAllSecretIds()
        {
            var ids = new List<string>();

            if (!string.IsNullOrWhiteSpace(SecretId))
            {
                foreach (var part in SecretId.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!ids.Contains(part, StringComparer.Ordinal))
                    {
                        ids.Add(part);
                    }
                }
            }

            foreach (var id in SecretIds)
            {
                if (!string.IsNullOrWhiteSpace(id))
                {
                    var trimmed = id.Trim();
                    if (!ids.Contains(trimmed, StringComparer.Ordinal))
                    {
                        ids.Add(trimmed);
                    }
                }
            }

            return ids;
        }
    }
}
