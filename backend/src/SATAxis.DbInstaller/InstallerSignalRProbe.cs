using System.Net;
using System.Text;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;

namespace SATAxis.DbInstaller;

internal static class InstallerSignalRProbe
{
    private static readonly HttpTransportType[] Transports =
        [HttpTransportType.WebSockets, HttpTransportType.ServerSentEvents, HttpTransportType.LongPolling];

    internal static async Task<int> RunAsync(string? apiUrl, string? iisHost)
    {
        Console.OutputEncoding = Encoding.UTF8;
        const string tokenVariable = "SATAXIS_INSTALL_SIGNALR_TOKEN";
        var token = Environment.GetEnvironmentVariable(tokenVariable);
        Environment.SetEnvironmentVariable(tokenVariable, null);
        if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(iisHost)
            || !Uri.TryCreate(apiUrl, UriKind.Absolute, out var api)
            || api.Scheme is not ("http" or "https"))
        {
            Console.WriteLine("La verificación de SignalR requiere la dirección IIS y la sesión del instalador.");
            return 2;
        }

        var results = await Task.WhenAll(
            CheckAsync(new Uri(api, "/api/hubs/executionqueue"), iisHost, token, "Monitor del Worker"),
            CheckAsync(new Uri(api, "/api/hubs/governedoperations"), iisHost, token, "Tareas y notificaciones"));
        return results.All(passed => passed) ? 0 : 1;
    }

    private static async Task<bool> CheckAsync(Uri hub, string iisHost, string token, string name)
    {
        foreach (var transport in Transports)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await ExchangeEventAsync(hub, iisHost, token, transport, timeout.Token);
                Console.WriteLine($"Canal {name} validado a través de IIS con {transport}.");
                return true;
            }
            catch (Exception error)
            {
                // El detalle de transporte puede contener una URL de conexión. Registrar sólo el tipo.
                Console.WriteLine($"Canal {name} sin respuesta válida con {transport} ({error.GetType().Name}).");
            }
        }

        return false;
    }

    private static async Task ExchangeEventAsync(Uri hub, string iisHost, string token,
        HttpTransportType transport, CancellationToken cancellationToken)
    {
        await using var connection = new HubConnectionBuilder().WithUrl(hub, options =>
        {
            options.Transports = transport;
            options.Headers["Host"] = iisHost;
            options.Proxy = new WebProxy();
            options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            options.CloseTimeout = TimeSpan.FromSeconds(2);
        }).Build();

        var nonce = Guid.NewGuid().ToString("N");
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var subscription = connection.On<string>("InstallerProbeReceived", value =>
        {
            if (value == nonce)
                received.TrySetResult();
        });
        await connection.StartAsync(cancellationToken);
        await connection.InvokeAsync("VerifyInstallerConnection", nonce, cancellationToken);
        await received.Task.WaitAsync(cancellationToken);
    }
}
