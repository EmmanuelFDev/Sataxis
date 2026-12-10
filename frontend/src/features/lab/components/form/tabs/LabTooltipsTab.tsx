import { BookOpen, Info, KeyRound, Layers, Shield, Sparkles } from 'lucide-react';
import {
  UiTooltip,
  UiTooltipTriggerBadge,
  type UiTooltipPage,
} from '@/components/tooltip/tooltip';
import { UiTooltipContent } from '@/components/tooltip/TooltipContent';
import Button from '@/components/ui/AxisButton/Button';
import { OperationalAlerts, type OperationalAlertItem } from '@/shared/ui/OperationalAlerts';
import { Pill } from '@/shared/ui/Pill/Pill';

const AUTH_REUSE_PAGES: readonly UiTooltipPage[] = [
  {
    icon: <Shield className="size-3.5 text-zinc-900" />,
    eyebrow: 'Auth0',
    title: 'Detección automática de reutilización',
    subtitle: (
      <>
        Si un token de actualización que ya fue utilizado vuelve a enviarse,{' '}
        <mark className="rounded bg-amber-100/80 px-1 py-0.5 text-zinc-900 font-medium">
          toda la familia de tokens a la que pertenece queda invalidada
        </mark>{' '}
        y el usuario debe iniciar sesión nuevamente.
      </>
    ),
    meta: 'auth0.com/docs/secure/tokens/refresh-tokens/reuse',
  },
  {
    icon: <KeyRound className="size-3.5 text-zinc-900" />,
    eyebrow: 'Auth0 · Rotación',
    title: 'Rotación con ventana de gracia',
    subtitle:
      'Cada intercambio emite un nuevo par de credenciales y revoca el anterior de forma atómica, evitando sesiones huérfanas ante reintentos de red.',
    meta: 'auth0.com/docs/secure/tokens/refresh-tokens/rotation',
  },
];

const GOVERNANCE_PAGES: readonly UiTooltipPage[] = [
  {
    icon: <Layers className="size-3.5 text-zinc-800" />,
    eyebrow: 'Gobierno de accesos',
    title: 'Evaluación por política vigente',
    subtitle:
      'Las solicitudes se evalúan contra las reglas de aprobación activas del recurso antes de generar trabajos en el Worker.',
    meta: 'sataxis/docs/modelo-aprobadores-contextuales',
  },
  {
    icon: <Shield className="size-3.5 text-zinc-800" />,
    eyebrow: 'Evidencia de certificación',
    title: 'Congelamiento de hallazgos',
    subtitle:
      'Cada ejecución conserva la fotografía de accesos observados y esperados para garantizar trazabilidad auditable.',
    meta: 'sataxis/docs/certificacion-textos-hallazgos',
  },
  {
    icon: <BookOpen className="size-3.5 text-zinc-800" />,
    eyebrow: 'Trazabilidad operativa',
    title: 'Motivo obligatorio por operación',
    subtitle:
      'Cuando la política exige justificación, el motivo queda asociado tanto a la aprobación como al evento de auditoría.',
    meta: 'sataxis/docs/modelo-motivo-certificacion',
  },
];

const SINGLE_PAGE_INFO: readonly UiTooltipPage[] = [
  {
    icon: <Sparkles className="size-3.5 text-zinc-800" />,
    eyebrow: 'Referencia única',
    title: 'Popover sin paginación',
    subtitle:
      'Cuando se pasa una sola página en el arreglo pages, el footer de paginación se oculta automáticamente para mantener la tarjeta limpia.',
    meta: 'UiTooltip variant="popover" · 1 página',
  },
];

const SAMPLE_ALERT_ITEMS: readonly OperationalAlertItem[] = [
  {
    id: 'demo-alert-1',
    title: 'Error al aprovisionar membresía en Active Directory para la cuenta jgarcia_pr1.',
    subtitle: 'El conector Windows AD Nova.com.ar devolvió error de timeout tras 2 reintentos.',
    variant: 'rose',
  },
  {
    id: 'demo-alert-2',
    title: 'Cambio de posición pendiente de aprobación por el responsable de área.',
    subtitle: 'Requiere 1 aprobación restante para habilitar la ejecución en el Worker.',
    variant: 'amber',
  },
];

