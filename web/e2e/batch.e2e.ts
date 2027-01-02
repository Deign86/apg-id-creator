import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { beforeEach, test } from '@e2e-dev/web';
import { expect } from 'e2e';
import { MADE_UP_PERSON, open, register, signIn, startAgain } from './support/id-maker.ts';

// Many cards from a list.

beforeEach(startAgain);

const LIST = '.e2e/batch/list.csv';

test('a list and its photos become one PDF, and a row that cannot be made says why', async ({ app, screen, browser }) => {
  await mkdir('.e2e/batch', { recursive: true });
  await writeFile(LIST, ['last,first,title,seq,year,photo,kind', 'dela Cruz,Juan,IT Associate,124,2026,made-up-person.png,employee', 'Reyes,Ana,HR Associate,125,2026,nobody.png,employee'].join('\r\n'));
  await open({ app, screen });
  await signIn(screen);
  await screen.getByRole('button', 'Batch from CSV').tap();
  await screen.getByLabel('Choose the list (CSV)').first().setInputFiles(LIST);
  await screen.getByLabel('Choose the photos').first().setInputFiles([MADE_UP_PERSON]);

  const pdf = await browser.waitForDownload(() => screen.getByRole('button', 'Make the batch').tap(), { timeout: 60_000 });

  expect((await readFile(pdf.absolutePath)).subarray(0, 5).toString()).toBe('%PDF-');
  await expect(screen.getByText('1 made', { exact: true })).toBeVisible();
  await expect(screen.getByText('1 skipped', { exact: true })).toBeVisible();
  await screen.getByText('Each row (2)').tap();
  await expect(screen.getByText(/nobody\.png/)).toBeVisible();
  await expect.poll(async () => (await register(app)).map((e) => e.id)).toEqual(['APG-2026-124']);
});

test('the example list is saved to fill in', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await screen.getByRole('button', 'Batch from CSV').tap();
  const example = await browser.waitForDownload(() => screen.getByRole('button', 'Save an example list to fill in').tap());
  expect(await readFile(example.absolutePath, 'utf8')).toMatch(/^last,first,middle,suffix,title,title2,seq,year,photo,signature,replacement,kind\r\n/);
});
