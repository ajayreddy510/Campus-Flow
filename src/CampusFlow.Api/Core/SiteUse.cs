namespace CampusFlow.Api.Core;

/// <summary>
/// Lets background work rest while nobody uses the site, so a database that sleeps when idle, such as Neon's free one, can do so.
/// Checks still run every half hour, and the first visitor starts them again.
/// </summary>
public class SiteUse
{
    private static readonly TimeSpan QuietAfter = TimeSpan.FromMinutes(2), LongestRest = TimeSpan.FromMinutes(30);
    private long _lastUse = DateTime.UtcNow.Ticks;

    public void Seen() => Interlocked.Exchange(ref _lastUse, DateTime.UtcNow.Ticks);

    public bool ShouldRun(DateTime lastRun, DateTime now) => now.Ticks - Interlocked.Read(ref _lastUse) < QuietAfter.Ticks || now - lastRun >= LongestRest;
}
