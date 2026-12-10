using System.Collections;
using System.Buffers;
using System.Data;
using System.Data.Common;
using System.Text;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace SATAxis.Infrastructure.Persistence;

// Se activa en ventanas de reportes/listados y en contratos completos con límite.
// Incluye sus consultas auxiliares y el buffering que pueda hacer EF al reintentar.
internal sealed class ReportReadBudget : IDisposable
{
    private static readonly AsyncLocal<ReportReadBudget?> Active = new();
    private const long BatchBytes = 16 * 1024 * 1024;
    internal const long RowBytes = 4 * 1024 * 1024;
    private readonly ReportReadBudget? _previous;
    private readonly bool _accumulate;
    private readonly long _capacity;
    private long _remaining;
    internal static ReportReadBudget? Current => Active.Value;
    internal bool WindowExceeded { get; private set; }
    internal bool HasSpareCapacity => _remaining >= _capacity * 3 / 4;

    private ReportReadBudget(bool accumulate = true, bool activate = true, long maximumBatchBytes = BatchBytes)
    {
        if (maximumBatchBytes < BatchBytes || maximumBatchBytes > 64L * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(maximumBatchBytes), "La capacidad de una ventana debe estar entre 16 y 64 MiB.");
        _previous = Active.Value;
        _accumulate = accumulate;
        _capacity = maximumBatchBytes;
        _remaining = maximumBatchBytes;
        if (activate) Active.Value = this;
    }

    internal static ReportReadBudget Begin() => new();
    internal static ReportReadBudget BeginForWindow(long maximumBatchBytes) => new(maximumBatchBytes: maximumBatchBytes);
    public void Dispose() => Active.Value = _previous;

    internal void Charge(long bytes)
    {
        if (_accumulate && Interlocked.Add(ref _remaining, -bytes) < 0)
        {
            WindowExceeded = true;
            throw Capacity();
        }
    }

    internal static InvalidOperationException Capacity() => new(
        "Las relaciones o textos de una ventana del reporte superan la capacidad de lectura. Reduzca el tamaño de página o el alcance del reporte. No se generó una entrega parcial.");

