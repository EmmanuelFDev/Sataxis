import type { MouseEvent } from 'react';
import { Pilcrow } from 'lucide-react';
import CustomSelect from '@/components/ui/selects/CustomSelect/CustomSelect';
import { Popover, PopoverContent, PopoverTrigger } from '@/components/ui/popover';
import type { MailTypography } from '../domain/mailTemplateFormatting';
import { MAIL_FONTS, MAIL_FONT_SIZES, MAIL_LINE_HEIGHTS, MAIL_SPACING } from '../domain/mailTemplateStyles';

interface Props {
  value: MailTypography; disabled: boolean; captureSelection: () => void; restoreSelection: () => void;
  keepSelection: (event: MouseEvent) => void; buttonClassName: string;
  onChange: (setting: keyof MailTypography, value: string) => void;
}
export function MailTemplateTypographyToolbar({ value, disabled, captureSelection, restoreSelection, keepSelection, buttonClassName, onChange }: Props) {
  const blockOptions = [{ value: 'p', label: 'Texto normal' }, { value: 'h1', label: 'Título grande' }, { value: 'h2', label: 'Título' }, { value: 'h3', label: 'Subtítulo' }];
  const fontSizes = [...new Set([...MAIL_FONT_SIZES, Number.parseInt(value.fontSize)])].sort((a, b) => a - b).map(size => ({ value: `${size}px`, label: `${size} px` }));
  const paragraphControls = [
    { key: 'block' as const, label: 'Estilo', options: blockOptions },
    { key: 'lineHeight' as const, label: 'Interlineado', options: [...new Set([...MAIL_LINE_HEIGHTS, '1.6', value.lineHeight])].map(line => ({ value: line, label: line.replace('.', ',') })) },
    { key: 'marginTop' as const, label: 'Espacio anterior', options: [...new Set([...MAIL_SPACING, Number.parseInt(value.marginTop)])].sort((a, b) => a - b).map(space => ({ value: `${space}px`, label: `${space} px` })) },
    { key: 'marginBottom' as const, label: 'Espacio posterior', options: [...new Set([...MAIL_SPACING, Number.parseInt(value.marginBottom)])].sort((a, b) => a - b).map(space => ({ value: `${space}px`, label: `${space} px` })) },
  ];
  const compactSelect = (key: 'fontFamily' | 'fontSize', ariaLabel: string, options: Array<{ value: string; label: string }>) =>
    <CustomSelect name={`mail-${key}`} ariaLabel={ariaLabel} value={value[key]} disabled={disabled}
      size="sm" className={key === 'fontFamily' ? '!w-[68px]' : '!w-[64px]'} options={options} contentClassName="max-h-60" onOpenChange={open => { if (open) captureSelection(); }}
      onCloseAutoFocus={event => { event.preventDefault(); restoreSelection(); }} onChange={event => onChange(key, event.target.value)} />;

  return <>
    <div className="flex shrink-0 items-center gap-1">
      {compactSelect('fontFamily', 'Tipo de texto', MAIL_FONTS)}
      {compactSelect('fontSize', 'Tamaño de texto', fontSizes)}
    </div>
    <Popover onOpenChange={open => { if (open) captureSelection(); }}>
      <PopoverTrigger asChild>
        <button type="button" disabled={disabled} className={buttonClassName} aria-label="Estilo de párrafo" title="Estilo de párrafo" onMouseDown={keepSelection}>
          <Pilcrow className="h-4 w-4" strokeWidth={1.75} />
        </button>
      </PopoverTrigger>
      <PopoverContent align="start" collisionPadding={12} className="w-72 p-3" onCloseAutoFocus={event => { event.preventDefault(); restoreSelection(); }}>
        <div className="grid grid-cols-2 gap-2" aria-label="Opciones de párrafo">
          {paragraphControls.map(control => <label key={control.key} className="min-w-0 text-xs text-secondary-color flex flex-col gap-1">
            {control.label}
            <CustomSelect name={`mail-${control.key}`} ariaLabel={control.label} value={value[control.key]} disabled={disabled}
              size="sm" options={control.options} contentClassName="max-h-60" onOpenChange={open => { if (open) captureSelection(); }}
              onCloseAutoFocus={event => { event.preventDefault(); restoreSelection(); }} onChange={event => onChange(control.key, event.target.value)} />
          </label>)}
        </div>
      </PopoverContent>
    </Popover>
  </>;
}
