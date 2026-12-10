namespace SATAxis.Application.Abstractions;

public sealed record RequestWorkerControlCommandRequest(
    string CommandType,
    string Reason = "",
    string DetailsJson = "{}"
);
