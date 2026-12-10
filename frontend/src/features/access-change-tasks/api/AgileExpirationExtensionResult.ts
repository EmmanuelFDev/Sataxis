import type { AccessChangeTaskDto } from './accessChangeTasks.dto';

export interface AgileExpirationExtensionResult {
  saved: boolean;
  type: string;
  id: string;
  reconciliationTaskId: string;
  task: AccessChangeTaskDto;
}
