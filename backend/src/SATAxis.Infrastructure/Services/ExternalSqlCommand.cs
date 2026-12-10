using System.Data;
using System.Data.Common;
using System.Data.Odbc;
using Microsoft.Data.SqlClient;

namespace SATAxis.Infrastructure.Services;

internal static class ExternalSqlCommand
{
    internal static async Task OpenAsync(DbConnection connection, CancellationToken token)
    {
        if (connection is OdbcConnection)
            await Task.Run(connection.Open, token);
        else
            await connection.OpenAsync(token);
        token.ThrowIfCancellationRequested();
    }

    internal static async Task<DbDataReader> ExecuteReaderAsync(DbCommand command, CommandBehavior behavior, CancellationToken token)
    {
        if (command is not OdbcCommand) return await command.ExecuteReaderAsync(behavior, token);
        return await Task.Run(() => command.ExecuteReader(behavior), token);
    }

    internal static async Task ExecuteNonQueryAsync(DbCommand command, CancellationToken token)
    {
        using var cancellation = CancelOnRequest(command, token);
        if (command is OdbcCommand)
            await Task.Run(command.ExecuteNonQuery, token);
        else
            await command.ExecuteNonQueryAsync(token);
        token.ThrowIfCancellationRequested();
    }

    internal static IDisposable CancelOnRequest(DbCommand command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return command is OdbcCommand
            ? token.Register(static state =>
            {
                try { ((OdbcCommand)state!).Cancel(); }
                catch (Exception exception) when (exception is OdbcException or InvalidOperationException) { }
            }, command)
            : default(CancellationTokenRegistration);
    }

    internal static void Bind(DbCommand command, IReadOnlyList<ExternalSqlParameter> parameters)
    {
        if (command is SqlCommand sql)
        {
            foreach (var value in parameters)
                sql.Parameters.Add(new SqlParameter(value.Name, value.SqlType, value.Size) { Value = value.Value });
            return;
        }

        OdbcConnectorTransport.Bind((OdbcCommand)command, parameters);
    }
}

internal sealed record ExternalSqlParameter(string Name, SqlDbType SqlType, object Value, int Size = 0);
