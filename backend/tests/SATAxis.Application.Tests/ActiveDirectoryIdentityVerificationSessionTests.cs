using System.DirectoryServices.Protocols;
using System.Formats.Asn1;
using System.Net;
using System.Net.Sockets;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class ActiveDirectoryIdentityVerificationSessionTests
{
    // Bytes válidos como UTF-8 también son identidades binarias válidas.
    private const string Sid = "S-1-5-21-1-2-3-100";
    private const string ObjectGuid = "11111111-2222-3333-4444-555555555555";
    private static EnumeratedAccountIdentity Identity => new(Sid, "prueba")
        { ContinuityEvidenceJson = JsonSerializer.Serialize(new { objectGuid = ObjectGuid }) };

    [Fact]
    public async Task DiscoveryKeepsTheOriginalLdapFailureInsteadOfReplacingItWithGenericCoverage()
    {
        await using var server = new LdapServer(_ => "error");
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        var services = new ServiceCollection(); services.AddScoped(_ => new SataxisDbContext(options));
        using var provider = services.BuildServiceProvider();
        var directory = Path.Combine(Path.GetTempPath(), "SATAxisLdapDiscoveryDiagnostic_" + Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["SATAxis:Logging:ExternalErrorsDirectory"] = directory }).Build();
        var errors = new ExternalOperationErrorDiagnostics(provider.GetRequiredService<IServiceScopeFactory>(),
            PartialUpdateSqlFixture.CurrentUser(), configuration, NullLogger<ExternalOperationErrorDiagnostics>.Instance);
        var person = Guid.NewGuid(); var connector = Guid.NewGuid();
        var pattern = AccountNamePolicyTemplate.Parse(new("{{FirstName}}"))
            .Bind(new Dictionary<string, string?> { ["FirstName"] = "prueba" });
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var result = await new AccountDiscoveryComparisonService(typeof(SATAxis.Worker.ExecutionQueueWorker).Assembly.Location)
                .CompareAsync(new ActiveDirectoryAccountIdentityReader(errors, connector).EnumerateAsync(server.Configuration, deadline.Token),
                    [new(person, pattern, "1")], new HashSet<Guid> { person }, deadline.Token);
            Assert.False(result.EnumerationComplete);
            Assert.Empty(result.Matches);
            Assert.NotNull(result.Diagnostic);
            Assert.Equal("LDAP", result.Diagnostic.Context.Provider);
            Assert.Equal(connector, result.Diagnostic.Context.ConnectorId);
            Assert.Equal(((int)ResultCode.Unavailable).ToString(), result.Diagnostic.Causes[0].NativeCode);
            Assert.Equal(result.Diagnostic.Causes.Last().Message, result.Error);
            await using var verify = new SataxisDbContext(options);
            var log = await verify.AuditLogs.SingleAsync();
            Assert.Contains(result.Diagnostic.Id.ToString(), log.NewValuesJson);
            Assert.Equal(1, server.Searches);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("renamed")]
    [InlineData("replaced")]
    [InlineData("sid")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("referral")]
    [InlineData("emptydn")]
    public async Task OneBindKeepsFreshIdentityChecksAndRejectsChangedOrIncompleteEvidence(string change)
    {
        await using var server = new LdapServer(index => index == 2 ? change : "valid");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var connectorId = Guid.NewGuid();
        using var timing = new CertificationPerformanceSession(Guid.NewGuid(), null);
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, connectorId, deadline.Token);
        Assert.True(await session.VerifyAsync(Identity));
        Assert.False(await session.VerifyAsync(Identity));
        Assert.True(await session.VerifyAsync(Identity));
        Assert.Equal(1, server.Binds);
        Assert.Equal(3, server.Searches);
        var report = timing.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "descubrimiento.ad.verificacion.apertura").Invocations);
        Assert.Equal(3, report.Measurements.Single(x => x.Phase == "descubrimiento.ad.verificacion.consulta").Invocations);
        Assert.All(report.Measurements, metric => { Assert.Equal(connectorId, metric.ConnectorId); Assert.Equal(0, metric.InterruptedInvocations); });
        Assert.All(server.SearchBases, value => Assert.Equal("OU=Prueba,DC=example,DC=test", value));
        Assert.All(server.SizeLimits, value => Assert.Equal(2, value));
    }

    [Theory]
    [InlineData("error")]
    [InlineData("disconnect")]
    public async Task LdapFailureDiscardsConnectionWithoutRepeatingTheFailedIdentity(string failure)
    {
        await using var server = new LdapServer(index => index == 1 ? failure : "valid");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var timing = new CertificationPerformanceSession(Guid.NewGuid(), null);
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), deadline.Token);
        if (failure == "error") await Assert.ThrowsAsync<DirectoryOperationException>(() => session.VerifyAsync(Identity));
        else await Assert.ThrowsAsync<LdapException>(() => session.VerifyAsync(Identity));
        Assert.Equal(1, server.Searches);
        Assert.True(await session.VerifyAsync(Identity));
        Assert.Equal(2, server.Binds);
        Assert.Equal(2, server.Searches);
        var query = timing.Finish(Guid.NewGuid(), "Completada").Measurements.Single(x => x.Phase == "descubrimiento.ad.verificacion.consulta");
        Assert.Equal(2, query.Invocations);
        Assert.Equal(1, query.InterruptedInvocations);
    }

    [Fact]
    public async Task CancellationBeforeFirstVerificationDoesNotOpenAConnection()
    {
        await using var server = new LdapServer(_ => "valid");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), cancellation.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.VerifyAsync(Identity));
        Assert.Equal(0, server.Binds);
        Assert.Equal(0, server.Searches);
    }

    [Fact]
    public async Task TimeoutIsPreservedAndNextIdentityOpensAnotherConnection()
    {
        await using var server = new LdapServer(_ => "valid") { HoldResponse = true };
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), deadline.Token);
        var failure = await Assert.ThrowsAsync<LdapException>(() => session.VerifyAsync(Identity));
        Assert.Equal(85, failure.ErrorCode);
        server.ReleaseResponse.TrySetResult();
        Assert.True(await session.VerifyAsync(Identity));
        Assert.Equal(2, server.Binds);
        Assert.Equal(2, server.Searches);
    }

    [Fact]
    public async Task CancellationAbandonsPendingSearchAndDoesNotSendAnother()
    {
        await using var server = new LdapServer(_ => "valid") { HoldResponse = true };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), cancellation.Token);
        var pending = session.VerifyAsync(Identity);
        await server.SearchReceived.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(2)));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.VerifyAsync(Identity));
        Assert.Equal(1, server.Binds);
        Assert.Equal(1, server.Searches);
    }

    [Fact]
    public async Task ConcurrentUseFailsPromptlyWithoutBlockingOrSendingAnotherSearch()
    {
        await using var server = new LdapServer(_ => "valid") { HoldResponse = true };
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), cancellation.Token);
        var pending = session.VerifyAsync(Identity);
        await server.SearchReceived.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(3));
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.VerifyAsync(Identity).WaitAsync(TimeSpan.FromSeconds(1)));
        server.ReleaseResponse.TrySetResult();
        Assert.True(await pending.WaitAsync(TimeSpan.FromSeconds(2)));
        Assert.Equal(1, server.Searches);
    }

    [Fact]
    public async Task SessionFreezesOnlyItsConfigurationAndANewSessionUsesTheNewSource()
    {
        await using var original = new LdapServer(_ => "valid");
        await using var changed = new LdapServer(_ => "valid");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var configuration = original.Configuration;
        using (var session = new ActiveDirectoryAccountIdentityVerificationSession(configuration, null, Guid.NewGuid(), deadline.Token))
        {
            Assert.True(await session.VerifyAsync(Identity));
            configuration["port"] = changed.Configuration["port"];
            Assert.True(await session.VerifyAsync(Identity));
            Assert.Equal(1, original.Binds);
            Assert.Equal(2, original.Searches);
            Assert.Equal(0, changed.Searches);
        }
        using var next = new ActiveDirectoryAccountIdentityVerificationSession(configuration, null, Guid.NewGuid(), deadline.Token);
        Assert.True(await next.VerifyAsync(Identity));
        Assert.Equal(1, changed.Binds);
        next.Dispose();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => next.VerifyAsync(Identity));
        Assert.Equal(1, changed.Searches);
    }

    [Fact]
    public async Task EnumerationAndVerificationPreserveBinarySidAndGuidEvenWhenBytesDecodeAsUtf8()
    {
        await using var server = new LdapServer(_ => "valid");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reader = new ActiveDirectoryAccountIdentityReader();
        var identities = new List<EnumeratedAccountIdentity>();
        await foreach (var identity in reader.EnumerateAsync(server.Configuration, deadline.Token)) identities.Add(identity);
        var enumerated = Assert.Single(identities);
        Assert.Equal(Identity, enumerated);
        using var session = new ActiveDirectoryAccountIdentityVerificationSession(server.Configuration, null, Guid.NewGuid(), deadline.Token);
        Assert.True(await session.VerifyAsync(enumerated));
    }

    [Fact]
    public async Task StandaloneVerificationStillOpensFreshConnectionsAndPreservesDistinguishedName()
    {
        await using var server = new LdapServer(_ => "valid");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        var reader = new ActiveDirectoryAccountIdentityReader();
        for (var i = 0; i < 2; i++)
        {
            var result = await reader.VerifyWithEvidenceAsync(server.Configuration, Identity, deadline.Token);
            Assert.True(result.Verified);
            Assert.Equal("CN=Prueba,OU=Prueba,DC=example,DC=test", result.DistinguishedName);
        }
        Assert.Equal(2, server.Binds);
        Assert.Equal(2, server.Searches);
    }

    // Servidor LDAP de protocolo real, sólo loopback y autenticación anónima.
    // No carga configuración, perfiles, secretos ni objetos de la instalación.
    private sealed class LdapServer : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Func<int, string> _reply;
        private readonly Task _serving;
        private readonly List<Task> _clients = [];
        private int _binds, _searches;
        internal int Binds => Volatile.Read(ref _binds);
        internal int Searches => Volatile.Read(ref _searches);
        internal bool HoldResponse { get; init; }
        internal Channel<int> SearchReceived { get; } = Channel.CreateUnbounded<int>();
        internal TaskCompletionSource ReleaseResponse { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal List<string> SearchBases { get; } = [];
        internal List<int> SizeLimits { get; } = [];
        internal Dictionary<string, string> Configuration => new()
        {
            ["server"] = "127.0.0.1", ["port"] = ((IPEndPoint)_listener.LocalEndpoint).Port.ToString(),
            ["baseDn"] = "OU=Prueba,DC=example,DC=test", ["ldapAuthentication"] = "Anonymous", ["timeoutSeconds"] = "5"
        };

        internal LdapServer(Func<int, string> reply)
        {
            _reply = reply;
            _listener.Start();
            _serving = AcceptAsync();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (!_stop.IsCancellationRequested)
                    _clients.Add(ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token)));
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            try
            {
                var stream = client.GetStream();
                while (!_stop.IsCancellationRequested)
                {
                    var header = new byte[2];
                    await stream.ReadExactlyAsync(header, _stop.Token);
                    Assert.Equal(0x30, header[0]);
                    var length = (int)header[1];
                    if ((length & 0x80) != 0)
                    {
                        var encoded = new byte[length & 0x7f];
                        await stream.ReadExactlyAsync(encoded, _stop.Token);
                        length = encoded.Aggregate(0, (value, next) => (value << 8) | next);
                    }
                    var body = new byte[length];
                    await stream.ReadExactlyAsync(body, _stop.Token);
                    var message = new AsnReader(body, AsnEncodingRules.BER);
                    var id = (int)message.ReadInteger();
                    var tag = message.PeekTag();
                    if (tag.TagValue == 0)
                    {
                        Interlocked.Increment(ref _binds);
                        await stream.WriteAsync(Result(id, 1, ResultCode.Success), _stop.Token);
                    }
                    else if (tag.TagValue == 3)
                    {
                        var search = message.ReadSequence(new Asn1Tag(TagClass.Application, 3, true));
                        SearchBases.Add(Encoding.UTF8.GetString(search.ReadOctetString()));
                        Assert.Equal(SearchScope.Subtree, search.ReadEnumeratedValue<SearchScope>());
                        _ = search.ReadEnumeratedValue<DereferenceAlias>();
                        SizeLimits.Add((int)search.ReadInteger());
                        var index = Interlocked.Increment(ref _searches);
                        SearchReceived.Writer.TryWrite(index);
                        if (HoldResponse) await ReleaseResponse.Task.WaitAsync(_stop.Token);
                        var mode = _reply(index);
                        if (mode == "disconnect") return;
                        if (mode is not ("missing" or "error" or "referral"))
                        {
                            await stream.WriteAsync(Entry(id, mode), _stop.Token);
                            if (mode == "duplicate") await stream.WriteAsync(Entry(id, mode), _stop.Token);
                        }
                        if (mode == "referral")
                        {
                            var referral = new AsnWriter(AsnEncodingRules.BER);
                            using (referral.PushSequence())
                            {
                                referral.WriteInteger(id);
                                using (referral.PushSequence(new Asn1Tag(TagClass.Application, 19, true)))
                                    referral.WriteOctetString(Encoding.UTF8.GetBytes("ldap://127.0.0.1/DC=other"));
                            }
                            await stream.WriteAsync(referral.Encode(), _stop.Token);
                        }
                        await stream.WriteAsync(Result(id, 5, mode == "error" ? ResultCode.Unavailable : ResultCode.Success, paged: true), _stop.Token);
                    }
                    else if (tag.TagValue is 2 or 16) return; // Unbind o Abandon.
                    else throw new InvalidOperationException("Solicitud LDAP inesperada en la prueba.");
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
            catch (IOException) { } // El cliente puede cerrar o abandonar la búsqueda.
        }

        private static byte[] Result(int id, int operation, ResultCode code, bool paged = false)
        {
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence())
            {
                writer.WriteInteger(id);
                using (writer.PushSequence(new Asn1Tag(TagClass.Application, operation, true)))
                {
                    writer.WriteEnumeratedValue(code);
                    writer.WriteOctetString([]);
                    writer.WriteOctetString([]);
                }
                if (paged)
                {
                    using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true)))
                    using (writer.PushSequence())
                    {
                        writer.WriteOctetString(Encoding.UTF8.GetBytes("1.2.840.113556.1.4.319"));
                        var value = new AsnWriter(AsnEncodingRules.BER);
                        using (value.PushSequence()) { value.WriteInteger(0); value.WriteOctetString([]); }
                        writer.WriteOctetString(value.Encode());
                    }
                }
            }
            return writer.Encode();
        }

        private static byte[] Entry(int id, string mode)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Esta prueba LDAP requiere Windows.");
            var writer = new AsnWriter(AsnEncodingRules.BER);
            using (writer.PushSequence())
            {
                writer.WriteInteger(id);
                using (writer.PushSequence(new Asn1Tag(TagClass.Application, 4, true)))
                {
                    writer.WriteOctetString(Encoding.UTF8.GetBytes(mode == "emptydn" ? "" : "CN=Prueba,OU=Prueba,DC=example,DC=test"));
                    using (writer.PushSequence())
                    {
                        var sid = new SecurityIdentifier(mode == "sid" ? "S-1-5-21-111-222-333-1002" : Sid);
                        var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0);
                        Attribute("objectSid", bytes);
                        Attribute("objectGUID", (mode == "replaced" ? Guid.Empty : Guid.Parse(ObjectGuid)).ToByteArray());
                        Attribute("sAMAccountName", Encoding.UTF8.GetBytes(mode == "renamed" ? "otro" : "prueba"));
                    }
                }
            }
            return writer.Encode();
            void Attribute(string name, byte[] value)
            {
                using (writer.PushSequence())
                {
                    writer.WriteOctetString(Encoding.UTF8.GetBytes(name));
                    using (writer.PushSetOf()) writer.WriteOctetString(value);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _serving.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.WhenAll(_clients).WaitAsync(TimeSpan.FromSeconds(3));
            _listener.Stop();
            _stop.Dispose();
        }
    }
}
