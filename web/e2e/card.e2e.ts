import { readFile } from 'node:fs/promises';
import { beforeEach, test } from '@e2e-dev/web';
import { expect } from 'e2e';
import { JUAN, MADE_UP_PERSON, choosePhoto, fillDetails, issuedElsewhere, makeCard, next, open, register, sign, signIn, startAgain } from './support/id-maker.ts';

// One ID, from the name to the file that is printed.

beforeEach(startAgain);

test('an ID is made, saved as a PDF and written to the shared register', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await signIn(screen);
  await makeCard({ screen, browser }, JUAN);
  await expect(screen.getByRole('main')).toContainText('Juan S. Dela Cruz');
  await expect(screen.getByRole('main')).toContainText('APG-2026-124');

  const pdf = await browser.waitForDownload(() => screen.getByRole('button', 'Save the PDF').tap(), { timeout: 30_000 });

  expect(pdf.suggestedFilename).toBe('APG-2026-124_DelaCruz.pdf');
  const bytes = await readFile(pdf.absolutePath);
  expect(bytes.subarray(0, 5).toString()).toBe('%PDF-');
  expect(bytes.toString('latin1')).toMatch(/\/MediaBox\s*\[\s*0 0 841\.\d+ 595\.\d+/);
  await expect(screen.getByRole('main')).toContainText('Print it at 100%');
  await expect.poll(async () => (await register(app)).map((e) => `${e.id} ${e.name}, ${e.title}`)).toEqual(['APG-2026-124 Juan S. Dela Cruz, IT Associate']);

  await screen.getByRole('button', 'Start a new ID').tap();
  await expect(screen.getByLabel('Last name')).toHaveValue('');
});

test('a card drawn here is the card the desktop apps print', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await fillDetails(screen, { last: 'Aureo', first: 'Christopher Joseph', middle: 'V.', title: 'IT Associate', number: '122' });
  await choosePhoto(screen, '../assets/example-cut-out.png');
  await next(screen);
  await sign({ screen, browser });
  await next(screen);
  const [front, back] = await browser.waitForDownloads(() => screen.getByRole('button', 'Save as pictures').tap(), { count: 2, timeout: 30_000 });
  expect([front?.suggestedFilename, back?.suggestedFilename]).toEqual(['APG-2026-122_Aureo-front.png', 'APG-2026-122_Aureo-back.png']);

  // The zones and limits of the desktop apps' own check (mac/IdMaker.Mac/SelfTest.cs, CardAgainstTheWebApp), in
  // millimetres. Not the signature, which is signed by hand here; it lies apart from every one of these.
  const zones = [
    { name: 'photo', box: [17, 10, 36.5, 40], mean: 6, changed: 0.03 },
    { name: 'name', box: [33, 59.5, 19, 6.5], mean: 14, changed: 0.08 },
    { name: 'employee number', box: [28, 78, 25, 4], mean: 14, changed: 0.12 },
    { name: 'QR', box: [1.6, 66, 9, 9], mean: 1, changed: 0.002 },
  ] as const;
  const here = (await readFile(front!.absolutePath)).toString('base64');
  const golden = (await readFile('../test/golden-front.png')).toString('base64');
  // In the page, which has a PNG reader. Strings, as these files' types have no DOM.
  const found = (await browser.evaluate(`(async () => {
    const pixels = async (png) => {
      const picture = new Image();
      picture.src = 'data:image/png;base64,' + png;
      await picture.decode();
      const canvas = Object.assign(document.createElement('canvas'), { width: picture.width, height: picture.height });
      const pen = canvas.getContext('2d');
      pen.drawImage(picture, 0, 0);
      return pen.getImageData(0, 0, canvas.width, canvas.height);
    };
    const [a, b] = [await pixels('${here}'), await pixels('${golden}')];
    const perMm = b.width / 53.98;
    return { same: a.width === b.width && a.height === b.height, zones: ${JSON.stringify(zones)}.map(({ name, box }) => {
      const [x0, y0, w, h] = box.map((mm) => Math.round(mm * perMm));
      let sum = 0, changed = 0, n = 0;
      for (let y = y0; y < Math.min(y0 + h, b.height); y++) for (let x = x0; x < Math.min(x0 + w, b.width); x++) {
        const o = (y * b.width + x) * 4;
        const d = Math.max(...[0, 1, 2].map((c) => Math.abs(a.data[o + c] - b.data[o + c])));
        sum += d; n++; if (d > 48) changed++;
      }
      return { name, mean: sum / n, changed: changed / n };
    }) };
  })()`)) as { same: boolean; zones: { name: string; mean: number; changed: number }[] };

  expect(found.same).toBe(true);
  for (const [i, zone] of zones.entries()) {
    const drawn = found.zones[i]!;
    expect(drawn.mean <= zone.mean && drawn.changed <= zone.changed, `${zone.name}: mean ${drawn.mean}, changed ${drawn.changed}`).toBe(true);
  }
});

test('a number somebody else has is refused, wherever it was issued', async ({ app, screen }) => {
  await issuedElsewhere(app, { id: 'APG-2026-124', year: 2026, seq: 124, name: 'Maria L. Santos', title: 'HR Associate', issuedAt: '2026-11-02T02:00:00Z' });
  await open({ app, screen });
  await signIn(screen);
  await fillDetails(screen, JUAN);

  await expect(screen.getByRole('main')).toContainText('APG-2026-124 was already issued to Maria L. Santos');
  await expect(screen.getByRole('heading', 'Select job position')).toBeVisible();

  await screen.getByRole('textbox', 'Employee number').fill('125');
  await next(screen);
  await expect(screen.getByRole('heading', 'ID holder’s photo')).toBeVisible();
});

test('the person is cut out of the photo in the browser, and the photo goes nowhere', async ({ app, screen, browser }) => {
  const sent: string[] = [];
  await browser.route(/./, async (route) => {
    if (route.request.method !== 'GET') sent.push(`${route.request.method} ${route.request.url}`);
    await route.fallback();
  });
  await open({ app, screen });
  await fillDetails(screen, JUAN);
  await choosePhoto(screen, MADE_UP_PERSON);

  // The wall behind the made-up person is #9fb7c9. Nothing on the card itself is that blue.
  const wall = await browser.evaluate(`(() => {
    const card = document.getElementById('card');
    const { data } = card.getContext('2d').getImageData(0, 0, card.width, card.height);
    let wall = 0, shirt = 0;
    for (let o = 0; o < data.length; o += 4) {
      if (Math.abs(data[o] - 0x9f) + Math.abs(data[o + 1] - 0xb7) + Math.abs(data[o + 2] - 0xc9) < 12) wall++;
      if (Math.abs(data[o] - 0x23) + Math.abs(data[o + 1] - 0x39) + Math.abs(data[o + 2] - 0x5d) < 12) shirt++;
    }
    return { wall: wall / (data.length / 4), shirt: shirt / (data.length / 4) };
  })()`) as { wall: number; shirt: number };
  expect(wall.wall).toBeLessThan(0.005);
  expect(wall.shirt).toBeGreaterThan(0.05);
  expect(sent).toEqual([]);
});
