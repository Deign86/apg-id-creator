import { beforeEach, test } from '@e2e-dev/web';
import { expect } from 'e2e';
import { JUAN, MADE_UP_PERSON, choosePhoto, closeTool, fillDetails, next, open, openSignedOut, ready, sign, signIn, startAgain } from './support/id-maker.ts';
import type { Fixtures } from './support/id-maker.ts';

// The page itself: on a phone, its settings, the card's design, and a newer version of it.

beforeEach(startAgain);

/** What is wider than the screen, or too small for a finger, by its words. */
async function troubles(browser: Fixtures['browser']): Promise<unknown> {
  return browser.evaluate(`(() => {
    const wide = document.documentElement.scrollWidth > innerWidth ? ['the page scrolls sideways'] : [];
    const small = [...document.querySelectorAll('button, select, input:not([type=file]):not([type=radio]):not([type=checkbox]):not([type=range])')]
      .filter((el) => el.checkVisibility() && !el.closest('[inert]') && !el.matches('.link, .info, .chip-drop'))
      .filter((el) => { const r = el.getBoundingClientRect(); return r.height < 43.5 || r.right > innerWidth + 0.5 || r.left < -0.5; })
      .map((el) => (el.getAttribute('aria-label') ?? el.textContent ?? el.id).trim());
    return [...wide, ...small];
  })()`);
}

test('an ID is made on a small phone: nothing scrolls sideways and every control takes a finger', async ({ app, screen, browser }) => {
  await browser.setViewport({ width: 320, height: 640 });
  await openSignedOut({ app, screen });
  expect(await troubles(browser)).toEqual([]);
  await signIn(screen);
  await ready(screen);
  expect(await troubles(browser)).toEqual([]);
  for (const tool of [/^Issued IDs/, 'Batch from CSV', 'Printer setting', 'Card design']) {
    await screen.getByRole('button', tool).tap();
    expect(await troubles(browser), String(tool)).toEqual([]);
    await closeTool(screen);
  }
  await fillDetails(screen, JUAN);
  expect(await troubles(browser)).toEqual([]);
  await choosePhoto(screen, MADE_UP_PERSON);
  expect(await troubles(browser)).toEqual([]);
  await next(screen);
  expect(await troubles(browser)).toEqual([]);
  await sign({ screen, browser });
  await next(screen);
  await screen.getByRole('button', 'Save the PDF').waitFor();
  expect(await troubles(browser)).toEqual([]);
  const pdf = await browser.waitForDownload(() => screen.getByRole('button', 'Save the PDF').tap(), { timeout: 30_000 });
  expect(pdf.suggestedFilename).toBe('APG-2026-124_DelaCruz.pdf');
});

test('the printer setting and dark mode are as they were left', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await screen.getByRole('radio', 'Dark').check();
  await screen.getByRole('button', 'Printer setting').tap();
  await screen.getByLabel('How your printer turns the paper over').selectOption('On the short edge');

  await browser.reload();
  await expect(screen.getByRole('radio', 'Dark')).toBeChecked();
  await expect.poll(() => browser.evaluate('getComputedStyle(document.body).backgroundColor')).toBe('rgb(9, 10, 9)');
  await screen.getByRole('button', 'Printer setting').tap();
  await expect(screen.getByLabel('How your printer turns the paper over')).toHaveValue('short');
});

test('the boxes on the card are moved, kept, and put back', async ({ app, screen, browser }) => {
  await open({ app, screen });
  const moved = async () => String(await browser.evaluate('Object.keys(localStorage).join()'));
  const before = await moved();
  await screen.getByRole('button', 'Card design').tap();
  await screen.getByRole('button', 'Show the map').tap();
  await screen.getByRole('group', /^Name/).press('ArrowLeft');
  await screen.getByRole('button', 'Keep this map').tap();
  await expect.poll(moved).not.toBe(before);

  await screen.getByRole('button', 'Show the map').tap();
  await screen.getByRole('button', 'Put the boxes back where the built-in design has them').tap();
  await screen.getByRole('button', 'Keep this map').tap();
  await expect(screen.getByRole('button', 'Show the map')).toBeVisible();
});

test('an open page is offered a newer version, and never made to take it', async ({ app, screen, browser }) => {
  let build = 'abc1234';
  await browser.route('**/version.json', (route) => route.fulfill({ json: { build } }));
  await open({ app, screen });
  await expect(screen.getByText('A new version of the ID Maker is ready.')).toBeVisible({ timeout: 10_000 });
  await screen.getByRole('button', 'Later').tap();
  await expect(screen.getByText('A new version of the ID Maker is ready.')).toBeHidden();

  await browser.reload();
  await expect(screen.getByText('A new version of the ID Maker is ready.')).toBeVisible({ timeout: 10_000 });
  build = String(await browser.evaluate("document.querySelector('meta[name=build]').content"));
  await browser.evaluate("document.documentElement.dataset.before = 'yes'");
  await screen.getByRole('button', 'Update and restart').tap();
  await expect.poll(() => browser.evaluate("document.documentElement.dataset.before ?? 'opened again'")).toBe('opened again');
});
