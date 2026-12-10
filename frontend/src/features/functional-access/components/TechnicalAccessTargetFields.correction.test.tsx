// @vitest-environment jsdom
import { useState } from 'react';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it } from 'vitest';
import { emptyTechnicalAccessResource } from '../functionalAccessModel';
import type { TechnicalAccessResourceDefinition } from '../functionalAccessTypes';
import { TechnicalAccessTargetFields } from './TechnicalAccessTargetFields';

afterEach(cleanup);

it.each(['ActiveDirectoryLdap', 'SqlServer', 'GenericOdbc'])('prepara otro recurso sin reescribir el anterior (%s)', async type => {
  const original = { ...emptyTechnicalAccessResource(), id: 'original', externalReference: 'ERROR', externalScope: 'ANTERIOR' };
  function Harness() {
    const [resource, setResource] = useState<TechnicalAccessResourceDefinition>(original);
    return <TechnicalAccessTargetFields connectorType={type} action={type === 'ActiveDirectoryLdap' ? 'AdGroupMembership' : 'SqlCustomCommand'}
      resource={resource} onChange={setResource} />;
  }
  render(<Harness />); const user = userEvent.setup();
  const name = screen.getByLabelText(type === 'ActiveDirectoryLdap' ? /Grupo de Active Directory/ : 'Referencia externa del acceso') as HTMLInputElement;
  expect(name.readOnly).toBe(true);
  await user.click(screen.getByRole('button', { name: 'Cambiar recurso' }));
  expect(name.readOnly).toBe(false); expect(name.value).toBe('');
  fireEvent.change(name, { target: { value: 'CORREGIDO' } });
  expect(name.value).toBe('CORREGIDO');
  expect(original.externalReference).toBe('ERROR'); expect(original.id).toBe('original');
  if (type !== 'ActiveDirectoryLdap') expect((screen.getByLabelText('Ámbito del acceso') as HTMLInputElement).value).toBe('');
});

it('conserva el recurso cuando la ficha está bloqueada o es sólo lectura', async () => {
  const original = { ...emptyTechnicalAccessResource(), id: 'original', externalReference: 'ERROR' };
  render(<TechnicalAccessTargetFields connectorType="ActiveDirectoryLdap" action="AdGroupMembership" disabled
    resource={original} onChange={() => { throw new Error('No debe modificar el borrador'); }} />);
  expect((screen.getByRole('button', { name: 'Cambiar recurso' }) as HTMLButtonElement).disabled).toBe(true);
  expect((screen.getByLabelText(/Grupo de Active Directory/) as HTMLInputElement).value).toBe('ERROR');
});
