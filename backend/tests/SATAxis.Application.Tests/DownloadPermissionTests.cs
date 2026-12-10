using SATAxis.Api.Security;

namespace SATAxis.Application.Tests;

public sealed class DownloadPermissionTests
{
    [Fact]
    public async Task ActiveDownloadStopsBeforeWritingTheNextBlockOnRevocation()
    {
        var allowed = true;
        var validations = 0;
        await using var content = new MemoryStream(new byte[AuthorizedDownloadStream.BytesPerValidation + 1]);
        await using var stream = new AuthorizedDownloadStream(content, _ =>
        {
            validations++;
            return allowed ? Task.CompletedTask : Task.FromException(new DownloadAuthorizationLostException());
        });

        var buffer = new byte[AuthorizedDownloadStream.BytesPerValidation + 1];
        Assert.Equal(AuthorizedDownloadStream.BytesPerValidation, await stream.ReadAsync(buffer.AsMemory()));
        Assert.Equal(1, validations);

        allowed = false;
        await Assert.ThrowsAsync<DownloadAuthorizationLostException>(() => stream.ReadAsync(buffer.AsMemory()).AsTask());
        Assert.Equal(AuthorizedDownloadStream.BytesPerValidation, content.Position);
        Assert.Equal(2, validations);
    }

    [Fact]
    public async Task SlowDownloadRevalidatesByElapsedTimeAndDisposesItsContent()
    {
        var clock = new DownloadClock();
        var validations = 0;
        var content = new MemoryStream(new byte[] { 1, 2, 3 });
        await using (var stream = new AuthorizedDownloadStream(content, _ =>
        {
            validations++;
            return Task.CompletedTask;
        }, clock))
        {
            var buffer = new byte[1];
            Assert.Equal(1, await stream.ReadAsync(buffer.AsMemory()));
            Assert.Equal((byte)1, buffer[0]);
            Assert.Equal(1, await stream.ReadAsync(buffer.AsMemory()));
            Assert.Equal((byte)2, buffer[0]);
            Assert.Equal(1, validations);

            clock.Advance(AuthorizedDownloadStream.ValidationInterval);
            Assert.Equal(1, await stream.ReadAsync(buffer.AsMemory()));
            Assert.Equal((byte)3, buffer[0]);
            Assert.Equal(0, await stream.ReadAsync(buffer.AsMemory()));
            Assert.Equal(2, validations);
        }

        Assert.False(content.CanRead);
    }

    private sealed class DownloadClock : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _timestamp;
        public void Advance(TimeSpan delay) => _timestamp += delay.Ticks;
    }
}
