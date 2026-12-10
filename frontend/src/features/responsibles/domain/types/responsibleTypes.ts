import type { EntityId } from '@/shared/entityId';

export type ResponsibleScope = "Plataforma Técnica" | "Aplicación" | "Posición laboral";

export type ResponsibleOwnerField =
  | "functionalOwnerPersonId"
  | "technicalOwnerPersonId"
  | "securityOwnerPersonId"
  | "responsiblePersonId";

export type ResponsibleFilter = "all" | "assigned" | "missing";

export interface ResponsibleRow {
  id: string;
  scope: ResponsibleScope;
  objectId: EntityId;
  objectName: string;
  objectCode: string;
  technicalPlatformName: string;
  ownerField: ResponsibleOwnerField;
  responsibility: string;
  personId?: EntityId | null;
  personName: string;
  personEmail: string;
  criticality: string;
  status: string;
  hasOwner: boolean;
  rowVersion: string;
}

export interface ResponsiblePerson {
  id?: EntityId;
  personId?: EntityId | null;
  firstName?: string | null;
  lastName?: string | null;
  email?: string | null;
  employeeNumber?: string | null;
}
