import { Input } from '@/components/ui/input';
import { Textarea } from '@/components/ui/textarea';
import { FormGrid, FormItem } from '@/shared/ui/FormLayout/FormLayout';
import type { ReactNode } from 'react';
import { ConnectorSqlExample } from './ConnectorSqlExample';

type CommandDefinition = { executable: string; arguments: string[]; workingDirectory?: string; successExitCodes?: number[] };

export function ConnectorCommandEditor({ type, value, onChange, disabled, required, label = 'Comando', hint, error, sqlExample, sqlHelp }: {
  type: string; value: string; onChange: (value: string) => void; disabled?: boolean; required?: boolean; label?: string; hint?: ReactNode; error?: ReactNode; sqlExample?: string; sqlHelp?: string;
}) {
  if (type !== 'CommandLine') return <FormItem label={label} required={required} hint={hint} error={error} className="relative" labelClassName={sqlExample ? 'pr-8 min-h-6' : undefined}>
    {sqlExample && <ConnectorSqlExample label={label} query={sqlExample} description={sqlHelp} />}
    <Textarea aria-label={label} aria-invalid={Boolean(error)} disabled={disabled} required={required} rows={5} maxLength={32000} className={sqlExample ? 'bg-white font-mono text-[13px]' : 'bg-white'} value={value} onChange={event => onChange(event.target.value)} />
  </FormItem>;
  let definition: CommandDefinition = { executable: '', arguments: [], successExitCodes: [0] };
  let invalid = false;
  try {
    if (value) {
      const parsed = JSON.parse(value) as CommandDefinition;
      if (!parsed || typeof parsed.executable !== 'string' || !Array.isArray(parsed.arguments)
        || !parsed.arguments.every(argument => typeof argument === 'string')
        || parsed.successExitCodes !== undefined && (!Array.isArray(parsed.successExitCodes) || !parsed.successExitCodes.every(Number.isInteger))
        || parsed.workingDirectory !== undefined && typeof parsed.workingDirectory !== 'string') throw new Error('Definición inválida');
      definition = { ...definition, ...parsed };
    }
  } catch { invalid = true; }
  const update = (change: Partial<CommandDefinition>) => onChange(JSON.stringify({ ...definition, ...change }));
  return <FormGrid cols={2}>
    <FormItem label={`${label}: ejecutable`} required={required} hint="Ruta absoluta en el equipo del Worker." error={error ?? (invalid ? 'La definición guardada no es válida. Completá los campos para reemplazarla.' : undefined)}><Input disabled={disabled} required={required} aria-invalid={Boolean(error || invalid)} value={definition.executable} onChange={event => update({ executable: event.target.value })} placeholder="C:\Adaptadores\MiAdaptador.exe" /></FormItem>
    <FormItem label="Directorio de trabajo (opcional)"><Input disabled={disabled} value={definition.workingDirectory ?? ''} onChange={event => update({ workingDirectory: event.target.value || undefined })} /></FormItem>
    <FormItem label="Argumentos" hint="Un argumento por línea. Se envían separados, sin intérprete de comandos."><Textarea disabled={disabled} rows={4} value={definition.arguments.join('\n')} onChange={event => update({ arguments: event.target.value ? event.target.value.split('\n') : [] })} /></FormItem>
    <FormItem label="Códigos de salida correctos" hint="Números separados por coma; normalmente 0."><Input disabled={disabled} value={(definition.successExitCodes ?? [0]).join(', ')} onChange={event => update({ successExitCodes: event.target.value.split(',').map(code => Number(code.trim())) })} /></FormItem>
    <p className="text-subtitle-color">El proceso recibe SATAXIS_OPERATION_INPUT y devuelve el resultado JSON por la salida estándar. Las credenciales se administran en la Conexión.</p>
  </FormGrid>;
}
