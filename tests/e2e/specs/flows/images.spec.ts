import * as api from '../../support/api';
import { expect, test } from '../../support/fixtures';

// D-057: fotka tábora a logo pořadatele jsou veřejné (anonymní GET). Server nahraný obrázek dekóduje (SkiaSharp) a uloží
// znovu bez metadat: EXIF s GPS polohou a zařízením zmizí, orientace z EXIF se promítne do pixelů. Test běží proti
// docker stacku, takže zároveň ověří, že se nativní knihovna SkiaSharp v Linux image API načte (jinak nahrání skončí 500).

test('fotka tábora a logo se uloží bez EXIF (GPS, zařízení) a se správnou orientací', async ({ request }) => {
  const org = await api.registerOrganizer(request);
  const camp = await api.createCamp(request, org);
  const upload = api.exifJpeg();
  expect(upload.includes(api.EXIF_DEVICE_MARKER), 'kontrola: nahrávaný soubor nese EXIF').toBe(true);
  expect(api.jpegMarkers(upload), 'kontrola: nahrávaný soubor má segment APP1').toContain(0xe1);

  for (const url of [`/api/camps/${camp.campId}/photo`, `/api/organizers/${org.organizerId}/logo`]) {
    await api.call(request, 'POST', url, {
      session: org,
      multipart: { file: { name: 'z-telefonu.jpg', mimeType: 'image/jpeg', buffer: upload } },
    });

    // Veřejné stažení bez přihlášení.
    const served = await api.call(request, 'GET', url);
    expect(served.headers()['content-type'], url).toContain('image/jpeg');
    const body = await served.body();
    expect(api.jpegMarkers(body), `${url}: žádný segment APP1 (EXIF / XMP)`).not.toContain(0xe1);
    expect(body.includes('Exif'), `${url}: bez EXIF`).toBe(false);
    expect(body.includes(api.EXIF_DEVICE_MARKER), `${url}: bez údajů o zařízení`).toBe(false);
    expect(api.jpegSize(body), `${url}: orientace 6 je otočená v pixelech`).toEqual({ width: 20, height: 40 });
  }
});

// D-072: fotka z telefonu 4032 × 3024 px se neodmítne, server ji zmenší (delší strana fotky tábora 2560 px, loga
// 1024 px). JPEG se v Linux image dekóduje rovnou zmenšený (libjpeg-turbo po osminách), pak se převzorkuje.
test('fotka 4032 × 3024 px z telefonu se uloží zmenšená', async ({ request }) => {
  const org = await api.registerOrganizer(request);
  const camp = await api.createCamp(request, org);
  const upload = api.phonePhotoJpeg();
  expect(api.jpegSize(upload), 'kontrola: nahrávaná fotka má rozměr 12MPx fotky').toEqual({ width: 4032, height: 3024 });

  const stored = [
    { url: `/api/camps/${camp.campId}/photo`, size: { width: 2560, height: 1920 } },
    { url: `/api/organizers/${org.organizerId}/logo`, size: { width: 1024, height: 768 } },
  ];
  for (const { url, size } of stored) {
    await api.call(request, 'POST', url, {
      session: org,
      multipart: { file: { name: 'IMG_0001.jpg', mimeType: 'image/jpeg', buffer: upload } },
    });

    const served = await api.call(request, 'GET', url);
    expect(served.headers()['content-type'], url).toContain('image/jpeg');
    expect(api.jpegSize(await served.body()), `${url}: zmenšená`).toEqual(size);
  }
});
