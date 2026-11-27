namespace Zapper_Technical_Test.Payments.Application.Services
{
    /// <summary>
    /// Acme timestamps are ISO 8601 WITHOUT an offset, in South African Standard Time
    /// (UTC+02:00, no daylight saving), to millisecond precision.
    /// </summary>
    public static class AcmeTime
    {
        private static readonly TimeSpan Sast = TimeSpan.FromHours(2);

        /// <summary>Now in SAST, Kind=Unspecified (serialises without an offset), truncated to ms.</summary>
        public static DateTime NowSast() => ToSast(DateTime.UtcNow);

        public static DateTime ToSast(DateTime utc)
        {
            var sast = DateTime.SpecifyKind(utc.ToUniversalTime(), DateTimeKind.Unspecified).Add(Sast);
            return new DateTime(sast.Ticks - sast.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Unspecified);
        }

        /// <summary>
        /// Converts a timestamp received from Acme to UTC. Unspecified kind means SAST;
        /// Utc/Local kinds are converted normally.
        /// </summary>
        public static DateTime ToUtc(DateTime value) =>
            value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value - Sast, DateTimeKind.Utc)
            };
    }
}
