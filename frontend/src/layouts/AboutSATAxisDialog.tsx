import { useEffect, useState } from 'react';
import { ChevronDown, Copy } from 'lucide-react';
import Button from '@/components/ui/AxisButton/Button';
import { getProductVersion, getProductBuildInfo, getProductVersionDetails } from '@/services/api';
import { copyTextToClipboard, notifyError, notifySuccess } from '@/shared/hooks/useToastNotification';
import { formatProductVersion } from '@/shared/productVersionPresentation';
import { ActionModalLayout } from '@/shared/ui/Modal/ActionModalLayout';

const channelLabels = { development: 'Desarrollo', qa: 'QA', release: 'Release' } as const;

async function readVersion() {
  const [version, build, details] = await Promise.all([
    getProductVersion(), getProductBuildInfo(), getProductVersionDetails(),
  ]);
  return { version: version ? formatProductVersion(version, build) : null, build, ...details };
}

export function AboutSATAxisDialog({ onClose }: { onClose: () => void }) {
  const [info, setInfo] = useState<Awaited<ReturnType<typeof readVersion>> | null>(null);
  useEffect(() => {
    let active = true;
    void readVersion().then(
      result => { if (active) setInfo(result); },
      () => { if (active) setInfo({ version: null, build: null, webVersion: null, sourceCandidate: null }); },
    );
    return () => { active = false; };
  }, []);

  const version = info?.version;
  const build = info?.build;
  const channel = build ? channelLabels[build.channel] : null;
  const copyVersion = async () => {
    if (!info?.version) return;
    const lines = [`SATAxis ${info.version}`];
    if (build) lines.push(`Canal: ${channelLabels[build.channel]}`, `Compilación: ${build.buildId}`);
    if (info.webVersion) lines.push(`Sitio web: ${info.webVersion}`);
    if (info.sourceCandidate) lines.push(`Candidato de origen: ${info.sourceCandidate}`);
    if (await copyTextToClipboard(lines.join('\n'))) notifySuccess('Datos de versión copiados.');
    else notifyError('No se pudieron copiar los datos. Podés seleccionarlos y copiarlos manualmente.');
  };

  return <ActionModalLayout open onClose={onClose} title="Acerca de SATAxis" modalWidth={480}
    footer={<div className="flex w-full flex-wrap justify-end gap-2">
      <Button type="button" variant="ghost" onClick={onClose}>Cerrar</Button>
      <Button type="button" variant="primary" disabled={!version} onClick={() => void copyVersion()}>
        <Copy className="size-4" aria-hidden="true" /> Copiar datos de versión
      </Button>
    </div>}>
    {!info ? <p role="status" className="text-sm text-secondary-color">Consultando la versión instalada…</p>
      : !version ? <p className="text-sm text-secondary-color">La versión de esta instalación no está disponible.</p>
        : <div className="select-text space-y-4">
          <div className="rounded-lg border border-soft bg-muted/30 p-4">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div>
                <p className="text-xs font-medium text-secondary-color">Versión del producto</p>
                <p className="mt-1 text-2xl font-semibold tabular-nums text-primary-color">{version}</p>
              </div>
              {channel && <span className="rounded-md border border-soft bg-background px-2.5 py-1 text-xs font-medium text-secondary-color">
                {channel}
              </span>}
            </div>
            {build && <dl className="mt-3 border-t border-soft pt-3">
              <dt className="text-xs text-secondary-color">Compilación</dt>
              <dd className="mt-1 break-all font-mono text-xs text-primary-color">{build.buildId}</dd>
            </dl>}
          </div>
          {(info.webVersion || info.sourceCandidate) && <details className="group rounded-lg border border-soft px-3">
            <summary className="flex cursor-pointer list-none items-center justify-between gap-2 py-2.5 text-sm font-medium text-primary-color [&::-webkit-details-marker]:hidden">
              Detalles técnicos <ChevronDown className="size-4 text-secondary-color transition-transform group-open:rotate-180" aria-hidden="true" />
            </summary>
            <dl className="grid grid-cols-[minmax(0,1fr)_auto] gap-x-4 gap-y-2 border-t border-soft py-3 text-xs">
              {info.webVersion && <>
                <dt className="text-secondary-color">Versión del sitio web</dt>
                <dd className="font-mono text-primary-color">{info.webVersion}</dd>
              </>}
              {info.sourceCandidate && <>
                <dt className="text-secondary-color">Candidato de origen</dt>
                <dd className="font-mono text-primary-color">{info.sourceCandidate}</dd>
              </>}
            </dl>
          </details>}
        </div>}
  </ActionModalLayout>;
}
