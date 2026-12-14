namespace Corvus.Agent.Services;

// Docker HEALTHCHECK icin kalp atisi: ajan, hub'a her basarili telemetri gonderiminden sonra (en fazla 10 sn'de bir)
// gecici dizindeki bir dosyanin zaman damgasini yeniler. `./Corvus.Agent --healthcheck` bu damga MaxAge'den
// eskiyse (hub'a ulasilamiyor veya dongu takildi) 1 doner. Ajanin HTTP sunucusu olmadigi icin yoklanacak bir uc yoktur.
public static class AgentHealth
{
    public const string Argument = "--healthcheck";
    public static readonly TimeSpan MaxAge = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan TouchInterval = TimeSpan.FromSeconds(10);
    private static long _lastTouchTicks;

    public static string DefaultHeartbeatPath => Path.Combine(Path.GetTempPath(), "corvus-agent.heartbeat");

    public static bool IsRequested(string[] args) =>
        args.Length > 0 && string.Equals(args[0], Argument, StringComparison.Ordinal);

    public static void MarkAlive(string? path = null)
    {
        long now = DateTime.UtcNow.Ticks;
        long last = Interlocked.Read(ref _lastTouchTicks);
        if (path is null && now - last < TouchInterval.Ticks) return;

        try
        {
            File.WriteAllText(path ?? DefaultHeartbeatPath, string.Empty);
            Interlocked.Exchange(ref _lastTouchTicks, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Salt okunur dosya sistemi vb.: saglik durumu raporlanamaz, telemetri akisi etkilenmez
        }
    }

    public static int Check(string? path = null, DateTime? utcNow = null)
    {
        string file = path ?? DefaultHeartbeatPath;
        if (!File.Exists(file))
        {
            Console.Error.WriteLine("healthcheck: no heartbeat yet (hub not reached)");
            return 1;
        }

        TimeSpan age = (utcNow ?? DateTime.UtcNow) - File.GetLastWriteTimeUtc(file);
        if (age <= MaxAge) return 0;

        Console.Error.WriteLine($"healthcheck: last telemetry sent {age.TotalSeconds:F0}s ago");
        return 1;
    }
}
