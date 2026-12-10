using System.Diagnostics;
using System.Text.Json;
using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.ExternalProcessTestAdapter;

internal static class SapLifecycleTestHost
{
    internal static async Task<int> RunAsync(SapBridgeRequest request)
    {
        var id = Guid.ParseExact(request.Connection!.Username, "N").ToString("N");
        using var child = StartChild();
        await File.WriteAllTextAsync(Marker(id), JsonSerializer.Serialize(new[] { Environment.ProcessId, child.Id }));
        var mode = request.Connection.ApplicationServer;
        if (mode == "lifecycleexit") return 7;
        if (mode == "lifecyclestderr") await Console.Error.WriteAsync(new string('x', 33000));
        if (mode is "lifecyclewait" or "lifecyclestderr") { await Task.Delay(60000); return 8; }
        if (mode == "lifecycletruncated") { await Console.OpenStandardOutput().WriteAsync(new byte[] { 20, 0, 0, 0, 123 }); return 0; }
        var response = new SapBridgeResponse { RequestId = request.RequestId, Operation = request.Operation,
            Success = true, NcoLoaded = true, ConnectionVerified = true, NcoVersion = "3.0.2.0" };
        await SapBridgeProtocol.WriteAsync(Console.OpenStandardOutput(), response);
        if (mode == "lifecycleafterresponse") await Task.Delay(60000);
        return 0;
    }

    internal static async Task<int> RunParentAsync(string id)
    {
        using var job = new SapBridgeProcessJob();
        using var child = StartChild();
        job.Attach(child);
        await File.WriteAllTextAsync(Marker(id), JsonSerializer.Serialize(new[] { Environment.ProcessId, child.Id }));
        await Task.Delay(60000);
        return 0;
    }

    private static Process StartChild()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden, RedirectStandardOutput = true, RedirectStandardError = true,
            RedirectStandardInput = true };
        start.ArgumentList.Add("sleep"); start.ArgumentList.Add("60000");
        start.Environment.Remove(SapBridgeProtocol.NcoDirectoryEnvironmentVariable);
        return Process.Start(start)!;
    }

    private static string Marker(string id) => Path.Combine(Path.GetTempPath(), "SATAxisSapResources_" + id + ".json");
}
