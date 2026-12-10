import type { GovernedModelTaskResult } from '@/shared/governed-operations/governedModelChangeFeedback';

export interface PersonAccountCreationResponse {
  personId: string;
  task: GovernedModelTaskResult | null;
}
