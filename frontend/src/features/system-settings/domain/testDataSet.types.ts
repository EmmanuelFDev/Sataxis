export interface TestDataSetDefinition {
  identifier: string;
  name: string;
  description: string;
  isDefault: boolean;
  scenarioRevision: number;
  expectedCounts: {
    people: number;
    technicalPlatforms: number;
    businessApplications: number;
    campaigns: number;
  };
}
