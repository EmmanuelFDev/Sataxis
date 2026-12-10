using System.Text;
using Microsoft.Extensions.Configuration;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportArtifactStoreTests
{
    [Fact]
    public async Task WritesSequentialChunksWithoutRequiringACompletePayload()
    {
        var root = Path.Combine(Path.GetTempPath(), "sataxis-report-artifacts", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            var buffer = new byte[8192];
            Array.Fill<byte>(buffer, 65);
            var reference = await store.WriteAsync(Guid.NewGuid(), "CSV", async (output, token) =>
            {
                for (var index = 0; index < 128; index++) await output.WriteAsync(buffer, token);
            });
            await using var input = await store.OpenReadAsync(reference);
            Assert.NotNull(input);
            Assert.Equal(1_048_576, input.Length);
            Assert.Equal(65, input.ReadByte());
            Assert.Empty(Directory.EnumerateFiles(root, "*.tmp-*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NeverPublishesAPartialArtifactWhenTheWriterFailsOrIsCancelled(bool cancel)
    {
        var root = Path.Combine(Path.GetTempPath(), "sataxis-report-artifacts", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ReportArtifactStore(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?> { ["SATAxis:ReportExports:Path"] = root }).Build());
            using var cancellation = new CancellationTokenSource();
            async Task Write(Stream output, CancellationToken token)
            {
                await output.WriteAsync(new byte[] { 1, 2, 3 }, token);
                if (cancel) cancellation.Cancel();
                else throw new IOException("Fallo de escritura sintético.");
            }
            if (cancel)
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.WriteAsync(Guid.NewGuid(), "CSV", Write, cancellation.Token));
            else
                await Assert.ThrowsAsync<IOException>(() => store.WriteAsync(Guid.NewGuid(), "CSV", Write));
            Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task WritesAnOpaqueReferenceAndReadsTheGeneratedArtifact()
    {
        var root = Path.Combine(Path.GetTempPath(), "sataxis-report-artifacts", Guid.NewGuid().ToString("N"));
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["SATAxis:ReportExports:Path"] = root
                })
                .Build();
            var store = new ReportArtifactStore(configuration);

            var reportId = Guid.NewGuid();
            var reference = await store.WriteAsync(reportId, "CSV", "persona,estado\nAna,Activa");
            var lateReference = await store.WriteAsync(reportId, "CSV", "resultado de otro intento");

            Assert.StartsWith("artifact:", reference, StringComparison.Ordinal);
            Assert.NotEqual(reference, lateReference);
            await using var stream = await store.OpenReadAsync(reference);
            Assert.NotNull(stream);
            using var reader = new StreamReader(stream!, Encoding.UTF8);
            Assert.Equal("persona,estado\nAna,Activa", await reader.ReadToEndAsync());
            await using var lateStream = await store.OpenReadAsync(lateReference);
            Assert.NotNull(lateStream);
            using var lateReader = new StreamReader(lateStream!, Encoding.UTF8);
            Assert.Equal("resultado de otro intento", await lateReader.ReadToEndAsync());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RejectsReferencesOutsideTheConfiguredStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "sataxis-report-artifacts", Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SATAxis:ReportExports:Path"] = root
            })
            .Build();
        var store = new ReportArtifactStore(configuration);

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.OpenReadAsync("artifact:../../outside.csv"));
    }
}
