using System.Reflection;
using System.Text.Json;

namespace SATAxis.Application.Common;

public static class ProductVersion
{
    public static string Current { get; } = ReadProductVersion(AppContext.BaseDirectory);

    public static string ReadProductVersion(string directory)
    {
        var path = Path.Combine(directory, "product-version.json");
        if (!File.Exists(path)) return Resolve(includeBuildMetadata: false);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var value = document.RootElement.GetProperty("version").GetString();
        if (value is null || !System.Text.RegularExpressions.Regex.IsMatch(value, @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$"))
            throw new InvalidDataException("La versión instalada del producto es inválida.");
        return value;
    }

    public static string BuildIdentity { get; } = Resolve(includeBuildMetadata: true);

    private static string Resolve(bool includeBuildMetadata)
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(ProductVersion).Assembly;
        var informationalVersion = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informationalVersion))
        {
            return includeBuildMetadata
                ? informationalVersion
                : informationalVersion.Split('+', 2)[0];
        }

        var assemblyVersion = assembly.GetName().Version;
        if (assemblyVersion is null)
        {
            return "unknown";
        }

        return assemblyVersion.Build >= 0
            ? assemblyVersion.ToString(3)
            : assemblyVersion.ToString(2);
    }
}
