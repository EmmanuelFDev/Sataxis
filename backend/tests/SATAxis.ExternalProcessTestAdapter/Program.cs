using System.Text.Json;

if (args.Length == 2 && args[0] == "sapjobparent")
    return await SATAxis.ExternalProcessTestAdapter.SapLifecycleTestHost.RunParentAsync(args[1]);

if (Environment.GetEnvironmentVariable(SATAxis.Sap.Contracts.SapBridgeProtocol.NcoDirectoryEnvironmentVariable) is not null)
    return await SATAxis.ExternalProcessTestAdapter.SapBridgeTestHost.RunAsync();

var mode = args.FirstOrDefault() ?? "success";
if (args.Length == 3 && args[1] == "--invocation-log")
    await File.AppendAllTextAsync(args[2], mode + Environment.NewLine);
var input = Environment.GetEnvironmentVariable("SATAXIS_OPERATION_INPUT") ?? "{}";

if (mode.Equals("sleep", StringComparison.OrdinalIgnoreCase))
{
    var milliseconds = args.Length > 1 && int.TryParse(args[1], out var parsed) ? parsed : 7000;
    await Task.Delay(milliseconds);
}

if (mode.Equals("fail", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.Write("fallo controlado del adaptador");
    return 7;
}

using var document = JsonDocument.Parse(input);
var root = document.RootElement;
var username = root.TryGetProperty("username", out var usernameElement)
    ? usernameElement.GetString() ?? string.Empty
    : string.Empty;
var applicationCode = root.TryGetProperty("applicationCode", out var applicationElement)
    ? applicationElement.GetString() ?? string.Empty
    : string.Empty;
var containsSecret = root.EnumerateObject().Any(property =>
    property.Name.Contains("password", StringComparison.OrdinalIgnoreCase)
    || property.Name.Contains("secret", StringComparison.OrdinalIgnoreCase)
    || property.Name.Contains("token", StringComparison.OrdinalIgnoreCase));
var argument = args.Length > 1 ? args[1] : string.Empty;
if (mode == "resolve-not-found")
{
    Console.Write("{\"resolutionStatus\":\"NotFound\"}");
    return 0;
}
if (mode == "resolve-name-only")
{
    Console.Write(JsonSerializer.Serialize(new { resolvedAccountName = username }));
    return 0;
}
if (mode == "resolve-ambiguous")
{
    Console.Write("[{\"externalAccountId\":\"ID-1\"},{\"externalAccountId\":\"ID-2\"}]");
    return 0;
}
if (mode.Equals("resolve", StringComparison.OrdinalIgnoreCase))
{
    Console.Write(JsonSerializer.Serialize(new
    {
        externalAccountId = $"EXT-{username}",
        externalAccountIdType = "TestId",
        externalAccountScope = "test-scope",
        resolvedAccountName = username,
        externalAccountStatus = "Active",
        resolutionStatus = "Verified"
    }));
    return 0;
}

var verified = mode.Equals("verify-true", StringComparison.OrdinalIgnoreCase);
var includeVerified = verified || mode.Equals("verify-false", StringComparison.OrdinalIgnoreCase);
var response = new Dictionary<string, object?>
{
    ["status"] = "Succeeded",
    ["message"] = $"username={username};applicationCode={applicationCode};secret={containsSecret};argument={argument}"
};
if (mode.Equals("query-present", StringComparison.OrdinalIgnoreCase)) response["permissionPresent"] = true;
if (mode.Equals("query-absent", StringComparison.OrdinalIgnoreCase)) response["permissionPresent"] = false;
if (includeVerified) response["verified"] = verified;
Console.Write(JsonSerializer.Serialize(response));
return 0;
