namespace SATAxis.Application.Certification;

public sealed record CertificationHierarchyPdfRow(int Depth, string Path, CertificationHierarchyNodeView Node);
