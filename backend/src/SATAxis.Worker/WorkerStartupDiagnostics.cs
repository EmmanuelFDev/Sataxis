using System.Diagnostics;
using System.Collections.Concurrent;

namespace SATAxis.Worker;

internal static class WorkerStartupDiagnostics
{
    private static readonly Stopwatch Elapsed = Stopwatch.StartNew();
    private static readonly ConcurrentQueue<(string Message, bool Failed)> Pending = new();
    private static int _eventLogEnabled;
    internal const string EventSource = "SATAxis.Worker";

    internal static void Record(string stage, bool failed = false)
    {
        var message = $"SATAxis Worker. PID={Environment.ProcessId}; etapa={stage}; transcurrido={Elapsed.ElapsedMilliseconds} ms.";
        if (Volatile.Read(ref _eventLogEnabled) == 0)
        {
            Pending.Enqueue((message, failed));
            while (Pending.Count > 16) Pending.TryDequeue(out _);
            return; // Ningún acceso a registro/EventLog antes de conectar con SCM.
        }
        Write(message, failed);
    }

    internal static void EnableEventLog()
    {
        Interlocked.Exchange(ref _eventLogEnabled, 1);
        while (Pending.TryDequeue(out var entry)) Write(entry.Message, entry.Failed);
    }

    private static void Write(string message, bool failed)
    {
        try
        {
            if (OperatingSystem.IsWindows() && EventLog.SourceExists(EventSource))
                EventLog.WriteEntry(EventSource, message, failed ? EventLogEntryType.Error : EventLogEntryType.Information);
            else
                Console.Error.WriteLine(message);
        }
        catch
        {
            // Un fallo de diagnóstico no debe impedir el arranque ni crear el origen
            // con la identidad runtime; el instalador lo prepara con sus permisos.
            try { Console.Error.WriteLine(message); } catch { }
        }
    }
}
