import type { AnyRecord } from "../../../../utils/display";
import type { EntityId } from "../../../../shared/entityId";
import type {
  ExpectedApplicationConnectorTarget,
  PersonAccountItem,
  PersonAccountRecipientItem,
} from "../../accounts/domain/personAccountRecipientTypes";
import type { GovernedOperationSummary } from "@/shared/governed-operations/governedOperationSchema";

export interface PersonPrimaryPosition {
  id: EntityId;
  name: string;
}

export interface Person {
  id: EntityId;
  employeeNumber: string;
  firstName: string;
  lastName: string;
  visibleName: string;
  fullName: string;
  email: string;
  documentNumber: string | null;
  employmentType: string;
  employmentStatus: string;
  hireDate: string | null;
  terminationDate: string | null;
  companyId: EntityId | null;
  costCenterId: EntityId | null;
  notes: string;
  primaryPosition: PersonPrimaryPosition | null;
  createdAt: string;
  createdBy: string | null;
  updatedAt: string | null;
  updatedBy: string | null;
  deletedAt: string | null;
  deletedBy: string | null;
  isDeleted: boolean;
  deletionPending: boolean;
  deletionTaskId: EntityId | null;
  governedOperations: GovernedOperationSummary[];
  pendingOperations: GovernedOperationSummary[];
  rowVersion: string;
}

export type SapRow = {
  legajo: string;
  usuario: string;
  nombre: string;
  apellido: string;
  email: string;
  estadoLaboral: string;
  empresa: string;
  unidadOrganizativa: string;
  codigoUnidadOrganizativa?: string;
  tipoUnidadOrganizativa?: string;
  unidadOrganizativaPadre?: string;
  posicion: string;
  fechaIngreso?: string;
  fechaEgreso?: string;
  tipoUsuario?: string;
  documento?: string;
};

export type IdentityField = {
  key: keyof SapRow;
  label: string;
  required: boolean;
  description: string;
};

export type GovernanceState = {
  allowAccountReuseOnReplication: boolean;
  people: AnyRecord[];
  accounts: PersonAccountItem[];
  applicationConnectorAccountRecipients: PersonAccountRecipientItem[];
  expectedApplicationConnectorAccountRecipientAccess: ExpectedApplicationConnectorTarget[];
  applications: AnyRecord[];
  applicationPlatforms: AnyRecord[];
  companies: AnyRecord[];
  costCenters: AnyRecord[];
  positions: AnyRecord[];
  organizationUnits: AnyRecord[];
  organizationUnitPositions: AnyRecord[];
  laborRoles: AnyRecord[];
  roles: AnyRecord[];
  permissions: AnyRecord[];
  technicalPlatforms: AnyRecord[];
  organizationalAssignments: AnyRecord[];
  laborRoleAssignments: AnyRecord[];
  accountTechnicalRoleAssignments: AnyRecord[];
  accountTechnicalPermissionAssignments: AnyRecord[];
  effectivePermissions: AnyRecord[];
  transversalAssignments: AnyRecord[];
  totals: AnyRecord;
};

export type AssignmentMode = "immediate" | "queue" | "record";

export type AccountDraft = {
  clientId: string;
  username: string;
  domain: string;
  source: string;
  isPrivileged: boolean;
  notes: string;
};

export type AccountConnectorDecision = {
  action: "Create" | "UseFirst" | "UseExisting" | "Omit";
  accountId: string;
};

export type OrganizationalAssignmentDraft = {
  clientId: string;
  organizationUnitId: string;
  positionId: string;
  isPrimary: boolean;
};

export type LaborRoleAssignmentDraft = {
  clientId: string;
  laborRoleId: string;
};

export type IdentityConfirmAction = {
  title: string;
  message: string;
  confirmLabel: string;
  onConfirm: () => Promise<void>;
};
