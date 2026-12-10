import { z } from 'zod';
import { organizationUnitFormSchema } from './organizationUnitFormSchema';

export const organizationUnitEditorSchema = z.object({
  general: organizationUnitFormSchema,
  selectedPositionIds: z.array(z.string()),
  additionalRoleIdsByPositionId: z.record(z.string(), z.array(z.string())),
});

export type OrganizationUnitEditorFormValues = z.infer<typeof organizationUnitEditorSchema>;
