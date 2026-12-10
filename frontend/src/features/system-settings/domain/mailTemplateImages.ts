export const MAX_MAIL_IMAGE_BYTES = 1_048_576;
export const MAX_MAIL_CONTENT_LENGTH = 2_000_000;

export async function readMailImage(file: File): Promise<{ source: string; width: number; alt: string }> {
  if (!['image/png', 'image/jpeg'].includes(file.type) || file.size > MAX_MAIL_IMAGE_BYTES)
    throw new Error('Elegí una imagen PNG o JPG de hasta 1 MB.');
  const source = await new Promise<string>((resolve, reject) => {
    const reader = new FileReader(); reader.onload = () => resolve(String(reader.result));
    reader.onerror = () => reject(new Error('No se pudo leer la imagen seleccionada.')); reader.readAsDataURL(file);
  });
  const image = new Image(); image.src = source;
  try { await image.decode(); } catch { throw new Error('El archivo seleccionado no es una imagen válida.'); }
  if (image.naturalWidth < 1 || image.naturalHeight < 1 || image.naturalWidth > 4096 || image.naturalHeight > 4096)
    throw new Error('La imagen debe medir como máximo 4096 × 4096 píxeles.');
  return { source, width: image.naturalWidth, alt: file.name.replace(/\.[^.]+$/, '') || 'Imagen del mensaje' };
}
