import type { CertificationReviewAccess } from '../domain/certificationAccessReview.types';
import { LabelAccordion, LinearPropertyRow } from '@/shared/ui/LabelAccordion/LabelAccordion';
import { Pill } from '@/shared/ui/Pill/Pill';
import { Server, Terminal, Shield, Workflow, ShieldCheck, GitBranch } from 'lucide-react';

function targetKindLabel(value: string) {
  if (value === 'TechnicalRole') return 'Rol Técnico';
  if (value === 'TechnicalPermission') return 'Permiso Técnico';
  if (value === 'PlatformAccount') return 'Cuenta de plataforma';
  return value || 'Acceso técnico';
}

function targetScopeLabel(value: string) {
  if (value === 'RoleOnly') return 'Sólo el rol';
  if (value === 'ContentsOnly') return 'Sólo contenidos';
  if (value === 'RoleAndContents') return 'Rol y contenidos';
  return value;
}

export function TechnicalResolutionDetail({ access }: { access: CertificationReviewAccess }) {
  const target = access.fulfillmentTarget;
  const capabilities = access.effectiveCapabilities ?? [];
  const resolutions = access.technicalRoleResolutions ?? [];

  if (!target && !capabilities.length && !resolutions.length) return null;

  return (
    <div className="rounded-lg border border-soft bg-muted/20 p-2.5">
      <LabelAccordion
        title="Objetivo físico, capacidades y procedencia"
        defaultOpen={false}
      >
        <div className="space-y-2.5 pt-2 text-xs">
          {target && (
            <div className="space-y-1">
              <LinearPropertyRow
                label="Objetivo certificado"
                icon={<Server className="size-3.5" />}
              >
                <div className="flex items-center gap-1.5 flex-wrap">
                  <Pill size="xs" variant="slate">
                    {targetKindLabel(target.targetKind)}
                  </Pill>
                  <span className="font-semibold text-primary-color">{target.name || target.code}</span>
                </div>
              </LinearPropertyRow>

              {target.queryOperation && (
                <LinearPropertyRow
                  label="Operación de consulta"
                  icon={<Terminal className="size-3.5" />}
                >
                  <span className="text-secondary-color">
                    {target.queryOperation.executionMode} · {target.queryOperation.configurationSource}
                  </span>
                </LinearPropertyRow>
              )}

              {target.queryOperation?.targetScope && (
                <LinearPropertyRow
                  label="Alcance Query"
                  icon={<Shield className="size-3.5" />}
                >
                  <span className="text-secondary-color">
                    {targetScopeLabel(target.queryOperation.targetScope)}
                  </span>
                </LinearPropertyRow>
              )}

              {target.queryOperation?.connectorCode && (
                <LinearPropertyRow
                  label="Conector"
                  icon={<GitBranch className="size-3.5" />}
                >
                  <span className="text-secondary-color">
                    {target.queryOperation.connectorName || target.queryOperation.connectorCode}
                    {target.queryOperation.connectorName ? ` [${target.queryOperation.connectorCode}]` : ''}
                  </span>
                </LinearPropertyRow>
              )}

              {target.queryOperation?.commandTemplateHash && (
                <LinearPropertyRow
                  label="Huella del comando"
                  icon={<Terminal className="size-3.5" />}
                >
                  <span className="font-mono text-[10px] text-secondary-color">
                    {target.queryOperation.commandTemplateHash.slice(0, 16)}…
                  </span>
                </LinearPropertyRow>
              )}
            </div>
          )}

          {resolutions.length > 0 && (
            <div className="space-y-1.5 pt-2 border-t border-soft">
              <span className="font-semibold text-primary-color flex items-center gap-1">
                <Workflow className="size-3 text-secondary-color" />
                Roles solicitados y rutas
              </span>
              <div className="space-y-1 pl-1">
                {resolutions.map(resolution => (
                  <div
                    key={`${resolution.rootRoleCode}-${resolution.targetKind}-${resolution.resolutionFingerprint}`}
                    className="p-1.5 rounded bg-background border border-soft text-secondary-color text-xs"
                  >
                    <span className="font-medium text-primary-color">
                      {resolution.rootRoleName || resolution.rootRoleCode}
                    </span>
                    <span className="text-[11px] text-secondary-color">
                      {' '}→ {resolution.targetPaths.map(path => path.map(step => step.name || step.code).join(' → ')).join(' | ')}
                    </span>
                    <span className="font-mono text-[10px] text-placeholder-color ml-1">
                      (huella {resolution.resolutionFingerprint.slice(0, 12)}…)
                    </span>
                  </div>
                ))}
              </div>
            </div>
          )}

          {capabilities.length > 0 && (
            <div className="space-y-1.5 pt-2 border-t border-soft">
              <span className="font-semibold text-primary-color flex items-center gap-1">
                <ShieldCheck className="size-3 text-secondary-color" />
                Capacidades efectivas ({capabilities.length})
              </span>
              <div className="flex flex-wrap gap-1.5 pl-1">
                {capabilities.map(capability => (
                  <Pill key={capability.code} size="xs" variant="slate">
                    <span>{capability.name || capability.code}</span>
                    {capability.criticality && (
                      <span className="opacity-70 ml-1">· {capability.criticality}</span>
                    )}
                  </Pill>
                ))}
              </div>
            </div>
          )}
        </div>
      </LabelAccordion>
    </div>
  );
}
