using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public static class AgileExpirationPolicies
{
    public const string Automatic = "Automatic";
    public const string ReviewBeforeExpiration = "ReviewBeforeExpiration";
    public const string AutomaticWithAcknowledgement = "AutomaticWithAcknowledgement";

    public static readonly string[] All =
    {
        Automatic,
        ReviewBeforeExpiration,
        AutomaticWithAcknowledgement
    };
}
