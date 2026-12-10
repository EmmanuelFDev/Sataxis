using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace SATAxis.Application.Certification;

public static class CertificationHierarchyPersonStates
{
    public const string Ok = "ok";
    public const string Deviation = "deviation";
    public const string CoverageIncomplete = "incomplete";
    public const string NoApplicableAccess = "noApplicable";
}