export function LabTooltipsTab() {
  return (
    <div className="flex flex-col gap-6 py-2">
      {/* 1. Variante popover paginada inline con trigger gris (estilo cita) */}
      <section className="flex flex-col gap-2 rounded-xl border border-soft bg-white p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="m-0 text-sm font-semibold text-primary-color">
            1. Popover paginado inline (2 páginas)
          </h4>
          <span className="text-[11px] font-mono text-secondary-color">
            variant=&quot;popover&quot; + pages
          </span>
        </div>
        <p className="m-0 text-sm leading-7 text-secondary-color">
          Al detectar un intento de reutilización de credenciales, el proveedor revoca toda la cadena activa.{' '}
          <UiTooltip
            variant="popover"
            side="top"
            align="start"
            sideOffset={8}
            delay={120}
            triggerElement="span"
            triggerClassName="inline-flex align-middle"
            pages={AUTH_REUSE_PAGES}
          >
            <UiTooltipTriggerBadge
              icon={<Shield className="size-3 text-zinc-900" />}
              label="Auth0"
              countSuffix="+1"
            />
          </UiTooltip>{' '}
          Para aplicaciones en el navegador se recomienda combinar rotación con invalidación inmediata.
        </p>
      </section>

      {/* 2. Variante popover con 3 páginas y de 1 página */}
      <section className="flex flex-col gap-3 rounded-xl border border-soft bg-white p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="m-0 text-sm font-semibold text-primary-color">
            2. Popover multi-página y página única
          </h4>
          <span className="text-[11px] font-mono text-secondary-color">
            3 páginas vs 1 página
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <UiTooltip
            variant="popover"
            side="bottom"
            align="start"
            sideOffset={8}
            delay={120}
            pages={GOVERNANCE_PAGES}
          >
            <UiTooltipTriggerBadge
              icon={<Layers className="size-3 text-zinc-800" />}
              label="Gobierno"
              countSuffix="+2"
            />
          </UiTooltip>

          <UiTooltip
            variant="popover"
            side="bottom"
            align="start"
            sideOffset={8}
            delay={120}
            pages={SINGLE_PAGE_INFO}
          >
            <UiTooltipTriggerBadge
              icon={<Sparkles className="size-3 text-zinc-800" />}
              label="Página única"
            />
          </UiTooltip>
        </div>
      </section>

      {/* 3. Otras formas de usar UiTooltip (clásicas existentes) */}
      <section className="flex flex-col gap-3 rounded-xl border border-soft bg-white p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="m-0 text-sm font-semibold text-primary-color">
            3. Variantes clásicas de UiTooltip
          </h4>
          <span className="text-[11px] font-mono text-secondary-color">
            contrast · themed · interactive
          </span>
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <UiTooltip
            variant="contrast"
            side="top"
            align="center"
            text="Tooltip clásico de texto simple sobre fondo oscuro (variant='contrast')."
          >
            <Button type="button" variant="muted" size="sm">
              Contrast (texto)
            </Button>
          </UiTooltip>

          <UiTooltip
            variant="themed"
            side="top"
            align="center"
            text={
              <UiTooltipContent
                icon={<Info className="size-3.5" />}
                title="Tooltip estructurado clásico"
                subtitle="Subtítulo breve con UiTooltipContent"
                description="Conserva el comportamiento original para ayuda contextual corta."
                badge={<Pill size="xs">Themed</Pill>}
              />
            }
          >
            <Button type="button" variant="muted" size="sm">
              Themed (UiTooltipContent)
            </Button>
          </UiTooltip>

          <UiTooltip
            variant="themed"
            interactive
            side="bottom"
            align="start"
            text={
              <div className="flex max-w-[260px] flex-col gap-1.5 p-3 text-xs text-secondary-color">
                <p className="m-0 font-semibold text-primary-color">Tooltip interactivo</p>
                <p className="m-0">Permite entrar con el cursor para seleccionar texto o accionar controles.</p>
              </div>
            }
          >
            <Button type="button" variant="muted" size="sm">
              Interactive (custom JSX)
            </Button>
          </UiTooltip>
        </div>
      </section>
      {/* 4. Alertas operativas: variante trace con UiTooltip popover */}
      <section className="flex flex-col gap-3 rounded-xl border border-soft bg-white p-4">
        <div className="flex items-center justify-between gap-2">
          <h4 className="m-0 text-sm font-semibold text-primary-color">
            4. OperationalAlerts · Variante trace
          </h4>
          <span className="text-[11px] font-mono text-secondary-color">
            variant=&quot;trace&quot;
          </span>
        </div>
        <OperationalAlerts items={SAMPLE_ALERT_ITEMS} variant="trace" />
      </section>
    </div>
  );
}
