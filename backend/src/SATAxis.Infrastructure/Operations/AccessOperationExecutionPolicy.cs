using SATAxis.Domain.Entities;
using System.DirectoryServices.Protocols;
using System.Net.Sockets;
using SATAxis.Infrastructure.Services;
using Microsoft.Data.SqlClient;

namespace SATAxis.Infrastructure.Operations;

internal static class AccessOperationExecutionPolicy
{
    internal static bool DeferConnectionRetryToWorker(Exception error) => error switch
    {
        LdapException ldap => ldap.ErrorCode is 52 or 81 or 85 or 91,
        SocketException socket => IsTransient(socket),
        SqlException sql => sql.Errors.Cast<SqlError>().Any(value => value.Number is -2 or 20 or 53 or 64 or 233 or 10053 or 10054 or 10060 or 10061),
        TimeoutException => true,
        _ => error.InnerException is not null && DeferConnectionRetryToWorker(error.InnerException)
    };

    internal static bool IsTransient(Exception error) => error switch
    {
        LdapException ldap => ldap.ErrorCode is 51 or 52 or 81 or 85 or 91,
        DirectoryOperationException ldap => ldap.Response?.ResultCode is ResultCode.Busy or ResultCode.Unavailable or ResultCode.TimeLimitExceeded,
        SocketException socket => socket.SocketErrorCode is SocketError.ConnectionAborted or SocketError.ConnectionReset
            or SocketError.TimedOut or SocketError.NetworkDown or SocketError.NetworkUnreachable or SocketError.ConnectionRefused,
        _ => new ExecutionFailureClassifier().Classify(error).Retryable
    };

    internal static bool HasNativeIdempotency(string type, string operation, string? command, string? mechanismKind = null)
    {
        if (type == TechnicalConnectionTypes.ActiveDirectoryLdap) return operation != "Rollback";
        if (type != TechnicalConnectionTypes.SqlServer || !string.IsNullOrWhiteSpace(command)
            || mechanismKind is "SqlCustomCommand" or "PlatformPermission") return false;
        return operation != "Rollback" || mechanismKind is "SqlDatabaseRole" or "SqlObjectGrant";
    }
}
