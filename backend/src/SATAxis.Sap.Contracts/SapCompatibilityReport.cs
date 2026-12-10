using System;
using System.Linq;
using System.Runtime.Serialization;

namespace SATAxis.Sap.Contracts;

[DataContract]
public sealed class SapCompatibilityReport
{
    [DataMember] public string BackendRelease { get; set; } = "";
    [DataMember] public string KernelRelease { get; set; } = "";
    [DataMember] public int PartnerCodePage { get; set; }
    [DataMember(IsRequired = true)] public bool WriteOperationsVerified { get; set; }
    [DataMember(IsRequired = true)] public bool CompleteInventoryVerified { get; set; }
    [DataMember(IsRequired = true)] public SapCompatibilityCheck[] Checks { get; set; } = new SapCompatibilityCheck[0];

    public static bool IsValid(SapCompatibilityReport report)
    {
        if (report == null || report.WriteOperationsVerified || report.CompleteInventoryVerified || report.Checks == null
            || !SafeText(report.BackendRelease, 32) || !SafeText(report.KernelRelease, 32) || report.PartnerCodePage <= 0)
            return false;
        var ids = SapRfcCompatibilityContract.Functions.Select(x => "RFC:" + x)
            .Concat(SapRfcCompatibilityContract.Tables.Select(x => "TABLE:" + x)).ToArray();
        return report.Checks.Length == ids.Length
            && report.Checks.All(x => x != null && ids.Contains(x.Id) && SafeText(x.Message, 300)
                && SafeText(x.ErrorCode, 80) && SafeText(x.TechnicalErrorType, 160)
                && (x.Passed ? x.ErrorCode == "" : x.ErrorCode != ""))
            && report.Checks.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() == ids.Length;
    }

    private static bool SafeText(string text, int maximum) => text != null && text.Length <= maximum && !text.Any(char.IsControl);
}
