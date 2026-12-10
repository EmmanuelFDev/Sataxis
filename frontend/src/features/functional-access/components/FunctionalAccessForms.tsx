import { OperationExecutionFields } from "@/features/connectors/components/OperationExecutionFields";
import {
  changedOperationCommand,
  hasNativeIdempotency,
} from "@/features/connectors/operationExecutionPolicy";
import { Input } from "@/components/ui/input";
import { TechnicalAccessDefinitionFields } from "./TechnicalAccessDefinitionFields";
import { TechnicalAccessTargetFields } from "./TechnicalAccessTargetFields";
import { useConnectorCapabilities } from "@/features/connectors/hooks/useConnectorCapabilities";
import { withInheritedAccessOperation } from "../technicalAccessOperationDefaults";
import { FormLayout, FormItem, FormGrid, FormHeader } from "@/shared/ui/FormLayout";
import type { Dispatch, FormEvent, SetStateAction } from "react";
import CustomSelect from "@/components/ui/selects/CustomSelect/CustomSelect";
import { Textarea } from "@/components/ui/textarea";
import { Tabs, Tab } from "@/shared/ui/Tabs/Tabs";
import {
  OperationalAlerts,
  type OperationalAlertItem,
} from "@/shared/ui/OperationalAlerts";
import type { GovernedOperationSummary } from "@/shared/governed-operations/governedOperationSchema";
import { TechnicalRoleListSelector } from "../../catalog/TechnicalRoleListSelector";
import { TechnicalPermissionListSelector } from "../../catalog/TechnicalPermissionListSelector";
import { FunctionalAccessDestination } from "./FunctionalAccessDestination";
import { TechnicalAccessSqlHelp } from "./TechnicalAccessSqlHelp";
import { ItemListOrEmpty } from "@/shared/ui/ItemListOrEmpty";
import { SelectorItemRow } from "@/shared/ui/ItemListSelector/SelectorItemRow";
import { StatusIndicatorPill } from "@/components/PriorityPill";
import { type EnterpriseLookupItem } from "../../catalog/EnterpriseLookupPicker";
import { TechnicalRelationsTab } from '@/features/technical-relations';
import { entityNavigationTarget } from '@/shared/navigation/entityListNavigation';
import type { TechnicalAccessItem } from "../../catalog/technicalAccessTypes";
import type { FunctionalAccessDraftSession } from '../functionalAccessDraftSession';
import {
  emptyRoleOperations,
  translateFunctionalAccess,
} from "../functionalAccessModel";
import type {
  Mode,
  TechnicalPermissionDraft,
  TechnicalRoleDraft,
  TechnicalRoleResolutionPreview,
} from "../functionalAccessTypes";
import {
  defaultTechnicalAccessResourceType,
} from "../../../shared/constants/technicalAccessResourceTypes";

function translate(value?: string | null) {
  if (!value) return "";
  return (
    (
      {
        Active: "Activo",
        Inactive: "Inactivo",
        Automatic: "Automática",
        Unavailable: "No disponible",
        Mechanism: "Mecanismo de acceso",
      } as Record<string, string>
    )[value] ?? value
  );
}

function operationLabel(value: string) {
  return (
    (
      {
        Query: "Consulta",
        Grant: "Asignación",
        Revoke: "Revocación",
        Verify: "Verificación",
        Rollback: "Reversión",
      } as Record<string, string>
    )[value] ?? value
  );
}

function targetScopeLabel(value?: string | null) {
  return (
    (
      {
        RoleOnly: "Sólo el Rol Técnico",
        ContentsOnly: "Sólo su contenido",
        RoleAndContents: "El Rol Técnico y su contenido",
      } as Record<string, string>
    )[value ?? ""] ?? "Según el Rol Técnico"
  );
}

interface SharedFormProps {
  draftSession?: FunctionalAccessDraftSession;
  persistedStatus?: string;
  isEditing?: boolean;
  canEditProfile?: boolean;
  canChangeComposition?: boolean;
  canConfigureOperations?: boolean;
  canChangeStatus?: boolean;
  errors?: Record<string, string>;
  mode: Mode;
  selectedItem?: TechnicalAccessItem;
  application: EnterpriseLookupItem[];
  connector: EnterpriseLookupItem[];
  updateApplication: (items: EnterpriseLookupItem[]) => void;
  updateConnector: (items: EnterpriseLookupItem[]) => void | Promise<void>;
  saving: boolean;
  save: (event: FormEvent) => void;
  governedOperations?: readonly GovernedOperationSummary[];
  pendingOperations?: readonly GovernedOperationSummary[];
  operationalAlertItems?: readonly OperationalAlertItem[];
  beforeTaskNavigate?: () => boolean | Promise<boolean>;
}

export interface FunctionalRoleFormProps extends SharedFormProps {
  technicalRoleDraft: TechnicalRoleDraft;
  setTechnicalRoleDraft: Dispatch<SetStateAction<TechnicalRoleDraft>>;
  technicalRolePermissions: TechnicalAccessItem[];
  setTechnicalRolePermissions: Dispatch<SetStateAction<TechnicalAccessItem[]>>;
  includedTechnicalRoles: TechnicalAccessItem[];
  updateIncludedTechnicalRoles: (items: TechnicalAccessItem[]) => void;
  selectedId?: TechnicalAccessItem["id"] | null;
  technicalRolePreview: TechnicalRoleResolutionPreview | null;
  previewRole: (
    operation: TechnicalRoleResolutionPreview["operationType"],
  ) => void | Promise<void>;
}

type FunctionalRoleFormTab =
  | "general"
  | "destino"
  | "roles"
  | "permisos"
  | "operaciones"
  | "preview"
  | "included-in"
  | "labor-roles"
  | "agile-configurations"
  | "identities-accounts";

