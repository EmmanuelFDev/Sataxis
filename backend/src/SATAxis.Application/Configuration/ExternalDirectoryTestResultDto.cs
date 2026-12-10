using SATAxis.Application.Abstractions;

namespace SATAxis.Application.Configuration;

public sealed record ExternalDirectoryTestResultDto(
    bool Succeeded,
    string Message,
    int LatencyMilliseconds,
    string Server,
    int Port,
    string Domain,
    string Username,
    string DisplayName,
    string Email,
    IReadOnlyList<string> Groups
);
