import { z } from 'zod';
import { api } from '@/services/api';
import { governedEntityStateSchema } from '@/shared/governed-operations/governedEntityState';

export type BusinessApplicationGovernedScope = 'connectors' | 'accessmodel';

const businessApplicationGovernedDetailStateSchema = z.object({
  businessApplicationId: z.string().uuid(),
  connectorLinks: z.array(governedEntityStateSchema).default([]),
  technicalRoles: z.array(governedEntityStateSchema).default([]),
  technicalPermissions: z.array(governedEntityStateSchema).default([]),
});

export type BusinessApplicationGovernedDetailState = z.infer<
  typeof businessApplicationGovernedDetailStateSchema
>;

export async function loadBusinessApplicationGovernedStates() {
  const response = await api.raw<unknown>('/api/applications/governedstates');
  return z.array(governedEntityStateSchema).parse(response);
}

export async function loadBusinessApplicationGovernedDetailState(
  applicationId: string,
  scope: BusinessApplicationGovernedScope, signal?: AbortSignal
) {
  const response = await api.raw<unknown>(
    `/api/applications/${applicationId}/governedstates?scope=${scope}`, { signal: signal }
  );
  return businessApplicationGovernedDetailStateSchema.parse(response);
}
