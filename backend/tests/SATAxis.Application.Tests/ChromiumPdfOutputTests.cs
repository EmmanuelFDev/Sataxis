using System.Text;
using System.Text.Json;
using SATAxis.Worker.Reports;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class ChromiumPdfOutputTests
{
    [Fact]
    public async Task OutputPreservesAllChunksAndClosesTheBrowserStream()
    {
        var calls = new List<string>();
        var chunks = new Queue<JsonElement>([
            JsonSerializer.SerializeToElement(new { data = Convert.ToBase64String(new byte[] { 0, 255, 42 }), base64Encoded = true, eof = false }),
            JsonSerializer.SerializeToElement(new { data = "á fin", base64Encoded = false, eof = true })
        ]);
        Task<JsonElement?> Send(string method, Dictionary<string, object> args)
        {
            calls.Add(method);
            Assert.Equal("own-stream", args["handle"]);
            if (method == "IO.close") return Task.FromResult<JsonElement?>(null);
            Assert.Equal(65536, args["size"]);
            return Task.FromResult<JsonElement?>(chunks.Dequeue());
        }
        var result = await ChromiumPdfOutput.ReadAsync(Send, "own-stream", 32, default);
        Assert.Equal(new byte[] { 0, 255, 42 }.Concat(Encoding.UTF8.GetBytes("á fin")), result);
        Assert.Equal(new[] { "IO.read", "IO.read", "IO.close" }, calls);
    }

    [Fact]
    public async Task OutputOverCapacityStopsBeforeReadingTheRemainingDocument()
    {
        var reads = 0;
        var closes = 0;
        Task<JsonElement?> Send(string method, Dictionary<string, object> args)
        {
            if (method == "IO.close") { closes++; return Task.FromResult<JsonElement?>(null); }
            reads++;
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                { data = Convert.ToBase64String(new byte[4]), base64Encoded = true, eof = reads == 1000 }));
        }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ChromiumPdfOutput.ReadAsync(Send, "own-stream", 7, default));
        Assert.Contains("capacidad", error.Message);
        Assert.Equal(2, reads);
        Assert.Equal(1, closes);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationAndInvalidChunksCloseTheBrowserStream(bool cancelled)
    {
        using var stop = new CancellationTokenSource();
        var closes = 0;
        Task<JsonElement?> Send(string method, Dictionary<string, object> args)
        {
            if (method == "IO.close") { closes++; return Task.FromResult<JsonElement?>(null); }
            if (cancelled) stop.Cancel();
            return Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(new
                { data = cancelled ? "YQ==" : "invalid base64", base64Encoded = true, eof = false }));
        }
        if (cancelled)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ChromiumPdfOutput.ReadAsync(Send, "own-stream", 32, stop.Token));
        else
            await Assert.ThrowsAsync<InvalidOperationException>(() => ChromiumPdfOutput.ReadAsync(Send, "own-stream", 32, stop.Token));
        Assert.Equal(1, closes);
    }

    [Fact]
    public async Task SharedRenderSlotRejectsCancelledWaitersAndCanBeReleasedOnlyOnce()
    {
        using var first = await ChromiumPdfOutput.AcquireAsync(default);
        using var stop = new CancellationTokenSource();
        var waiting = ChromiumPdfOutput.AcquireAsync(stop.Token);
        Assert.False(waiting.IsCompleted);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await waiting);
        first.Dispose();
        first.Dispose();
        using var recovered = await ChromiumPdfOutput.AcquireAsync(default);
    }
}
