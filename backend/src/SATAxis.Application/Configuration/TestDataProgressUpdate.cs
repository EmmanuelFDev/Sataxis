namespace SATAxis.Application.Configuration;

public sealed record TestDataProgressUpdate(
    int Percent,
    long Current,
    long Total,
    string Message
);
