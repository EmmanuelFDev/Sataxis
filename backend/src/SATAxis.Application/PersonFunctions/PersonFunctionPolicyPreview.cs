namespace SATAxis.Application.PersonFunctions;

public sealed record PersonFunctionPolicyPreview(int TotalConflicts, IReadOnlyList<string> Messages);
