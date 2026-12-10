using SATAxis.Infrastructure.Diagnostics;

namespace SATAxis.Application.Tests;

public sealed class CertificationPerformanceSessionTests
{
    [Fact]
    public void MeasuresWithMonotonicClockAndAggregatesByConnectorWithoutDoubleDisposal()
    {
        var clock = new MeasurementClock();
        var connector = Guid.NewGuid();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), Guid.NewGuid(), clock);
        using (var first = CertificationPerformanceSession.Measure("captura.verificacion", connector))
        {
            clock.Advance(12);
            first!.Complete(3);
            first.Dispose();
        }
        using (var second = CertificationPerformanceSession.Measure("captura.verificacion", connector))
        {
            clock.MoveUtcBackwards();
            clock.Advance(8);
            second!.Complete(2);
        }
        using (CertificationPerformanceSession.Measure("captura.verificacion", Guid.NewGuid()))
            clock.Advance(4);

        var report = session.Finish(Guid.NewGuid(), "Completada");
        var measure = Assert.Single(report.Measurements.Where(x => x.ConnectorId == connector));
        Assert.Equal(2, measure.Invocations);
        Assert.Equal(0, measure.InterruptedInvocations);
        Assert.Equal(5, measure.Items);
        Assert.Equal(20, measure.ElapsedMilliseconds);
        Assert.Equal(12, measure.MaximumMilliseconds);
        Assert.Equal(24, report.ElapsedMilliseconds);
        Assert.Equal(1, report.Measurements.Single(x => x.ConnectorId != connector).InterruptedInvocations);
        Assert.False(string.IsNullOrWhiteSpace(report.AssemblyVersion));
        Assert.NotEqual(Guid.Empty, report.ModuleVersionId);
    }

    [Fact]
    public async Task ParallelExecutionsAndNestedSessionsKeepTheirOwnMeasurements()
    {
        using var outer = new CertificationPerformanceSession(Guid.NewGuid(), null);
        using (var nested = new CertificationPerformanceSession(Guid.NewGuid(), null))
        {
            using (var scope = CertificationPerformanceSession.Measure("anidada")) scope!.Complete();
            Assert.Single(nested.Finish(Guid.NewGuid(), "Completada").Measurements);
        }
        using (var scope = CertificationPerformanceSession.Measure("exterior")) scope!.Complete();
        var reports = await Task.WhenAll(Enumerable.Range(0, 8).Select(async index =>
        {
            using var own = new CertificationPerformanceSession(Guid.NewGuid(), Guid.NewGuid());
            using (var scope = CertificationPerformanceSession.Measure($"ejecucion.{index}"))
            {
                await Task.Yield();
                scope!.Complete();
            }
            return own.Finish(Guid.NewGuid(), "Completada");
        }));
        Assert.All(reports, report => Assert.Single(report.Measurements));
        Assert.Equal(8, reports.Select(x => x.Measurements.Single().Phase).Distinct().Count());
        Assert.Equal("exterior", Assert.Single(outer.Finish(Guid.NewGuid(), "Completada").Measurements).Phase);
    }

    [Fact]
    public async Task CancellationKeepsTheOriginalExceptionAndMarksTheActiveStageInterrupted()
    {
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        session.StartStage("etapa.preparacion");
        session.StartStage("etapa.captura");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var original = new OperationCanceledException("Cancelación de prueba", cancellation.Token);
        var actual = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            CertificationPerformanceSession.MeasureAsync<int>("captura.lectura", null, () => throw original));
        Assert.Same(original, actual);
        var report = session.Finish(Guid.NewGuid(), "Cancelada");
        Assert.Equal(0, report.Measurements.Single(x => x.Phase == "etapa.preparacion").InterruptedInvocations);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "etapa.captura").InterruptedInvocations);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "captura.lectura").InterruptedInvocations);
    }

    [Fact]
    public void BoundsCardinalityAndReportsOmittedMeasurements()
    {
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        for (var index = 0; index < 600; index++)
        {
            using var measurement = CertificationPerformanceSession.Measure("fuente", Guid.NewGuid());
            measurement!.Complete();
        }
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(512, report.Measurements.Count);
        Assert.Equal(88, report.DroppedMeasurements);
    }

    [Fact]
    public async Task DoesNotCreateMeasurementsOutsideCertificationOrAfterFinishing()
    {
        Assert.Null(CertificationPerformanceSession.Measure("fuera"));
        Assert.Equal(42, await CertificationPerformanceSession.MeasureAsync("fuera", null, () => Task.FromResult(42)));
        using (var session = new CertificationPerformanceSession(Guid.NewGuid(), null))
        {
            session.Finish(Guid.NewGuid(), "Completada");
            Assert.Null(CertificationPerformanceSession.Measure("terminada"));
        }
        Assert.Null(CertificationPerformanceSession.Measure("fuera"));
    }

    [Fact]
    public void DetectionDetailPreservesTheHistoricalAggregateWhenCardinalityIsFull()
    {
        var clock = new MeasurementClock();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null, clock);
        for (var i = 0; i < 511; i++)
        {
            using var item = CertificationPerformanceSession.Measure("prueba." + i);
            item!.Complete();
        }
        using (var detection = CertificationPerformanceSession.MeasureIdentityDetection("ef", Guid.NewGuid()))
        {
            clock.Advance(12);
            detection!.Complete();
        }
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(512, report.Measurements.Count);
        Assert.Equal(1, report.DroppedMeasurements);
        Assert.Equal(12, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").ElapsedMilliseconds);
        Assert.DoesNotContain(report.Measurements, x => x.Phase == "identidad.persistencia.deteccion.ef");
    }

    private sealed class MeasurementClock : TimeProvider
    {
        private long _milliseconds;
        private DateTimeOffset _utc = new(2026, 10, 14, 0, 0, 0, TimeSpan.Zero);
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;
        public override DateTimeOffset GetUtcNow() => _utc;
        internal void Advance(long milliseconds) { _milliseconds += milliseconds; _utc = _utc.AddMilliseconds(milliseconds); }
        internal void MoveUtcBackwards() => _utc = _utc.AddHours(-1);
    }
}
