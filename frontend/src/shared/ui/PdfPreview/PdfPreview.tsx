import { useEffect, useState } from 'react';

export function PdfPreview({ content, className }: { content: string; className?: string }) {
  const [url, setUrl] = useState('');
  const [error, setError] = useState('');
  useEffect(() => {
    setUrl(''); setError('');
    if (!content) return;
    let objectUrl = '';
    try {
      if (!content.startsWith('base64:')) throw new Error('El contenido no es un PDF binario.');
      const binary = atob(content.slice(7));
      if (!binary.startsWith('%PDF-')) throw new Error('El contenido no es un PDF válido.');
      const bytes = Uint8Array.from(binary, character => character.charCodeAt(0));
      objectUrl = URL.createObjectURL(new Blob([bytes], { type: 'application/pdf' }));
      setUrl(objectUrl);
    } catch { setError('No se pudo abrir la vista previa del PDF.'); }
    return () => { if (objectUrl) URL.revokeObjectURL(objectUrl); };
  }, [content]);
  return url ? <iframe title="Detalle de certificación en PDF" src={url} className={className} style={{ width: '100%', minHeight: '65vh' }} />
    : <p role="status" className="text-secondary-color">{error || 'El PDF todavía no está disponible.'}</p>;
}
