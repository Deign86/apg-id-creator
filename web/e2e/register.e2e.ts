import { beforeEach, test } from '@e2e-dev/web';
import { expect } from 'e2e';
import { HR, JUAN, issuedElsewhere, makeCard, offline, open, register, signIn, startAgain } from './support/id-maker.ts';
import type { Fixtures } from './support/id-maker.ts';

// Issued IDs: signing in to the shared register, and what is done with an ID that was issued.

const MARIA = { id: 'APG-2026-101', year: 2026, seq: 101, name: 'Maria L. Santos', title: 'HR Associate', issuedAt: '2026-11-02T02:00:00Z' };

beforeEach(startAgain);

test('a wrong password is refused, and a right one is asked for once', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await screen.getByRole('button', /^Issued IDs/).tap();
  await screen.getByLabel('Email').fill(HR.email);
  await screen.getByLabel('Password').fill('not it');
  await screen.getByRole('button', 'Sign in', { exact: true }).tap();
  await expect(screen.getByRole('status').filter({ hasText: /password/i })).toBeVisible();
  // A password box is not for a test to read, but that it was emptied is.
  expect(await browser.evaluate("document.getElementById('password').value")).toBe('');

  await screen.getByLabel('Password').fill(HR.password);
  await screen.getByRole('button', 'Sign in', { exact: true }).tap();
  await expect(screen.getByText(`Signed in as ${HR.email}.`, { exact: true })).toBeVisible();

  await browser.reload();
  await screen.getByRole('button', /^Issued IDs/).tap();
  await expect(screen.getByText(`Signed in as ${HR.email}.`, { exact: true })).toBeVisible();
  // What is kept on this device says neither the password nor the pass that stands for it.
  const kept = String(await browser.evaluate('JSON.stringify({ ...localStorage })'));
  expect(kept).not.toContain(HR.password);
  expect(kept).not.toMatch(/refresh-?token/i);
});

test('a card saved with no network is kept, and written to the register the next time', async ({ app, screen, browser }) => {
  await open({ app, screen });
  await signIn(screen);
  await offline(app, true);
  await makeCard({ screen, browser }, JUAN);
  await browser.waitForDownload(() => screen.getByRole('button', 'Save the PDF').tap(), { timeout: 30_000 });
  await expect(screen.getByRole('alert').filter({ hasText: /register/ })).toBeVisible({ timeout: 30_000 });
  expect(await register(app)).toEqual([]);

  await offline(app, false);
  await open({ app, screen });
  await expect.poll(async () => (await register(app)).map((e) => e.id), { timeout: 15_000 }).toEqual(['APG-2026-124']);
});

/** Juan's card, made and saved on this device, and Issued IDs opened with it showing. */
async function juanIsIssued(fixtures: Fixtures): Promise<void> {
  const { screen, browser } = fixtures;
  await open(fixtures);
  await signIn(screen);
  await makeCard(fixtures, JUAN);
  await browser.waitForDownload(() => screen.getByRole('button', 'Save the PDF').tap(), { timeout: 30_000 });
  await screen.getByRole('button', /^Issued IDs/).tap();
  await screen.getByRole('button', /^APG-2026-124, Juan S\. Dela Cruz/).tap();
  await screen.getByRole('region', 'APG-2026-124').waitFor();
}

test('an ID issued on another computer is found by part of its name', async ({ app, screen }) => {
  await issuedElsewhere(app, MARIA);
  await issuedElsewhere(app, { ...MARIA, id: 'APG-2026-102', seq: 102, name: 'Ana R. Cruz' });
  await open({ app, screen });
  await signIn(screen);
  await screen.getByRole('button', /^Issued IDs/).tap();
  await expect(screen.getByRole('button', /Maria L\. Santos/)).toBeVisible();
  await screen.getByLabel('Find an ID by name or number').fill('ana');
  await expect(screen.getByRole('button', /Ana R\. Cruz/)).toBeVisible();
  await expect(screen.getByRole('button', /Maria L\. Santos/)).toHaveCount(0);
});

test('an issued ID is corrected, then removed', async ({ app, screen, browser }) => {
  await juanIsIssued({ app, screen, browser });
  const card = screen.getByRole('region', 'APG-2026-124');
  await card.getByRole('button', 'Edit', { exact: true }).tap();
  await card.getByLabel('Last name').fill('Reyes');
  await card.getByRole('button', 'Save changes').tap();
  await expect.poll(async () => (await register(app))[0]?.name).toBe('Juan S. Reyes');
  await expect(card).toContainText('What was changed');

  await card.getByRole('button', 'Remove', { exact: true }).tap();
  const asked = screen.getByRole('alertdialog');
  await expect(asked).toContainText('This cannot be undone');
  await asked.getByRole('button', 'Cancel').tap();
  expect(await register(app)).toHaveLength(1);
  await card.getByRole('button', 'Remove', { exact: true }).tap();
  await asked.getByRole('button', /^Remove/).tap();
  await expect(screen.getByText('Removed. APG-2026-124 is free again.')).toBeVisible();
  expect(await register(app)).toEqual([]);
});

test('an issued ID is printed again with its details filled in, and keeps its number', async ({ app, screen, browser }) => {
  await juanIsIssued({ app, screen, browser });
  await screen.getByRole('button', 'Print again').tap();
  await expect(screen.getByRole('heading', 'ID holder’s photo')).toBeVisible();
  await expect(screen.getByRole('status').filter({ hasText: 'Printing APG-2026-124 again, for Juan S. Dela Cruz.' })).toBeVisible();
  await screen.getByRole('button', /^Name\./).tap();
  await expect(screen.getByLabel('Last name')).toHaveValue('Dela Cruz');
  await expect(screen.getByLabel('First name')).toHaveValue('Juan');
});

test('the list is saved as CSV, and brought in on another device', async ({ app, screen, browser }) => {
  await juanIsIssued({ app, screen, browser });
  const list = await browser.waitForDownload(() => screen.getByRole('button', 'Save the list as CSV').tap());
  expect(list.suggestedFilename).toMatch(/\.csv$/);

  await browser.evaluate('localStorage.clear()');
  await open({ app, screen });
  await screen.getByRole('button', /^Issued IDs/).tap();
  await expect(screen.getByText(/^No cards issued yet/)).toBeVisible();
  await screen.getByLabel('Choose a saved list of issued IDs').setInputFiles(list.absolutePath);
  await expect(screen.getByRole('button', /^APG-2026-124, Juan S\. Dela Cruz/)).toBeVisible();
});
