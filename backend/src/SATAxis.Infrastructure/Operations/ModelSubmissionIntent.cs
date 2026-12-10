using System.Security.Cryptography;
using System.Text;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public static class ModelSubmissionIntent
{
    public static byte[] Compute(Guid key, string method, string target, string? json)
    {
        var payload = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(json);
        return SHA256.HashData(Encoding.UTF8.GetBytes($"{key:D}\n{method}\n{target}\n{payload}"));
    }
}
