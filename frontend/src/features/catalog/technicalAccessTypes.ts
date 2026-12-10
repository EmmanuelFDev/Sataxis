import { z } from 'zod';
import type { EntityId } from '@/shared/entityId';

export type TechnicalAccessKind = 'technicalroles' | 'technicalpermissions';

const entityIdSchema = z.string().uuid();
const emptyEntityId = '00000000-0000-0000-0000-000000000000';
const nullableEntityIdSchema = entityIdSchema
  .nullish()
  .transform((value) => (value === emptyEntityId ? null : value ?? null));

export const technicalAccessDestinationSchema = z.object({
  businessApplicationId: entityIdSchema,
  applicationName: z.string(),
  connectorId: entityIdSchema,
  connectorName: z.string(),
  technicalPlatformId: entityIdSchema,
  technicalPlatformName: z.string(),
});

export type TechnicalAccessDestination = z.infer<typeof technicalAccessDestinationSchema>;

/**
 * Contrato wire real enviado por el backend en /api/technicalaccesscatalog.
 * Conserva el sufijo PublicId correspondiente a los contratos JSON del backend.
 */
export const technicalAccessCatalogItemWireSchema = z.object({
  id: entityIdSchema,
  code: z.string(),
  name: z.string(),
  description: z.string().default(''),
  status: z.string().default('Active'),
  criticality: z.string().default('Medium'),
  technicalPlatformPublicId: nullableEntityIdSchema,
  technicalPlatformName: z.string().nullish().transform((v) => v ?? null),
  businessApplicationPublicId: nullableEntityIdSchema,
  applicationName: z.string().nullish().transform((v) => v ?? null),
  connectorPublicId: nullableEntityIdSchema,
  connectorName: z.string().nullish().transform((v) => v ?? null),
  kind: z.enum(['TechnicalRole', 'TechnicalPermission']),
  materializationMode: z.enum(['LogicalContainer', 'PlatformEntitlement']).nullish(),
  action: z.string().nullish(),
  destinations: z.array(technicalAccessDestinationSchema).default([]),
});

export type TechnicalAccessCatalogItemWireDto = z.infer<typeof technicalAccessCatalogItemWireSchema>;

export const technicalAccessScopeOptionWireSchema = z.object({
  technicalPlatformPublicId: entityIdSchema,
  technicalPlatformName: z.string(),
  businessApplicationPublicId: entityIdSchema,
  applicationName: z.string(),
  connectorPublicId: entityIdSchema,
  connectorName: z.string(),
});

export type TechnicalAccessScopeOptionWireDto = z.infer<
  typeof technicalAccessScopeOptionWireSchema
>;

export type TechnicalAccessPageWireDto = {
  items: TechnicalAccessCatalogItemWireDto[];
  total: number;
  selectedTotal: number;
  page: number;
  pageSize: number;
};

export const technicalAccessPageWireSchema = z.object({
  items: z.array(technicalAccessCatalogItemWireSchema),
  total: z.number(),
  selectedTotal: z.number().default(0),
  page: z.number(),
  pageSize: z.number(),
});

/**
 * Modelo canónico normalizado para uso interno en el frontend.
 */
export type TechnicalAccessItem = {
  id: EntityId;
  code: string;
  name: string;
  description: string;
  status: string;
  criticality: string;
  technicalPlatformId?: EntityId | null;
  technicalPlatformName?: string | null;
  businessApplicationId?: EntityId | null;
  applicationName?: string | null;
  connectorId?: EntityId | null;
  connectorName?: string | null;
  kind: 'Role' | 'Permission';
  materializationMode?: 'LogicalContainer' | 'PlatformEntitlement' | null;
  action?: string | null;
  destinations?: TechnicalAccessDestination[];
};

export type TechnicalAccessPage = {
  items: TechnicalAccessItem[];
  total: number;
  selectedTotal: number;
  page: number;
  pageSize: number;
};

export type TechnicalAccessScopeOption = {
  technicalPlatformId: EntityId;
  technicalPlatformName: string;
  businessApplicationId: EntityId;
  applicationName: string;
  connectorId: EntityId;
  connectorName: string;
};

export function mapTechnicalAccessItemFromWire(wire: TechnicalAccessCatalogItemWireDto): TechnicalAccessItem {
  return {
    id: wire.id,
    code: wire.code,
    name: wire.name,
    description: wire.description,
    status: wire.status,
    criticality: wire.criticality,
    technicalPlatformId: wire.technicalPlatformPublicId,
    technicalPlatformName: wire.technicalPlatformName,
    businessApplicationId: wire.businessApplicationPublicId,
    applicationName: wire.applicationName,
    connectorId: wire.connectorPublicId,
    connectorName: wire.connectorName,
    kind: wire.kind === 'TechnicalRole' ? 'Role' : 'Permission',
    materializationMode: wire.materializationMode,
    action: wire.action,
    destinations: wire.destinations,
  };
}

export function mapTechnicalAccessScopeOptionFromWire(wire: TechnicalAccessScopeOptionWireDto): TechnicalAccessScopeOption {
  return {
    technicalPlatformId: wire.technicalPlatformPublicId,
    technicalPlatformName: wire.technicalPlatformName,
    businessApplicationId: wire.businessApplicationPublicId,
    applicationName: wire.applicationName,
    connectorId: wire.connectorPublicId,
    connectorName: wire.connectorName,
  };
}
