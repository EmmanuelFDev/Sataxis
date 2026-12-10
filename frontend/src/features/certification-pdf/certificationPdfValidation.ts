import { CERTIFICATION_PDF_SECTION_OPTIONS } from '@/features/certification-process/domain/certificationPdfExport.types';
import type { CertificationPdfDocument } from './certificationPdf.types';

export function assertCertificationPdfCompleteness(input: CertificationPdfDocument, root: ParentNode) {
  const expectedChapters = CERTIFICATION_PDF_SECTION_OPTIONS.filter(option => input.sections[option.key]).length;
  if (expectedChapters === 0 || root.querySelectorAll('.pdf-chapter').length !== expectedChapters)
    throw new Error('La plantilla no presentó todas las secciones seleccionadas.');
  const expectedPeople = input.sections.personDetails ? input.data.people.length : 0;
  const expectedAccesses = input.sections.personDetails ? input.data.people.reduce((sum, person) => sum + person.accesses.length, 0) : 0;
  if (root.querySelectorAll('[data-pdf-person]').length !== expectedPeople)
    throw new Error('La plantilla no presentó todas las Identidades del anexo seleccionado.');
  if (root.querySelectorAll('[data-pdf-access]').length !== expectedAccesses)
    throw new Error('La plantilla no presentó todos los accesos del anexo seleccionado.');
}
