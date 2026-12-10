using SATAxis.Application.Configuration;

namespace SATAxis.Application.TestData;

public sealed record TestDataSetExpectedCounts(int People, int TechnicalPlatforms, int BusinessApplications, int Campaigns)
{
    public bool IsComplete(DemoDataStatusDto status)
        => status.IsLoaded && status.People == People && status.TechnicalPlatforms == TechnicalPlatforms
            && status.BusinessApplications == BusinessApplications && status.Campaigns == Campaigns;
}
