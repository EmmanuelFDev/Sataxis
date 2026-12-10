import { z } from 'zod';
import { governedOperationSummarySchema, hasActiveGovernedOperationWork, type GovernedOperationSummary } from '@/shared/governed-operations/governedOperationSchema';
import { technicalAccessCatalogItemWireSchema, mapTechnicalAccessItemFromWire, type TechnicalAccessItem } from './technicalAccessTypes';

export const technicalAccessTablePageSchema = z.object({
  items: z.array(z.object({
    access: technicalAccessCatalogItemWireSchema,
    governedOperations: z.array(governedOperationSummarySchema),
    pendingOperations: z.array(governedOperationSummarySchema).optional(),
    modelChangeTaskId: z.string().uuid().nullish().transform(value => value ?? null),
  })),
  total: z.number(), page: z.number(), pageSize: z.number(),
});
export type TechnicalAccessTableItem = TechnicalAccessItem & {
  governedOperations: GovernedOperationSummary[];
  pendingOperations?: GovernedOperationSummary[];
  modelChangeTaskId: string | null;
  organizationSource?: string;
};
export function mapTechnicalAccessTablePage(wire: z.infer<typeof technicalAccessTablePageSchema>) {
  return { ...wire, items: wire.items.map(item => ({
    ...mapTechnicalAccessItemFromWire(item.access),
    governedOperations: item.governedOperations,
    pendingOperations: item.pendingOperations,
    modelChangeTaskId: item.modelChangeTaskId,
  })) };
}
export function technicalAccessWorkBlocked(item: Pick<TechnicalAccessTableItem, 'governedOperations' | 'modelChangeTaskId'>): boolean {
  return Boolean(item.modelChangeTaskId || item.governedOperations.some(hasActiveGovernedOperationWork));
}

export const organizationTechnicalAccessTablePageSchema = technicalAccessTablePageSchema.extend({
  items: z.array(z.object({ definition: technicalAccessTablePageSchema.shape.items.element, source: z.string() })),
});
export function mapOrganizationTechnicalAccessTablePage(wire: z.infer<typeof organizationTechnicalAccessTablePageSchema>) {
  return { ...wire, items: wire.items.map(item => ({
    ...mapTechnicalAccessItemFromWire(item.definition.access),
    governedOperations: item.definition.governedOperations,
    pendingOperations: item.definition.pendingOperations,
    modelChangeTaskId: item.definition.modelChangeTaskId,
    organizationSource: item.source,
  })) };
}