    internal static async Task<DbDataReader> ExecuteReaderAsync(DbCommand command, CancellationToken ct)
    {
        var budget = Current;
        return budget is null ? await command.ExecuteReaderAsync(ct)
            : new BudgetReader(await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct), budget, command, ct);
    }

    internal static async Task<DbDataReader> ExecuteRowStreamAsync(DbCommand command, CancellationToken ct)
        => new BudgetReader(await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct),
            new ReportReadBudget(accumulate: false, activate: false), command, ct);

    internal sealed class Interceptor : DbCommandInterceptor
    {
        internal static readonly Interceptor Instance = new();

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result) => Current is { } budget && !result.HasResult
                ? InterceptionResult<DbDataReader>.SuppressWithResult(new BudgetReader(command.ExecuteReader(CommandBehavior.SequentialAccess), budget, command, CancellationToken.None))
                : result;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            => Current is not null && !result.HasResult
                ? InterceptionResult<DbDataReader>.SuppressWithResult(await ExecuteReaderAsync(command, cancellationToken)) : result;
    }

    // Conserva una sola fila acotada. EF puede leer sus columnas fuera de orden
    // sin obligar a SqlClient a almacenar previamente un LOB completo.
    private sealed class BudgetReader(DbDataReader reader, ReportReadBudget budget, DbCommand command, CancellationToken token) : DbDataReader
    {
        // GetChars conserva la lectura secuencial por bloques sin crear un lector
        // y tareas por cada celda LOB. Cancelar el comando interrumpe también la
        // espera síncrona del proveedor; los bloques siguen teniendo tamaño fijo.
        private readonly CancellationTokenRegistration _cancellation = token.Register(static state =>
        {
            try { ((DbCommand)state!).Cancel(); }
            catch (Exception error) when (error is DbException or InvalidOperationException)
            { /* La conexión puede haberse cerrado al cancelar. */ }
        }, command);
        private object[] _values = [];
        private bool[]? _textColumns;
        private bool[]? _binaryColumns;
        private bool[]? _boundedColumns;
        private char[]? _characters;
        private byte[]? _bytes;

        private bool IsBoundedColumn(int ordinal)
        {
            _boundedColumns ??= reader.GetColumnSchema().Select(column => column.ColumnSize is >= 0 and <= 8192).ToArray();
            return _boundedColumns[ordinal];
        }

        private async ValueTask<bool> ReadRowAsync(bool asynchronous, CancellationToken ct)
        {
            var hasRow = asynchronous ? await reader.ReadAsync(ct) : reader.Read();
            if (!hasRow) { _values = []; return false; }
            if (reader.FieldCount > 256) throw Capacity();
            budget.Charge(512 + 32 * reader.FieldCount);
            _values = new object[reader.FieldCount];
            _textColumns ??= Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetFieldType(i) == typeof(string)).ToArray();
            _binaryColumns ??= Enumerable.Range(0, reader.FieldCount).Select(i => reader.GetFieldType(i) == typeof(byte[])).ToArray();
            long rowBytes = 0;
            void Charge(long bytes)
            {
                rowBytes += bytes;
                if (rowBytes > RowBytes) throw Capacity();
                budget.Charge(bytes);
            }
            for (var index = 0; index < reader.FieldCount; index++)
            {
                if (reader.IsDBNull(index)) { _values[index] = DBNull.Value; continue; }
                if (_textColumns[index])
                {
                    if (IsBoundedColumn(index))
                    {
                        var value = reader.GetString(index); Charge(2L * value.Length); _values[index] = value;
                        continue;
                    }
                    var text = new StringBuilder();
                    var characters = _characters ??= ArrayPool<char>.Shared.Rent(8192);
                    var chunkSize = 256;
                    long offset = 0;
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        int length;
                        try { length = checked((int)reader.GetChars(index, offset, characters, 0, chunkSize)); }
                        catch (DbException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
                        if (length == 0) break;
                        Charge(2L * length); text.Append(characters, 0, length);
                        offset += length;
                        if (length == chunkSize) chunkSize = Math.Min(8192, chunkSize * 2);
                    }
                    _values[index] = text.ToString();
                }
                else if (_binaryColumns[index])
                {
                    if (IsBoundedColumn(index))
                    {
                        var value = reader.GetFieldValue<byte[]>(index); Charge(value.Length); _values[index] = value;
                        continue;
                    }
                    using var content = new MemoryStream();
                    var bytes = _bytes ??= ArrayPool<byte>.Shared.Rent(8192);
                    long offset = 0;
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        int length;
                        try { length = checked((int)reader.GetBytes(index, offset, bytes, 0, 8192)); }
                        catch (DbException) when (ct.IsCancellationRequested) { throw new OperationCanceledException(ct); }
                        if (length == 0) break;
                        Charge(length); content.Write(bytes, 0, length);
                        offset += length;
                    }
                    _values[index] = content.ToArray();
                }
                else _values[index] = reader.GetValue(index);
            }
            return true;
        }

        public override bool Read() => ReadRowAsync(false, CancellationToken.None).GetAwaiter().GetResult();
        public override Task<bool> ReadAsync(CancellationToken cancellationToken) => ReadRowAsync(true, cancellationToken).AsTask();
        private void ResetResult() { _values = []; _textColumns = null; _binaryColumns = null; _boundedColumns = null; }
        public override bool NextResult() { ResetResult(); return reader.NextResult(); }
        public override async Task<bool> NextResultAsync(CancellationToken cancellationToken) { ResetResult(); return await reader.NextResultAsync(cancellationToken); }
        public override object this[int ordinal] => GetValue(ordinal);
        public override object this[string name] => GetValue(GetOrdinal(name));
        public override object GetValue(int ordinal) => _values[ordinal];
        public override T GetFieldValue<T>(int ordinal) => (T)GetValue(ordinal);
        public override Task<T> GetFieldValueAsync<T>(int ordinal, CancellationToken cancellationToken) => Task.FromResult(GetFieldValue<T>(ordinal));
        public override int GetValues(object[] values) { var count = Math.Min(values.Length, _values.Length); Array.Copy(_values, values, count); return count; }
        public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;
        public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) => Task.FromResult(IsDBNull(ordinal));
        public override string GetString(int ordinal) => GetFieldValue<string>(ordinal);
        public override bool GetBoolean(int ordinal) => GetFieldValue<bool>(ordinal);
        public override byte GetByte(int ordinal) => GetFieldValue<byte>(ordinal);
        public override char GetChar(int ordinal) => GetFieldValue<char>(ordinal);
        public override DateTime GetDateTime(int ordinal) => GetFieldValue<DateTime>(ordinal);
        public override decimal GetDecimal(int ordinal) => GetFieldValue<decimal>(ordinal);
        public override double GetDouble(int ordinal) => GetFieldValue<double>(ordinal);
        public override float GetFloat(int ordinal) => GetFieldValue<float>(ordinal);
        public override Guid GetGuid(int ordinal) => GetFieldValue<Guid>(ordinal);
        public override short GetInt16(int ordinal) => GetFieldValue<short>(ordinal);
        public override int GetInt32(int ordinal) => GetFieldValue<int>(ordinal);
        public override long GetInt64(int ordinal) => GetFieldValue<long>(ordinal);
        public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length)
        {
            var value = GetString(ordinal); if (buffer is null) return value.Length;
            var count = (int)Math.Min(length, Math.Max(0, value.Length - dataOffset));
            value.CopyTo(checked((int)dataOffset), buffer, bufferOffset, count); return count;
        }
        public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length)
        {
            var value = GetFieldValue<byte[]>(ordinal); if (buffer is null) return value.Length;
            var count = (int)Math.Min(length, Math.Max(0, value.Length - dataOffset));
            Array.Copy(value, dataOffset, buffer, bufferOffset, count); return count;
        }
        public override TextReader GetTextReader(int ordinal) => new StringReader(GetString(ordinal));
        public override Stream GetStream(int ordinal) => new MemoryStream(GetFieldValue<byte[]>(ordinal), writable: false);
        public override int FieldCount => reader.FieldCount;
        public override int VisibleFieldCount => reader.VisibleFieldCount;
        public override int Depth => reader.Depth;
        public override bool HasRows => reader.HasRows;
        public override bool IsClosed => reader.IsClosed;
        public override int RecordsAffected => reader.RecordsAffected;
        public override string GetDataTypeName(int ordinal) => reader.GetDataTypeName(ordinal);
        public override Type GetFieldType(int ordinal) => reader.GetFieldType(ordinal);
        public override string GetName(int ordinal) => reader.GetName(ordinal);
        public override int GetOrdinal(string name) => reader.GetOrdinal(name);
        public override DataTable? GetSchemaTable() => reader.GetSchemaTable();
        public override IEnumerator GetEnumerator() => new DbEnumerator(this, closeReader: false);
        private void ReturnBuffers()
        {
            var characters = Interlocked.Exchange(ref _characters, null);
            if (characters is not null) ArrayPool<char>.Shared.Return(characters, clearArray: true);
            var bytes = Interlocked.Exchange(ref _bytes, null);
            if (bytes is not null) ArrayPool<byte>.Shared.Return(bytes, clearArray: true);
        }
        public override void Close()
        {
            try { _cancellation.Dispose(); reader.Close(); }
            finally { ReturnBuffers(); }
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _cancellation.Dispose(); reader.Dispose(); }
                finally { ReturnBuffers(); }
            }
            base.Dispose(disposing);
        }
        public override async ValueTask DisposeAsync()
        {
            try { _cancellation.Dispose(); await reader.DisposeAsync(); }
            finally { ReturnBuffers(); }
        }
    }
}
