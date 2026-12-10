namespace SATAxis.Application.Auth;

public sealed record LoginRequest(
    string Email,
    string Password
);
