using System;
using System.IO;
using System.Reflection;
using SATAxis.Sap.Contracts;

namespace SATAxis.Sap.Bridge;

internal static class SapNcoAssemblyLoader
{
    public static void Configure()
    {
        var directory = Environment.GetEnvironmentVariable(SapBridgeProtocol.NcoDirectoryEnvironmentVariable);
        if (string.IsNullOrWhiteSpace(directory) || !Path.IsPathRooted(directory))
            throw new InvalidOperationException("Falta la carpeta administrada del paquete SAP NCo.");
        AppDomain.CurrentDomain.AssemblyResolve += (_, args) =>
        {
            var name = new AssemblyName(args.Name).Name;
            if (name != "sapnco" && name != "sapnco_utils" && name != "rscp4n") return null;
            return Assembly.LoadFrom(Path.Combine(directory, name + ".dll"));
        };
        Assembly.LoadFrom(Path.Combine(directory, "sapnco_utils.dll"));
    }
}
