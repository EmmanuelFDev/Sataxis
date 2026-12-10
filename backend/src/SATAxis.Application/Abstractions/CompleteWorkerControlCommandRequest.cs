namespace SATAxis.Application.Abstractions;

public sealed record CompleteWorkerControlCommandRequest(
    bool Success,
    string ResultMessage = "",
    string ErrorMessage = ""
);
