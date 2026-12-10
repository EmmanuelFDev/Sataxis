import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { NotificationSeverity } from './NotificationSeverity';

describe('NotificationSeverity', () => {
  it('hereda la tipografía canónica de Pill sin volver más liviano el texto', () => {
    const html = renderToStaticMarkup(<NotificationSeverity value="Success" />);

    expect(html).toContain('sharedPill');
    expect(html).toContain('Correcto');
    expect(html).not.toContain('text-secondary-color');
    expect(html).not.toContain('font-normal');
  });
});
