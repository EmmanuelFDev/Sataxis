using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Entrada anterior al arranque de API/Worker: sin DI, configuración, credenciales ni base de datos.</summary>
public static class AccountNamePolicyProcessHost
{
    public const string Argument = "--evaluate-account-name-policy";
    public const int MaximumMessageLength = 4 * 1024 * 1024;
    public const int MaximumPatterns = 128;
    public const int MaximumNames = 512;

    public static async Task<bool> RunIfRequestedAsync(string[] args)
    {
        if (args.Length != 1 || args[0] != Argument) return false;
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            using var resources = AccountNamePolicyProcessResources.ConstrainCurrentProcess();
            while (await ReadMessageAsync(Console.In) is { } message)
            {
                var request = JsonSerializer.Deserialize<AccountNameEvaluationRequest>(message)
                    ?? throw new AccountNamePolicyException("No se recibió una solicitud de evaluación.");
                if (request.Patterns is null || request.AccountNames is null
                    || request.Patterns.Count is < 1 or > MaximumPatterns || request.AccountNames.Count > MaximumNames
                    || request.AccountNames.Any(n => string.IsNullOrEmpty(n) || n.Length > AccountNamePolicyTemplate.MaximumValueLength))
                    throw new AccountNamePolicyException("El lote de evaluación no es válido o supera los límites operativos.");
                var results = new List<AccountNameEvaluationResult>();
                for (var p = 0; p < request.Patterns.Count; p++)
                {
                    try
                    {
                        var matcher = new AccountNamePatternMatcher(request.Patterns[p], TimeSpan.FromMilliseconds(100));
                        // También valida Regex con ? cuando el lote no contiene Cuentas.
                        if (request.AccountNames.Count == 0) matcher.IsMatch("validacion");
                        var matches = new List<int>();
                        for (var a = 0; a < request.AccountNames.Count; a++)
                            if (matcher.IsMatch(request.AccountNames[a])) matches.Add(a);
                        results.Add(new(p, matches));
                    }
                    catch (RegexParseException exception)
                    { results.Add(new(p, [], "InvalidPattern", $"La expresión regular no es válida en la posición {exception.Offset}.")); }
                    catch (RegexMatchTimeoutException)
                    { results.Add(new(p, [], "EvaluationTimeout", "La evaluación de la expresión regular superó el tiempo permitido; la cobertura quedó incompleta.")); }
                    catch (AccountNamePolicyException exception)
                    { results.Add(new(p, [], "InvalidPolicy", exception.Message)); }
                    catch (ArgumentException)
                    { results.Add(new(p, [], "InvalidPattern", "La expresión regular no es válida.")); }
                }
                await WriteMessageAsync(Console.Out, JsonSerializer.Serialize(results));
            }
        }
        catch (Exception)
        {
            // No imprimir el patrón, nombres, entorno ni excepciones de infraestructura.
            Environment.ExitCode = 2;
        }
        return true;
    }

    internal static async Task<string?> ReadMessageAsync(TextReader reader, CancellationToken cancellationToken = default)
    {
        var header = new StringBuilder();
        var buffer = new char[1];
        while (await reader.ReadAsync(buffer.AsMemory(), cancellationToken) != 0)
        {
            if (buffer[0] == '\n')
            {
                if (!int.TryParse(header.ToString(), out var length) || length < 1 || length > MaximumMessageLength)
                    throw new AccountNamePolicyException("El mensaje de evaluación supera el tamaño admitido.");
                var content = new char[length];
                var offset = 0;
                while (offset < length)
                {
                    var count = await reader.ReadAsync(content.AsMemory(offset), cancellationToken);
                    if (count == 0) throw new AccountNamePolicyException("El proceso terminó sin completar su respuesta.");
                    offset += count;
                }
                return new string(content);
            }
            if (header.Length >= 10) throw new AccountNamePolicyException("La cabecera del evaluador no es válida.");
            header.Append(buffer[0]);
        }
        if (header.Length != 0) throw new AccountNamePolicyException("El proceso terminó sin completar su respuesta.");
        return null;
    }

    internal static async Task WriteMessageAsync(TextWriter writer, string message, CancellationToken cancellationToken = default)
    {
        if (message.Length > MaximumMessageLength) throw new AccountNamePolicyException("El mensaje de evaluación supera el tamaño admitido.");
        await writer.WriteAsync((message.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\n").AsMemory(), cancellationToken);
        await writer.WriteAsync(message.AsMemory(), cancellationToken);
        await writer.FlushAsync(cancellationToken);
    }
}
