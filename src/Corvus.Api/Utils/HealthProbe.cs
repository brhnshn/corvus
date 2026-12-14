namespace Corvus.Api.Utils;

// Docker HEALTHCHECK icin kabuk veya curl gerektirmeyen kendi kendini yoklama modu: `./Corvus.Api --healthcheck`.
// Calisan sunucunun anonim /api/auth/status ucunu (veritabanina da dokunur) yerel olarak yoklar; 2xx -> 0, aksi halde 1.
public static class HealthProbe
{
    public const string Argument = "--healthcheck";
    public const string Endpoint = "/api/auth/status";
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(4);

    public static bool IsRequested(string[] args) =>
        args.Length > 0 && string.Equals(args[0], Argument, StringComparison.Ordinal);

    public static async Task<int> RunAsync(string port, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.Timeout = timeout ?? DefaultTimeout;
            using var response = await client.GetAsync(
                new Uri($"http://127.0.0.1:{port}{Endpoint}"),
                HttpCompletionOption.ResponseHeadersRead);

            if (response.IsSuccessStatusCode) return 0;

            Console.Error.WriteLine($"healthcheck: {Endpoint} returned {(int)response.StatusCode}");
            return 1;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"healthcheck: {ex.GetType().Name}: {ex.Message}");
            return 1;
        }
    }
}
