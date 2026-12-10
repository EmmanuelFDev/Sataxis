using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.DirectoryServices.Protocols;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ActiveDirectoryAuthenticator : IExternalDirectoryAuthenticator, IExternalDirectoryConfigurationTester, IExternalDirectoryAuthorizationReader
{
    private static readonly string[] UserAttributes =
        ["sAMAccountName", "userPrincipalName", "mail", "displayName", "distinguishedName", "objectGUID", "objectSid", "userAccountControl", "memberOf"];
    private readonly SataxisDbContext _db;
    private readonly ILogger<ActiveDirectoryAuthenticator> _logger;
    private readonly IConfigurationSecretProtector _secretProtector;
    private readonly ExternalOperationErrorDiagnostics? _externalErrors;
    private readonly IExternalDirectoryConnectionProbe _probe;

    public ActiveDirectoryAuthenticator(SataxisDbContext db, ILogger<ActiveDirectoryAuthenticator> logger,
        IConfigurationSecretProtector secretProtector, ExternalOperationErrorDiagnostics? externalErrors = null,
        IExternalDirectoryConnectionProbe? probe = null)
    {
        _db = db; _logger = logger; _secretProtector = secretProtector; _externalErrors = externalErrors;
        _probe = probe ?? new ExternalDirectoryConnectionProbe();
    }

    public async Task<ExternalDirectoryLoginResult> AuthenticateAsync(string login, string password, CancellationToken cancellationToken = default)
    {
        var options = new ActiveDirectoryOptions();
        try
        {
            options = await LoadOptionsAsync(cancellationToken);
            if (!options.Enabled || options.TechnicalConnectionId is null)
                return Failed(login, "La autenticación Active Directory está deshabilitada o sin conexión configurada.");
            if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(password))
                return Failed(login, "Usuario o contraseña vacíos.");
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            return await Task.Run(() => Authenticate(options, login, password, budget.Token), budget.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return Failed(login, "La comprobación de Active Directory superó el tiempo máximo permitido."); }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            await CaptureFailureAsync(exception, "Autenticar usuario", options, password);
            return Failed(login, "No se pudo validar la identidad y los grupos del usuario en Active Directory.");
        }
    }

    public async Task<ExternalDirectoryTestResultDto> TestAsync(ExternalDirectoryTestRequest request, CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var options = new ActiveDirectoryOptions();
        try
        {
            await using var lease = await ExternalDirectoryChangeLock.AcquireAsync(_db, false, cancellationToken);
            var state = await ExternalDirectoryConfiguration.ReadStateAsync(_db, cancellationToken);
            state = state with { ConnectionId = request.TechnicalConnectionId ?? state.ConnectionId,
                SearchBaseDn = request.SearchBaseDn?.Trim() ?? state.SearchBaseDn };
            if (state.ConnectionId is null) throw new ValidationException("Seleccione una Conexión Técnica AD para probar.");
            options = await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secretProtector, state, cancellationToken);
            await _probe.VerifyAsync(options, cancellationToken);
            return TestResult(true, "Conexión técnica y lectura de la Base DN verificadas correctamente.");
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception exception)
        {
            await CaptureFailureAsync(exception, "Probar Directorio externo", options);
            return TestResult(false, exception is ValidationException or UnauthorizedAccessException
                ? exception.Message : "No se pudo verificar la conexión técnica y la lectura de la Base DN.");
        }
        ExternalDirectoryTestResultDto TestResult(bool succeeded, string message) => new(succeeded, message,
            (int)Math.Min(int.MaxValue, stopwatch.ElapsedMilliseconds), options.Server, options.Port,
            options.Domain, options.BindUser, "", "", Array.Empty<string>());
    }

    private ExternalDirectoryLoginResult Authenticate(ActiveDirectoryOptions options, string login, string password, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(options.SearchBaseDn)) throw new ValidationException("Falta la Base DN del Directorio externo.");
        using var serviceConnection = ExternalDirectoryConnectionProbe.Open(options, token);
        var entry = FindUser(serviceConnection, options, login);
        if (entry is null || IsDisabled(entry)) return Failed(login, "El usuario no existe o está deshabilitado en Active Directory.");
        var sam = FirstAttribute(entry, "sAMAccountName");
        if (string.IsNullOrWhiteSpace(sam)) return Failed(login, "AD no devolvió el nombre de cuenta del usuario.");
        var bindIdentity = options.AuthenticationType.Equals("Basic", StringComparison.OrdinalIgnoreCase) ? entry.DistinguishedName : sam;
        using var userConnection = ExternalDirectoryConnectionProbe.Open(options, token, bindIdentity, password);
        return ToResult(serviceConnection, options, entry, token);
    }

    private async Task<ActiveDirectoryOptions> LoadOptionsAsync(CancellationToken token)
        => await ExternalDirectoryConfiguration.LoadOptionsAsync(_db, _secretProtector,
            await ExternalDirectoryConfiguration.ReadStateAsync(_db, token), token);

    private static SearchResultEntry? FindUser(LdapConnection connection, ActiveDirectoryOptions options, string login)
    {
        var search = login.Trim();
        if (search.Contains('\\')) search = search[(search.LastIndexOf('\\') + 1)..];
        var request = new SearchRequest(options.SearchBaseDn,
            ExternalDirectoryConfiguration.UserFilter.Replace("{0}", EscapeLdapFilterValue(search), StringComparison.Ordinal),
            SearchScope.Subtree, UserAttributes) { SizeLimit = 2 };
        var response = (SearchResponse)connection.SendRequest(request);
        if (response.Entries.Count > 1) throw new ValidationException("La búsqueda del usuario en AD es ambigua.");
        return response.Entries.Count == 1 ? response.Entries[0] : null;
    }

    private static ExternalDirectoryLoginResult ToResult(LdapConnection connection, ActiveDirectoryOptions options, SearchResultEntry entry, CancellationToken token)
    {
        var username = FirstAttribute(entry, "sAMAccountName") ?? "";
        var objectId = GuidAttribute(entry, "objectGUID");
        var sid = SidAttribute(entry, "objectSid");
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(objectId) || string.IsNullOrWhiteSpace(sid))
            throw new ValidationException("AD devolvió una identidad incompleta.");
        var groups = options.ResolveGroups ? GroupDtos(connection, entry, token) : Array.Empty<ExternalDirectoryGroupDto>();
        return new(true, username, FirstAttribute(entry, "mail") ?? FirstAttribute(entry, "userPrincipalName") ?? username,
            FirstAttribute(entry, "displayName") ?? username, options.Domain, entry.DistinguishedName,
            objectId, sid, groups);
    }

    private static IReadOnlyList<ExternalDirectoryGroupDto> GroupDtos(LdapConnection connection, SearchResultEntry user, CancellationToken token)
    {
        if (user.Attributes.AttributeNames.Cast<string>().Any(name => name.StartsWith("memberOf;range=", StringComparison.OrdinalIgnoreCase)))
            throw new ValidationException("AD devolvió pertenencias parciales; no se puede completar la autorización.");
        var groups = new List<ExternalDirectoryGroupDto>();
        var root = (SearchResponse)connection.SendRequest(new SearchRequest("", "(objectClass=*)", SearchScope.Base, "defaultNamingContext"));
        var domain = root.Entries.Count == 1 ? FirstAttribute(root.Entries[0], "defaultNamingContext") ?? "" : "";
        if (domain.Length == 0) throw new ValidationException("AD no devolvió el dominio necesario para reconocer sus grupos.");
        var memberships = Values(user, ExternalDirectoryConfiguration.GroupAttribute)
            .Where(dn => dn.EndsWith("," + domain, StringComparison.OrdinalIgnoreCase))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (memberships.Count == 0) return groups;
        token.ThrowIfCancellationRequested();
        // Una sola lectura evita un viaje LDAP por cada grupo del usuario.
        var filter = "(&(objectClass=group)(|" + string.Concat(memberships.Select(dn =>
            "(distinguishedName=" + EscapeLdapFilterValue(dn) + ")")) + "))";
        var response = (SearchResponse)connection.SendRequest(new SearchRequest(domain, filter,
            SearchScope.Subtree, "sAMAccountName", "name") { SizeLimit = memberships.Count });
        if (response.Entries.Count != memberships.Count)
            throw new ValidationException("No se pudieron comprobar todos los grupos AD directos del usuario.");
        foreach (SearchResultEntry entry in response.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (!memberships.Remove(entry.DistinguishedName))
                throw new ValidationException("AD devolvió un grupo ajeno a las pertenencias directas del usuario.");
            var sam = FirstAttribute(entry, "sAMAccountName");
            if (string.IsNullOrWhiteSpace(sam)) throw new ValidationException("AD devolvió un grupo sin nombre de cuenta.");
            groups.Add(new(FirstAttribute(entry, "name") ?? sam, entry.DistinguishedName, "", sam));
        }
        return groups;
    }

    private static bool IsDisabled(SearchResultEntry entry)
        => int.TryParse(FirstAttribute(entry, "userAccountControl"), out var flags) && (flags & 2) != 0;

    private static IReadOnlyList<string> Values(SearchResultEntry entry, string attribute)
        => entry.Attributes.Contains(attribute) ? entry.Attributes[attribute].GetValues(typeof(string)).Cast<string>().ToArray() : Array.Empty<string>();

    private static string? FirstAttribute(SearchResultEntry entry, string attribute) => Values(entry, attribute).FirstOrDefault();

    private static string GuidAttribute(SearchResultEntry entry, string attribute)
        => entry.Attributes.Contains(attribute) && entry.Attributes[attribute].Count > 0 && entry.Attributes[attribute][0] is byte[] bytes && bytes.Length == 16
            ? new Guid(bytes).ToString() : "";

    private static string SidAttribute(SearchResultEntry entry, string attribute)
        => OperatingSystem.IsWindows() && entry.Attributes.Contains(attribute) && entry.Attributes[attribute].Count > 0 && entry.Attributes[attribute][0] is byte[] bytes
            ? new SecurityIdentifier(bytes, 0).Value : "";

    private static string EscapeLdapFilterValue(string value)
        => value.Replace("\\", "\\5c", StringComparison.Ordinal).Replace("*", "\\2a", StringComparison.Ordinal)
            .Replace("(", "\\28", StringComparison.Ordinal).Replace(")", "\\29", StringComparison.Ordinal).Replace("\0", "\\00", StringComparison.Ordinal);

    private async Task CaptureFailureAsync(Exception exception, string operation, ActiveDirectoryOptions options, string password = "")
    {
        if (_externalErrors is not null)
            await _externalErrors.CaptureAsync(exception, new("LDAP", operation, options.Server), [password, options.BindPassword]);
        _logger.LogWarning("Falló {Operation} mediante la Conexión Técnica {ConnectionId}.", operation, options.TechnicalConnectionId);
    }

    private static ExternalDirectoryLoginResult Failed(string login, string error)
        => new(false, login, "", "", "", "", "", "", Array.Empty<ExternalDirectoryGroupDto>(), error);
}
