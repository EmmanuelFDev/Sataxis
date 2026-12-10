namespace SATAxis.Application.Configuration;

public sealed class TestDataSetConflictException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);
