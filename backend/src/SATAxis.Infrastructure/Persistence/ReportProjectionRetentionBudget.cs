using System.Text.Json;

namespace SATAxis.Infrastructure.Persistence;

// Cuenta resultados retenidos entre ventanas SQL; los presupuestos de cada lector
// no cubren por sí solos una colección que acumula muchas de esas ventanas.
internal sealed class ReportProjectionRetentionBudget : IDisposable
{
    private static readonly AsyncLocal<ReportProjectionRetentionBudget?> Active=new();
    private static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web);
    private readonly ReportProjectionRetentionBudget? _previous=Active.Value;
    private long _remaining=16L*1024*1024;
    internal bool Exceeded {get;private set;}
    private ReportProjectionRetentionBudget()=>Active.Value=this;
    internal static ReportProjectionRetentionBudget Begin()=>new();
    internal static ReportProjectionRetentionBudget? BeginIfNone()=>Active.Value is null?new():null;
    internal static void Charge<T>(T value)
    {
        if(Active.Value is not { } budget) return;
        var bytes=JsonSerializer.SerializeToUtf8Bytes(value,Json);
        budget.ChargeBytes(bytes.LongLength*2+256);
    }
    internal void ChargeBytes(long bytes)
    {
        if(Interlocked.Add(ref _remaining,-bytes)>=0) return;
        Exceeded=true;
        throw ReportReadBudget.Capacity();
    }
    public void Dispose()=>Active.Value=_previous;
}
