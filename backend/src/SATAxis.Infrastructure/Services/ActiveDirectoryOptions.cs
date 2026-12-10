using System.Diagnostics;
using System.DirectoryServices.Protocols;
using System.Net;
using System.Security.Principal;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Configuration;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public sealed class ActiveDirectoryOptions
{
    public bool Enabled { get; set; }
    public Guid? TechnicalConnectionId { get; set; }
    public string ConnectionCode { get; set; } = string.Empty;
    public string ConnectionName { get; set; } = string.Empty;
    public string AuthenticationType { get; set; } = "Negotiate";
    public bool ResolveGroups { get; set; } = true;
    public string Provider { get; set; } = "ActiveDirectory";
    public string Server { get; set; } = string.Empty;
    public int Port { get; set; } = 389;
    public bool UseSsl { get; set; }
    public bool TrustAllCertificates { get; set; }
    public string Domain { get; set; } = string.Empty;
    public string SearchBaseDn { get; set; } = string.Empty;
    public string BindUser { get; set; } = string.Empty;
    public string BindPassword { get; set; } = string.Empty;
    public bool BindCredentialConfigured { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public bool AutoProvisionUsers { get; set; } = false;
}
