import { createRoot } from 'react-dom/client';
import { flushSync } from 'react-dom';
import '@fontsource-variable/inter';
import '@/app/DataGrid.css';
import './print.css';
import { CertificationPdfReport } from './CertificationPdfReport';
import type { CertificationPdfDocument } from './certificationPdf.types';
import { assertCertificationPdfCompleteness } from './certificationPdfValidation';

declare global {
  interface Window { certificationPdfDocument: CertificationPdfDocument; certificationPdfReady: boolean }
}

async function present() {
  const input = window.certificationPdfDocument;
  if (!input || input.templateVersion !== 'certification-run-pdf-v1') throw new Error('La plantilla PDF recibió un contrato desconocido.');
  document.title = `SATAxis · ${input.data.detail.run.campaignName} · ${input.data.detail.run.runNumber}`;
  const root = document.getElementById('root');
  if (!root) throw new Error('No se encontró el contenedor del PDF.');
  flushSync(() => createRoot(root).render(<CertificationPdfReport document={input} />));
  await document.fonts.ready;
  if (!document.fonts.check('10px "Inter Variable"'))
    throw new Error('No se pudo cargar la tipografía de la plantilla PDF.');
  assertCertificationPdfCompleteness(input, root);
  window.certificationPdfReady = true;
}
void present();
