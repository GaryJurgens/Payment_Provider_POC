namespace Zapper_Technical_Test.Payments.Infrastructure.Logging
{
    public sealed class DatabaseLoggingOptions
    {
        public const string SectionName = "DatabaseLogging";

        public bool Enabled { get; set; } = true;

        public LogLevel MinimumLevel { get; set; } = LogLevel.Information;

        public int BatchSize { get; set; } = 50;

        public int FlushIntervalMilliseconds { get; set; } = 1000;

        public int QueueCapacity { get; set; } = 2000;
    }
}