export function FunctionalRoleForm({
  draftSession,
  persistedStatus,
  application,
  connector,
  updateApplication,
  updateConnector,
  saving,
  isEditing = false,
  canEditProfile = true, canChangeComposition = true, canConfigureOperations = true, canChangeStatus = true,
  errors,
  technicalRoleDraft,
  setTechnicalRoleDraft,
  technicalRolePermissions,
  setTechnicalRolePermissions,
  includedTechnicalRoles,
  updateIncludedTechnicalRoles,
  selectedId,
  previewRole,
  governedOperations = [],
  pendingOperations,
  operationalAlertItems = [],
  beforeTaskNavigate,
}: FunctionalRoleFormProps) {
  const capabilities = useConnectorCapabilities(technicalRoleDraft.connectorId);
  const connectorType = capabilities.data?.connectorType;
  const isSql = connectorType === "SqlServer" || connectorType === "GenericOdbc";
  const isActiveDirectory = connectorType === "ActiveDirectoryLdap";
  const isPhysicalRole =
    technicalRoleDraft.materializationMode === "PlatformEntitlement";
  const perOperationScope = technicalRoleDraft.operations.some(operation => operation.targetScope != null);

  return (
    <Tabs<FunctionalRoleFormTab>
      ariaLabel="Definición técnica"
      className="h-full flex-1"
      contentClassName="h-full flex-1 min-h-0 flex flex-col"
      onValueChange={(tab) => {
        if (tab === "preview") void previewRole("Query");
      }}
      validationErrors={errors}
      errorFieldsByTab={{
        general: ["name", "code", "criticality", "status", "description", "materializationMode"],
        destino: [
          "businessApplicationId",
          "connectorId",
          "action",
          "externalReference",

        ],
      }}
    >
      <Tab name="general" label="Datos generales">
        <FormLayout>
          <fieldset
            disabled={!isEditing || !canEditProfile || saving}
            className="border-0 p-0 m-0 min-w-0"
          >
            <FormLayout className="pt-0">
            <FormGrid cols={2}>
              <FormItem label="Nombre" htmlFor="technical-role-name" required error={errors?.name}>
                <Input
                  id="technical-role-name"
                  value={technicalRoleDraft.name}
                  onChange={(event) =>
                    setTechnicalRoleDraft((value) => ({
                      ...value,
                      name: event.target.value,
                    }))
                  }
                  aria-label="Nombre"
                  aria-invalid={Boolean(errors?.name)}
                />
              </FormItem>
              <FormItem label="Código" htmlFor="technical-role-code" required error={errors?.code}>
                <Input
                  id="technical-role-code"
                  value={technicalRoleDraft.code}
                  onChange={(event) =>
                    setTechnicalRoleDraft((value) => ({
                      ...value,
                      code: event.target.value,
                    }))
                  }
                  aria-label="Código"
                  aria-invalid={Boolean(errors?.code)}
                />
              </FormItem>
            </FormGrid>
            <FormGrid cols={2}>
              <FormItem label="Criticidad">
                <CustomSelect
                  value={technicalRoleDraft.criticality}
                  onChange={(event) =>
                    setTechnicalRoleDraft((value) => ({
                      ...value,
                      criticality: event.target.value,
                    }))
                  }
                  name="Criticidad"
                  aria-label="Criticidad"
                  disabled={!isEditing || !canEditProfile}
                  options={[
                    { value: "Low", label: "Baja" },
                    { value: "Medium", label: "Media" },
                    { value: "High", label: "Alta" },
                    { value: "Critical", label: "Crítica" },
                  ]}
                />
              </FormItem>
              <FormItem label="Estado" error={errors?.status}>
                <CustomSelect
                  value={technicalRoleDraft.status}
                  onChange={(event) =>
                    setTechnicalRoleDraft((value) => ({
                      ...value,
                      status: event.target.value,
                    }))
                  }
                  name="Estado"
                  aria-label="Estado"
                  aria-invalid={Boolean(errors?.status)}
                  disabled={!isEditing || !canEditProfile || !canChangeStatus}
                  options={[
                    ...(persistedStatus === "Pending"
                      ? [{ value: "Pending", label: translateFunctionalAccess("Pending") }] : []),
                    { value: "Active", label: "Activo" },
                    { value: "Inactive", label: "Inactivo" },
                  ]}
                />
              </FormItem>
            </FormGrid>
            <FormItem label="Descripción" htmlFor="technical-role-description">
              <Textarea
                id="technical-role-description"
                value={technicalRoleDraft.description}
                onChange={(event) =>
                  setTechnicalRoleDraft((value) => ({
                    ...value,
                    description: event.target.value,
                  }))
                }
                rows={3}
                aria-label="Descripción"
              />
            </FormItem>
            <FormItem
              label="Representación en la plataforma"
              hint={draftSession ? "Los accesos propios de una Aplicación representan destinos físicos. Los contenedores se administran desde el catálogo de Roles Técnicos."
                : undefined}
            >
              <CustomSelect
                value={technicalRoleDraft.materializationMode}
                onChange={(event) => {
                  const materializationMode = event.target
                    .value as TechnicalRoleDraft["materializationMode"];
                  setTechnicalRoleDraft((value) => ({
                    ...value,
                    materializationMode,
                    action: materializationMode === "PlatformEntitlement" && !value.action && value.allowedActions.length === 1
                      ? value.allowedActions[0] : value.action,
                    operations:
                      materializationMode === "PlatformEntitlement" && value.operations.length === 0
                        ? emptyRoleOperations() : value.operations,
                  }));
                }}
                name="Representación en la plataforma"
                aria-label="Representación en la plataforma"
                disabled={!isEditing || !canEditProfile || Boolean(draftSession)}
                options={[
                  {
                    value: "LogicalContainer",
                    label: "Sólo contenedor lógico",
                  },
                  {
                    value: "PlatformEntitlement",
                    label: "Acceso físico de la plataforma",
                  },
                ]}
              />
            </FormItem>
            </FormLayout>
          </fieldset>
          <OperationalAlerts
            items={operationalAlertItems}
            governedOperations={governedOperations}
            pendingOperations={pendingOperations}
            beforeNavigate={beforeTaskNavigate}
          />
        </FormLayout>
      </Tab>
      <Tab name="destino" label="Destino del acceso" hidden={!isPhysicalRole}>
        <fieldset
          disabled={!isEditing || !canEditProfile || saving}
          className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
        >
          <section className="flex flex-col gap-3">
            <FunctionalAccessDestination
              draftSession={draftSession}
              application={application}
              connector={connector}
              updateApplication={updateApplication}
              updateConnector={updateConnector}
              disabled={!isEditing || !canEditProfile || saving}
              errors={errors}
            />
          </section>
          {isPhysicalRole && technicalRoleDraft.connectorId && connectorType && (
            <section className="flex flex-col gap-3">
              <FormGrid cols={2}>
                <TechnicalAccessDefinitionFields connectorId={technicalRoleDraft.connectorId} value={technicalRoleDraft}
                  allowedActions={technicalRoleDraft.allowedActions ?? []} disabled={!isEditing || !canEditProfile || saving} error={errors?.action}
                  onChange={definition => setTechnicalRoleDraft(value => ({
                    ...value, ...definition, accessRight: definition.accessRight ?? '',
                    technicalAccessResourceId: definition.action === value.action ? value.technicalAccessResourceId : null,
                    resource: {
                      ...value.resource, resourceType: defaultTechnicalAccessResourceType(definition.action),
                      externalReferenceType: isSql ? definition.action : isActiveDirectory ? "SamAccountName" : definition.action,
                      externalScope: definition.action === "SqlCustomCommand" ? value.resource.externalScope : "",
                      code: definition.action === value.action ? value.resource.code : "",
                      id: definition.action === value.action ? value.resource.id : null,
                      shared: definition.action === value.action ? value.resource.shared : true,
                      resolvedExternalReference: definition.action === value.action ? value.resource.resolvedExternalReference : "",
                      resolvedExternalReferenceType: definition.action === value.action ? value.resource.resolvedExternalReferenceType : "",
                      resolvedResourcePath: definition.action === value.action ? value.resource.resolvedResourcePath : ""
                    },
                  }))} />
              </FormGrid>
              <TechnicalAccessTargetFields key={isEditing ? 'editing-resource' : 'viewing-resource'}
                connectorType={connectorType!} action={technicalRoleDraft.action}
                resource={technicalRoleDraft.resource} error={errors?.externalReference}
                connectorId={technicalRoleDraft.connectorId}
                businessApplicationId={draftSession?.isNewApplication ? undefined : technicalRoleDraft.businessApplicationId}
                disabled={!isEditing || !canEditProfile || saving}
                onChange={resource => setTechnicalRoleDraft(value => ({
                  ...value,
                  technicalAccessResourceId: resource.id ?? null, resource,
                }))} />
            </section>
          )}
        </fieldset>
      </Tab>
      <Tab name="roles" label="Roles técnicos">
        <div className="flex flex-col gap-3 pb-2 flex-1 min-h-0 h-full">
          <TechnicalRoleListSelector
            draftItems={draftSession?.roles}
            selectedItems={includedTechnicalRoles}
            onSelectionChange={updateIncludedTechnicalRoles}
            fixedApplicationId={isPhysicalRole ? technicalRoleDraft.businessApplicationId : undefined}
            fixedConnectorId={isPhysicalRole ? technicalRoleDraft.connectorId : undefined}
            excludedId={selectedId}
            readOnly={!isEditing || !canChangeComposition}
            disabled={saving}
            listMode="dual"
            minHeight="auto"
            maxHeight="auto"
          />
        </div>
      </Tab>
      <Tab name="permisos" label="Permisos técnicos">
        <div className="flex flex-col gap-3 pb-2 flex-1 min-h-0 h-full">
          <TechnicalPermissionListSelector
            description="Permisos directos de este Rol."
            draftItems={draftSession?.permissions}
            selectedItems={technicalRolePermissions}
            onSelectionChange={setTechnicalRolePermissions}
            fixedApplicationId={isPhysicalRole ? technicalRoleDraft.businessApplicationId : undefined}
            fixedConnectorId={isPhysicalRole ? technicalRoleDraft.connectorId : undefined}
            readOnly={!isEditing || !canChangeComposition}
            disabled={saving}
            listMode="dual"
            minHeight="auto"
            maxHeight="auto"
          />
        </div>
      </Tab>
      <Tab
        name="operaciones"
        label="Operaciones"
        hidden={!isPhysicalRole}
      >
        <fieldset
          disabled={!isEditing || !canConfigureOperations || saving}
          className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
        >
          {isPhysicalRole && (
            <section className="flex flex-col gap-3">
              <FormGrid cols={2}>
                <FormItem label="Alcance de las operaciones" hint="Define si se opera sobre el acceso físico del Rol, sobre sus Roles y Permisos relacionados en SATAxis, o sobre ambos. Cada operación puede tener un alcance propio.">
                  <CustomSelect
                    name="Alcance de las operaciones"
                    aria-label="Alcance de las operaciones"
                    value={perOperationScope ? "PerOperation" : technicalRoleDraft.defaultTargetScope}
                    disabled={!isEditing || !canConfigureOperations || saving}
                    onChange={(event) => {
                      const scope = event.target.value;
                      setTechnicalRoleDraft(value => ({
                        ...value,
                        defaultTargetScope: scope === "PerOperation" ? value.defaultTargetScope : scope as TechnicalRoleDraft["defaultTargetScope"],
                        operations: value.operations.map(operation => ({
                          ...operation,
                          targetScope: scope === "PerOperation" ? operation.targetScope ?? value.defaultTargetScope : null,
                        })),
                      }));
                    }}
                    options={[
                      { value: "RoleOnly", label: "Sólo el Rol Técnico" },
                      { value: "ContentsOnly", label: "Sólo su contenido" },
                      { value: "RoleAndContents", label: "El Rol Técnico y su contenido" },
                      { value: "PerOperation", label: "Definir por cada operación" },
                    ]}
                  />
                </FormItem>
              </FormGrid>
              <FormHeader
                title="Operaciones del Rol Técnico"
                subtitle="Cada operación puede heredar del Conector, reemplazar su configuración o quedar deshabilitada."
                titleSize="base"
                titleClassName="font-semibold"
              />
              <div className="flex flex-col gap-4">
                {technicalRoleDraft.operations.map((storedOperation, index) => {
                  const operation = withInheritedAccessOperation(storedOperation, capabilities.data, technicalRoleDraft.accessMechanismId);
                  const inherited =
                    operation.configurationSource === "Inherited";
                  const overridden =
                    operation.configurationSource === "Override";
                  const disabled = operation.configurationSource === "Disabled";
                  const supportsCommands =
                    operation.supportsCommandTemplate !== false &&
                    !isActiveDirectory;
                  const timeout = inherited
                    ? (operation.effectiveTimeoutSeconds ?? "")
                    : (operation.timeoutSeconds ?? "");
                  const retries = inherited
                    ? (operation.effectiveMaxRetries ?? "")
                    : (operation.maxRetries ?? "");
                  const idempotency = inherited
                    ? (operation.effectiveIdempotencyMode ?? "None")
                    : (operation.idempotencyMode ?? "None");
                  const command = inherited
                    ? (operation.effectiveCommandTemplate ?? "")
                    : (operation.commandTemplate ?? "");
                  return (
                    <article
                      key={operation.operationType}
                      className="border border-soft rounded-lg p-4 flex flex-col gap-4 min-w-0 w-full text-left"
                    >
                      <div className="flex flex-col items-start gap-1 text-sm [&_h4]:font-semibold [&_small]:text-secondary-color">
                        <h4>{operationLabel(operation.operationType)}</h4>
                        <small>
                          {inherited
                            ? `Origen: ${operation.effectiveSource === "Mechanism" ? "configuración común del mecanismo" : operation.effectiveSource === "Connector" ? "Conector" : "tipo de Conector"}`
                            : "Origen: Rol Técnico"}
                          {" · "}Ejecutor: {operation.executorKind ?? "Según Conector"}
                        </small>
                        <small>
                          Modo efectivo:{" "}
                          {translate(
                            disabled
                              ? "Unavailable"
                              : ((inherited ? operation.effectiveExecutionMode : operation.executionMode) ??
                                "Unavailable"),
                          )}
                          {" · "}Objetivos:{" "}
                          {targetScopeLabel(
                            disabled
                              ? null
                              : (operation.targetScope ??
                                technicalRoleDraft.defaultTargetScope),
                          )}
                        </small>
                      </div>
                      <FormGrid cols={2}>
                        <FormItem label="Configuración">
                          <CustomSelect
                            value={operation.configurationSource}
                            onChange={(event) => {
                              const configurationSource = event.target
                                .value as typeof operation.configurationSource;
                              setTechnicalRoleDraft((value) => ({
                                ...value,
                                operations: value.operations.map(
                                  (row, rowIndex) => {
                                    if (rowIndex !== index) return row;
                                    if (configurationSource === "Inherited") {
                                      return {
                                        ...row,
                                        configurationSource,
                                        executionMode: null,
                                        commandTemplate: null,
                                        timeoutSeconds: null,
                                        maxRetries: null,
                                        idempotencyMode: null,
                                      };
                                    }
                                    if (configurationSource === "Disabled") {
                                      return {
                                        ...row,
                                        targetScope: null,
                                        configurationSource,
                                        executionMode: null,
                                        commandTemplate: null,
                                        timeoutSeconds: null,
                                        maxRetries: null,
                                        idempotencyMode: null,
                                      };
                                    }
                                    return {
                                      ...row,
                                      configurationSource,
                                      executionMode: "Automatic",
                                      idempotencyMode:
                                        row.idempotencyMode ?? "None",
                                      maxRetries: row.maxRetries ?? 0,
                                      timeoutSeconds:
                                        row.timeoutSeconds ??
                                        operation.effectiveTimeoutSeconds ??
                                        60,
                                    };
                                  },
                                ),
                              }));
                            }}
                            name="Configuración"
                            aria-label="Configuración"
                            disabled={!isEditing || !canConfigureOperations}
                            options={[
                              {
                                value: "Inherited",
                                label: "Heredar del Conector",
                              },
                              {
                                value: "Override",
                                label: "Personalizar",
                              },
                              { value: "Disabled", label: "No disponible" },
                            ]}
                          />
                        </FormItem>
                        <FormItem label="Modo efectivo">
                          <Input
                            value={translate(
                              overridden
                                ? "Automatic"
                                : (operation.effectiveExecutionMode ??
                                  "Unavailable"),
                            )}
                            readOnly
                            aria-label="Modo efectivo"
                          />
                        </FormItem>
                        {perOperationScope && <FormItem label="Alcance de objetivos">
                          <CustomSelect
                            value={operation.targetScope ?? technicalRoleDraft.defaultTargetScope}
                            onChange={(event) =>
                              setTechnicalRoleDraft((value) => ({
                                ...value,
                                operations: value.operations.map(
                                  (row, rowIndex) =>
                                    rowIndex === index
                                      ? {
                                        ...row,
                                        targetScope: (event.target.value ||
                                          null) as typeof row.targetScope,
                                      }
                                      : row,
                                ),
                              }))
                            }
                            name="Alcance de objetivos"
                            aria-label="Alcance de objetivos"
                            disabled={!isEditing || !canConfigureOperations || disabled}
                            options={[
                              ...(isPhysicalRole
                                ? [
                                  {
                                    value: "RoleOnly",
                                    label: "Sólo el Rol Técnico",
                                  },
                                ]
                                : []),
                              {
                                value: "ContentsOnly",
                                label: "Sólo su contenido",
                              },
                              ...(isPhysicalRole
                                ? [
                                  {
                                    value: "RoleAndContents",
                                    label: "El Rol Técnico y su contenido",
                                  },
                                ]
                                : []),
                            ]}
                          />
                        </FormItem>}
                        <OperationExecutionFields
                          value={{
                            timeoutSeconds:
                              timeout === "" ? null : Number(timeout),
                            maxRetries: retries === "" ? null : Number(retries),
                            idempotencyMode: idempotency,
                          }}
                          inherited={inherited}
                          unavailable={
                            disabled ||
                            operation.executorKind === "Unavailable" ||
                            (isActiveDirectory &&
                              operation.operationType === "Rollback") ||
                            (inherited &&
                              operation.effectiveExecutionMode ===
                              "Unavailable")
                          }
                          nativeIdempotency={
                            isActiveDirectory &&
                            hasNativeIdempotency(
                              isActiveDirectory
                                ? "ActiveDirectoryLdap"
                                : isSql
                                  ? "SqlServer"
                                  : "",
                              operation.operationType,
                              command,
                              technicalRoleDraft.resource.externalReferenceType,
                            )
                          }
                          onChange={(change) =>
                            setTechnicalRoleDraft((value) => ({
                              ...value,
                              operations: value.operations.map(
                                (row, rowIndex) =>
                                  rowIndex === index
                                    ? { ...row, ...change }
                                    : row,
                              ),
                            }))
                          }
                        />
                        {supportsCommands ? (
                          (overridden || Boolean(command)) && (
                            <FormItem
                              label={
                                <>
                                  {inherited
                                    ? "Comando heredado"
                                    : "Comando propio"}
                                </>
                              }
                              className="sm:col-span-2 relative"
                              labelClassName={isSql ? "pr-8 min-h-6" : undefined}
                            >
                              {isSql && <TechnicalAccessSqlHelp
                                connectorId={technicalRoleDraft.connectorId}
                                mechanismId={technicalRoleDraft.accessMechanismId}
                                action={technicalRoleDraft.action} externalScope={technicalRoleDraft.resource.externalScope}
                                accessRight={technicalRoleDraft.accessRight}
                                operation={operation.operationType}
                                label={`${operationLabel(operation.operationType)}: ${inherited ? "Comando heredado" : "Comando propio"}`}
                              />}
                              <Textarea
                                className="font-mono text-sm"
                                value={command}
                                rows={4}
                                readOnly={!overridden}
                                disabled={disabled}
                                onChange={(event) =>
                                  setTechnicalRoleDraft((value) => ({
                                    ...value,
                                    operations: value.operations.map(
                                      (row, rowIndex) =>
                                        rowIndex === index
                                          ? {
                                            ...row,
                                            ...changedOperationCommand(
                                              event.target.value || null,
                                            ),
                                          }
                                          : row,
                                    ),
                                  }))
                                }
                                aria-label={
                                  inherited
                                    ? "Comando heredado"
                                    : "Comando propio"
                                }
                              />
                            </FormItem>
                          )
                        ) : (
                          <div className="sm:col-span-2 border border-soft rounded-lg p-3 text-sm text-subtitle-color">
                            <strong>Ejecutor nativo</strong>
                            <p>
                              Esta operación no admite comandos configurados por
                              el usuario.
                            </p>
                          </div>
                        )}
                      </FormGrid>
                    </article>
                  );
                })}
              </div>
            </section>
          )}
        </fieldset>
      </Tab>
      <Tab name="included-in" label="Incluido en" hidden={!selectedId}>
        {selectedId && <TechnicalRelationsTab parentId={String(selectedId)} kind="role-included-in" />}
      </Tab>
      <Tab name="labor-roles" label="Roles laborales" hidden={!selectedId}>
        {selectedId && <TechnicalRelationsTab parentId={String(selectedId)} kind="role-labor-roles" />}
      </Tab>
      <Tab name="agile-configurations" label="Configuraciones Agile" hidden={!selectedId}>
        {selectedId && <TechnicalRelationsTab parentId={String(selectedId)} kind="role-agile-configurations" />}
      </Tab>
      <Tab name="identities-accounts" label="Identidades y Cuentas" hidden={!selectedId}>
        {selectedId && <TechnicalRelationsTab parentId={String(selectedId)} kind="role-identities-accounts" />}
      </Tab>
    </Tabs>
  );
}

export interface FunctionalPermissionFormProps extends SharedFormProps {
  technicalPermissionDraft: TechnicalPermissionDraft;
  setTechnicalPermissionDraft: Dispatch<
    SetStateAction<TechnicalPermissionDraft>
  >;
  technicalPermissionRoles: TechnicalAccessItem[];
}

export function FunctionalPermissionForm({
  draftSession,
  persistedStatus,
  mode,
  application,
  connector,
  updateApplication,
  updateConnector,
  saving,
  isEditing = false,
  canEditProfile = true, canConfigureOperations = true, canChangeStatus = true,
  errors,
  technicalPermissionDraft,
  setTechnicalPermissionDraft,
  technicalPermissionRoles,
  governedOperations = [],
  pendingOperations,
  operationalAlertItems = [],
  beforeTaskNavigate,
  selectedItem,
}: FunctionalPermissionFormProps) {
  const capabilities = useConnectorCapabilities(technicalPermissionDraft.connectorId);
  const connectorType = capabilities.data?.connectorType;
  const isSql = connectorType === "SqlServer" || connectorType === "GenericOdbc";
  const isActiveDirectory = connectorType === "ActiveDirectoryLdap";
  return (
    <Tabs
      ariaLabel="Definición técnica"
      validationErrors={errors}
      errorFieldsByTab={{
        general: ["code", "name", "status"],
        destino: [
          "businessApplicationId",
          "connectorId",
          "action",
          "externalReference",

        ],
      }}
    >
      <Tab name="general" label="General">
        <FormLayout>
          <fieldset
            disabled={!isEditing || !canEditProfile || saving}
            className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
          >
          <section className="flex flex-col gap-3">
            <FormGrid cols={2}>
              <FormItem label="Código" required error={errors?.code}>
                <Input
                  value={technicalPermissionDraft.code}
                  onChange={(event) =>
                    setTechnicalPermissionDraft((value) => ({
                      ...value,
                      code: event.target.value,
                    }))
                  }
                  aria-label="Código"
                  aria-invalid={Boolean(errors?.code)}
                />
              </FormItem>
              <FormItem label="Nombre" required error={errors?.name}>
                <Input
                  value={technicalPermissionDraft.name}
                  onChange={(event) =>
                    setTechnicalPermissionDraft((value) => ({
                      ...value,
                      name: event.target.value,
                    }))
                  }
                  aria-label="Nombre"
                  aria-invalid={Boolean(errors?.name)}
                />
              </FormItem>
              <FormItem label="Estado" error={errors?.status}>
                <CustomSelect
                  value={technicalPermissionDraft.status}
                  onChange={(event) =>
                    setTechnicalPermissionDraft((value) => ({
                      ...value,
                      status: event.target.value,
                    }))
                  }
                  name="Estado"
                  aria-label="Estado"
                  aria-invalid={Boolean(errors?.status)}
                  disabled={!isEditing || !canEditProfile || !canChangeStatus}
                  options={[
                    ...(persistedStatus === "Pending"
                      ? [{ value: "Pending", label: translateFunctionalAccess("Pending") }] : []),
                    { value: "Active", label: "Activo" },
                    { value: "Inactive", label: "Inactivo" },
                  ]}
                />
              </FormItem>
              <FormItem label="Criticidad">
                <CustomSelect
                  value={technicalPermissionDraft.criticality}
                  onChange={(event) =>
                    setTechnicalPermissionDraft((value) => ({
                      ...value,
                      criticality: event.target.value,
                    }))
                  }
                  name="Criticidad"
                  aria-label="Criticidad"
                  disabled={!isEditing || !canEditProfile}
                  options={[
                    { value: "Low", label: "Baja" },
                    { value: "Medium", label: "Media" },
                    { value: "High", label: "Alta" },
                    { value: "Critical", label: "Crítica" },
                  ]}
                />
              </FormItem>
              <FormItem label="Descripción" className="sm:col-span-2">
                <Textarea
                  value={technicalPermissionDraft.description}
                  onChange={(event) =>
                    setTechnicalPermissionDraft((value) => ({
                      ...value,
                      description: event.target.value,
                    }))
                  }
                  rows={3}
                  aria-label="Descripción"
                />
              </FormItem>
            </FormGrid>
          </section>
          </fieldset>
          <OperationalAlerts
            items={operationalAlertItems}
            governedOperations={governedOperations}
            pendingOperations={pendingOperations}
            beforeNavigate={beforeTaskNavigate}
          />
        </FormLayout>
      </Tab>
      <Tab name="destino" label="Destino del acceso">
        <fieldset
          disabled={!isEditing || !canEditProfile || saving}
          className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
        >
          <section className="flex flex-col gap-3">
            <FunctionalAccessDestination
              draftSession={draftSession}
              application={application}
              connector={connector}
              updateApplication={updateApplication}
              updateConnector={updateConnector}
              disabled={!isEditing || !canEditProfile || saving}
              errors={errors}
            />
            {technicalPermissionDraft.connectorId && connectorType && (
              <FormGrid cols={2}>
                <TechnicalAccessDefinitionFields connectorId={technicalPermissionDraft.connectorId} value={technicalPermissionDraft}
                  allowedActions={technicalPermissionDraft.allowedActions} disabled={!isEditing || !canEditProfile || saving} error={errors?.action}
                  onChange={definition => setTechnicalPermissionDraft(value => ({
                    ...value, ...definition,
                    technicalAccessResourceId: definition.action === value.action ? value.technicalAccessResourceId : null,
                    resource: {
                      ...value.resource, resourceType: defaultTechnicalAccessResourceType(definition.action),
                      externalReferenceType: isSql ? definition.action : isActiveDirectory ? "SamAccountName" : definition.action,
                      externalScope: definition.action === "SqlCustomCommand" ? value.resource.externalScope : "",
                      code: definition.action === value.action ? value.resource.code : "",
                      id: definition.action === value.action ? value.resource.id : null,
                      shared: definition.action === value.action ? value.resource.shared : true,
                      resolvedExternalReference: definition.action === value.action ? value.resource.resolvedExternalReference : "",
                      resolvedExternalReferenceType: definition.action === value.action ? value.resource.resolvedExternalReferenceType : "",
                      resolvedResourcePath: definition.action === value.action ? value.resource.resolvedResourcePath : ""
                    },
                  }))} />
              </FormGrid>
            )}
          </section>
          {technicalPermissionDraft.connectorId && connectorType && (
            <section className="flex flex-col gap-3">
              <TechnicalAccessTargetFields key={isEditing ? 'editing-resource' : 'viewing-resource'}
                connectorType={connectorType!} action={technicalPermissionDraft.action}
                resource={technicalPermissionDraft.resource} error={errors?.externalReference}
                connectorId={technicalPermissionDraft.connectorId}
                businessApplicationId={draftSession?.isNewApplication ? undefined : technicalPermissionDraft.businessApplicationId}
                disabled={!isEditing || !canEditProfile || saving}
                onChange={resource => setTechnicalPermissionDraft(value => ({
                  ...value,
                  technicalAccessResourceId: resource.id ?? null, resource,
                }))} />
            </section>
          )}
        </fieldset>
      </Tab>
      <Tab name="operaciones" label="Operaciones">
        <fieldset
          disabled={!isEditing || !canConfigureOperations || saving}
          className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
        >
          <section className="flex flex-col gap-3">
            <FormHeader
              title="Operaciones del Permiso Técnico"
              subtitle="Al heredar, se muestran los valores efectivos del Conector en sólo lectura. La aprobación y la justificación se resuelven por política efectiva."
              titleSize="base"
              titleClassName="font-semibold"
            />
            <div className="flex flex-col gap-4 border-t border-soft pt-4">
              {technicalPermissionDraft.operations.map((storedOperation, index) => {
                const operation = withInheritedAccessOperation(storedOperation, capabilities.data, technicalPermissionDraft.accessMechanismId);
                const inherits = operation.executionMode === "InheritConnector";
                const supportsCommands =
                  operation.supportsCommandTemplate !== false &&
                  !isActiveDirectory;
                const timeout = inherits
                  ? (operation.effectiveTimeoutSeconds ?? "")
                  : (operation.timeoutSeconds ?? "");
                const retries = inherits
                  ? (operation.effectiveMaxRetries ?? "")
                  : (operation.maxRetries ?? "");
                const idempotency = inherits
                  ? (operation.effectiveIdempotencyMode ?? "None")
                  : (operation.idempotencyMode ?? "None");
                const command = inherits
                  ? (operation.effectiveCommandTemplate ?? "")
                  : (operation.commandTemplate ?? "");
                const processHelp =
                  operation.executorKind === "CommandLine"
                    ? "Definición JSON cerrada: executable absoluto, arguments separados, workingDirectory y successExitCodes. Query debe devolver permissionPresent booleano; Verify, verified=true; Rollback recibe previousStatus."
                    : operation.executorKind === "PowerShell"
                      ? "El script lee SATAXIS_OPERATION_INPUT, no usa variables {{...}} y devuelve JSON con status y message. Query debe devolver permissionPresent booleano; Verify, verified=true; Rollback recibe previousStatus."
                      : "";
                return (
                  <article
                    key={operation.operationType}
                    className="flex border-b border-soft pb-4 flex-col gap-4 min-w-0 w-full text-left"
                  >
                    <div className="flex flex-col items-start gap-1 text-sm [&_h4]:font-semibold [&_small]:text-secondary-color">
                      <h4>
                        {
                          (
                            {
                              Query: "Consulta",
                              Grant: "Asignación",
                              Revoke: "Revocación",
                              Verify: "Verificación",
                              Rollback: "Reversión",
                            } as Record<string, string>
                          )[operation.operationType]
                        }
                      </h4>
                      <small>
                        {inherits
                          ? `Origen: ${operation.effectiveSource === "Mechanism" ? "configuración común del mecanismo" : operation.effectiveSource === "Connector" ? "Conector" : "tipo de Conector"}`
                          : "Origen: Permiso Técnico"}
                        {" · "}Ejecutor: {operation.executorKind ?? "Según Conector"}
                      </small>
                    </div>
                    <FormGrid cols={2}>
                      <FormItem label="Configuración">
                        <CustomSelect
                          value={operation.executionMode}
                          onChange={(event) =>
                            setTechnicalPermissionDraft((value) => ({
                              ...value,
                              operations: value.operations.map(
                                (row, rowIndex) =>
                                  rowIndex === index
                                    ? {
                                      ...row,
                                      executionMode: event.target
                                        .value as typeof row.executionMode,
                                      ...(event.target.value ===
                                        "InheritConnector"
                                        ? {
                                          commandTemplate: null,
                                          timeoutSeconds: null,
                                          maxRetries: null,
                                          idempotencyMode: null,
                                        }
                                        : {}),
                                    }
                                    : row,
                              ),
                            }))
                          }
                          name="Configuración"
                          aria-label="Configuración"
                          disabled={!isEditing || !canConfigureOperations}
                          options={[
                            {
                              value: "InheritConnector",
                              label: "Heredar del Conector",
                            },
                            { value: "Automatic", label: "Personalizar" },
                            { value: "Unavailable", label: "No disponible" },
                          ]}
                        />
                      </FormItem>
                      <FormItem label="Modo efectivo">
                        <Input
                          value={translate(
                            inherits ? operation.effectiveExecutionMode ?? "Unavailable" : operation.executionMode,
                          )}
                          readOnly
                          aria-label="Modo efectivo"
                        />
                      </FormItem>
                      <OperationExecutionFields
                        value={{
                          timeoutSeconds:
                            timeout === "" ? null : Number(timeout),
                          maxRetries: retries === "" ? null : Number(retries),
                          idempotencyMode: idempotency,
                        }}
                        inherited={inherits}
                        unavailable={
                          operation.executorKind === "Unavailable" ||
                          (isActiveDirectory &&
                            operation.operationType === "Rollback") ||
                          operation.executionMode === "Unavailable" ||
                          (inherits &&
                            operation.effectiveExecutionMode === "Unavailable")
                        }
                        nativeIdempotency={
                          isActiveDirectory &&
                          hasNativeIdempotency(
                            isActiveDirectory
                              ? "ActiveDirectoryLdap"
                              : isSql
                                ? "SqlServer"
                                : "",
                            operation.operationType,
                            command,
                            technicalPermissionDraft.action,
                          )
                        }
                        onChange={(change) =>
                          setTechnicalPermissionDraft((value) => ({
                            ...value,
                            operations: value.operations.map((row, rowIndex) =>
                              rowIndex === index ? { ...row, ...change } : row,
                            ),
                          }))
                        }
                      />
                      {supportsCommands ? (
                        (!inherits || Boolean(command)) && (
                          <FormItem
                            label={
                              <>
                                {inherits
                                  ? "Comando heredado"
                                  : operation.executorKind === "CommandLine"
                                    ? "Definición JSON específica"
                                    : "Comando propio"}
                              </>
                            }
                            className="sm:col-span-2 relative"
                            labelClassName={isSql ? "pr-8 min-h-6" : undefined}
                          >
                            {isSql && <TechnicalAccessSqlHelp
                              connectorId={technicalPermissionDraft.connectorId}
                              mechanismId={technicalPermissionDraft.accessMechanismId}
                              action={technicalPermissionDraft.action} externalScope={technicalPermissionDraft.resource.externalScope}
                              accessRight={technicalPermissionDraft.accessRight}
                              operation={operation.operationType}
                              label={`${operationLabel(operation.operationType)}: ${inherits ? "Comando heredado" : "Comando propio"}`}
                            />}
                            <Textarea
                              className="font-mono text-sm"
                              value={command}
                              onChange={(event) =>
                                setTechnicalPermissionDraft((value) => ({
                                  ...value,
                                  operations: value.operations.map(
                                    (row, rowIndex) =>
                                      rowIndex === index
                                        ? {
                                          ...row,
                                          ...changedOperationCommand(
                                            event.target.value || null,
                                          ),
                                        }
                                        : row,
                                  ),
                                }))
                              }
                              rows={4}
                              readOnly={inherits}
                              disabled={
                                operation.executionMode === "Unavailable"
                              }
                              aria-label={
                                inherits
                                  ? "Comando heredado"
                                  : operation.executorKind === "CommandLine"
                                    ? "Definición JSON específica"
                                    : "Comando propio"
                              }
                            />
                            {processHelp && <small>{processHelp}</small>}
                          </FormItem>
                        )
                      ) : (
                        <>
                        </>
                        /*  <div className="sm:col-span-2 bg-gray-50/30 border border-soft rounded-lg p-3 text-sm text-subtitle-color">
                           <strong>Ejecutor nativo</strong>
                           <p>
                             Esta operación no admite comandos configurados por
                             el usuario.
                           </p>
                         </div> */
                      )}
                    </FormGrid>
                  </article>
                );
              })}
            </div>
          </section>
        </fieldset>
      </Tab>
      <Tab
        name="roles"
        label="Roles relacionados"
        hidden={mode === "create"}
      >
        <fieldset
          disabled={saving}
          className="flex flex-col gap-5 border-0 p-0 m-0 min-w-0"
        >
          {mode !== "create" && (
            <section className="flex flex-col gap-3">
              <div className="text-sm text-subtitle-color [&_h3]:font-semibold [&_h3]:text-primary-color [&_h3]:text-base [&_p]:mt-1">
                <div>
                  <h3>Roles Técnicos que incluyen este Permiso</h3>
                  <p>
                    La composición se modifica únicamente desde la ficha del Rol
                    Técnico. Esta lista informa el modelo vigente y no agrega
                    otra autoridad de escritura al Permiso.
                  </p>
                </div>
              </div>
              <ItemListOrEmpty
                label="Asignados"
                items={technicalPermissionRoles}
                getItemKey={(role) => String(role.id)}
                estimateSize={48}
                minHeight={technicalPermissionRoles.length > 0 ? "compact" : "auto"}
                maxHeight={340}
                emptyMessage="Ningún Rol Técnico incluye directamente este Permiso."
                renderItem={(role) => {
                  const secondaryText = [
                    role.code,
                    role.applicationName,
                  ]
                    .filter(Boolean)
                    .join(" · ");

                  return (
                    <SelectorItemRow
                      key={role.id}
                      item={{
                        id: String(role.id),
                        name: role.name,
                        secondaryText,
                        navigationTargets: [entityNavigationTarget('technicalRole', role.id)],
                        statusIndicator: role.status ? (
                          <StatusIndicatorPill value={role.status} minimal={false} />
                        ) : undefined,
                      }}
                      readOnly
                    />
                  );
                }}
              />
            </section>
          )}
        </fieldset>
      </Tab>
      <Tab name="labor-roles" label="Roles laborales" hidden={!selectedItem?.id}>
        {selectedItem?.id && <TechnicalRelationsTab parentId={String(selectedItem.id)} kind="permission-labor-roles" />}
      </Tab>
      <Tab name="agile-configurations" label="Configuraciones Agile" hidden={!selectedItem?.id}>
        {selectedItem?.id && <TechnicalRelationsTab parentId={String(selectedItem.id)} kind="permission-agile-configurations" />}
      </Tab>
      <Tab name="identities-accounts" label="Identidades y Cuentas" hidden={!selectedItem?.id}>
        {selectedItem?.id && <TechnicalRelationsTab parentId={String(selectedItem.id)} kind="permission-identities-accounts" />}
      </Tab>
    </Tabs>
  );
}
