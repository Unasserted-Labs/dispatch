import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, mkdir, rm } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '../..');
const output = path.join(here, 'test-results');
await mkdir(output, { recursive: true });
const data = await mkdtemp(path.join(os.tmpdir(), 'dispatch-browser-'));
const port = await new Promise((resolve, reject) => {
  const socket = net.createServer();
  socket.on('error', reject);
  socket.listen(0, '127.0.0.1', () => { const port = socket.address().port; socket.close(() => resolve(port)); });
});
const origin = `http://127.0.0.1:${port}`;
// Use a new workspace and explicitly disable every external side effect.
const environment = Object.fromEntries(Object.entries(process.env).filter(([key]) => !/^(Mail[:_]|OpenAI[:_]|OPENAI_API_KEY$|Dispatch[:_]|ASPNETCORE_ENVIRONMENT$|DOTNET_ENVIRONMENT$)/i.test(key)));
Object.assign(environment, { ASPNETCORE_ENVIRONMENT: 'Production', DOTNET_ENVIRONMENT: 'Production',
  Dispatch__DataDirectory: data, Dispatch__Port: String(port), Dispatch__UiOrigin: origin,
  Mail__LiveSendingEnabled: 'false', Mail__ReceiveEnabled: 'false', OPENAI_API_KEY: '', OpenAI__ApiKey: '' });
const dll = path.resolve(root, process.env.DISPATCH_TEST_DLL || 'src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll');
assert.ok(existsSync(dll), 'Build the API with -p:DispatchEmbedUi=true before browser tests.');
const server = spawn(process.env.DOTNET_HOST_PATH || 'dotnet', [dll, '--no-browser'], { cwd: root, env: environment, stdio: ['ignore', 'pipe', 'pipe'] });
let log = ''; let launchError;
server.on('error', error => { launchError = error; });
server.stdout.on('data', data => { log = (log + data).slice(-12000); });
server.stderr.on('data', data => { log = (log + data).slice(-12000); });
const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
async function until(check, message, timeout = 30000) {
  const end = Date.now() + timeout;
  while (Date.now() < end) { if (await check()) return; await delay(150); }
  throw new Error(message);
}
let browser, context, page;
try {
  await until(async () => {
    if (launchError) throw launchError;
    if (server.exitCode !== null) throw new Error(`API exited: ${log}`);
    try { return (await fetch(`${origin}/health`)).ok; } catch { return false; }
  }, 'API did not become ready.');
  const launch = (await readFile(path.join(data, 'owner-launch.txt'), 'utf8')).trim();
  browser = await chromium.launch({ headless: true, ...(process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE } : {}) });
  context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
  await context.tracing.start({ screenshots: true, snapshots: true });
  page = await context.newPage();
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.goto(launch);
  await page.getByRole('heading', { name: 'Overview', exact: true, level: 1 }).waitFor();
  assert.equal(new URL(page.url()).hash, '', 'Pairing token must be removed from the URL.');
  const dialog = () => page.getByRole('dialog').last();
  const navigate = async name => {
    if (name === 'Analytics') {
      await navigate('Overview');
      await page.getByRole('button', { name, exact: true }).click();
    } else {
      const menu = page.getByRole('button', { name: 'Open navigation', exact: true });
      if (await menu.isVisible()) await menu.click();
      await page.getByRole('navigation', { name: 'Workspace view', exact: true }).getByRole('button', { name, exact: true }).click();
    }
    await page.getByRole('heading', { name, exact: true, level: 1 }).waitFor();
  };
  const api = async (route, body, method = body === undefined ? 'GET' : 'POST') => {
    const response = await context.request.fetch(`${origin}${route}`, { method,
      headers: { 'X-Dispatch-UI': '1', Origin: origin }, ...(body === undefined ? {} : { data: body }) });
    assert.ok(response.ok(), `${route}: ${response.status()} ${await response.text()}`);
    return response.json();
  };
  let workspaceId = (await api('/api/workspaces'))[0].id;
  const command = (operation, input = {}) => api('/api/action', { workspaceId, operation, input });
  const current = () => command('snapshot');
  const refresh = () => page.getByRole('button', { name: 'Refresh workspace', exact: true }).click();

  // ATLAS shell behavior: keyboard and pointer resize, collapse persistence,
  // workspace manager, actual folder hierarchy, and shared settings controls.
  const resize = page.getByRole('separator', { name: 'Resize navigation', exact: true });
  const initialWidth = Number(await resize.getAttribute('aria-valuenow'));
  await resize.focus();
  await page.keyboard.press('ArrowRight');
  await until(async () => Number(await resize.getAttribute('aria-valuenow')) === initialWidth + 20, 'Keyboard sidebar resize failed.');
  const grip = await resize.boundingBox();
  await page.mouse.move(grip.x + grip.width / 2, grip.y + grip.height / 2);
  await page.mouse.down();
  await page.mouse.move(grip.x + grip.width / 2 + 30, grip.y + grip.height / 2, { steps: 3 });
  await page.mouse.up();
  assert.equal(Number(await resize.getAttribute('aria-valuenow')), initialWidth + 50);
  await page.getByRole('button', { name: 'Collapse navigation', exact: true }).click();
  await page.reload();
  await page.getByRole('button', { name: 'Expand navigation', exact: true }).click();
  assert.equal(Number(await resize.getAttribute('aria-valuenow')), initialWidth + 50, 'Sidebar width must survive reload.');
  await resize.focus(); await page.keyboard.press('Enter');

  await page.getByRole('button', { name: 'Switch workspace', exact: true }).click();
  await dialog().getByRole('button', { name: 'New workspace', exact: true }).click();
  await dialog().getByLabel('Workspace name', { exact: true }).fill('Browser verification');
  await dialog().getByRole('button', { name: 'Create workspace', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  workspaceId = (await api('/api/workspaces')).find(w => w.name === 'Browser verification').id;
  await until(async () => (await page.getByRole('button', { name: 'Switch workspace', exact: true }).innerText()).includes('Browser verification'), 'New workspace was not selected.');
  await navigate('Campaigns');
  await page.getByRole('button', { name: 'New folder', exact: true }).click();
  await dialog().getByLabel('Folder name', { exact: true }).fill('Game launches');
  await dialog().getByRole('button', { name: 'Save folder', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).folders.length === 1, 'Folder did not persist.');
  await page.getByRole('button', { name: 'Actions for folder Game launches', exact: true }).click();
  await page.getByRole('menuitem', { name: 'New subfolder', exact: true }).click();
  await dialog().getByLabel('Folder name', { exact: true }).fill('Winter');
  await dialog().getByRole('button', { name: 'Save folder', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  const folders = (await current()).folders;
  assert.equal(folders.find(f => f.name === 'Winter').parentId, folders.find(f => f.name === 'Game launches').id);
  await page.getByRole('button', { name: 'Collapse folder Game launches', exact: true }).click();
  assert.equal(await page.getByRole('button', { name: 'Open folder: Winter', exact: true }).count(), 0);
  await page.getByRole('button', { name: 'Expand folder Game launches', exact: true }).click();

  await navigate('Contacts');
  await page.getByRole('button', { name: 'Add contact', exact: true }).first().click();
  await dialog().getByLabel('Name', { exact: true }).fill('Mira Test');
  await dialog().getByLabel('Email', { exact: true }).fill('mira@example.invalid');
  await dialog().getByLabel('Language', { exact: true }).fill('ja');
  await dialog().getByLabel('Region', { exact: true }).fill('Japan');
  await dialog().getByLabel('Tags', { exact: true }).fill('creator, YouTube, puzzle');
  await dialog().getByLabel('Research summary', { exact: true }).fill('Covers independent puzzle games. Public professional address; submission policy not stated.');
  await dialog().getByLabel('Source links', { exact: true }).fill('https://example.invalid/mira/contact');
  await dialog().getByLabel('Relationship notes', { exact: true }).fill('English review copy: Would you like to try our game?');
  await dialog().getByRole('button', { name: 'Create contact', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).contacts.length === 1, 'Contact did not persist.');
  const contact = (await current()).contacts[0];
  assert.equal(contact.outreachAuthorization, 'Unreviewed');
  // A correction on the profile is an individual owner decision.
  for (const status of ['Invalid', 'Unverified']) {
    await page.locator('.contact-inspector').getByRole('button', { name: 'Review contact', exact: true }).click();
    await dialog().getByLabel('Address verification', { exact: true }).selectOption(status);
    await dialog().getByRole('button', { name: 'Save review', exact: true }).click();
    await dialog().waitFor({ state: 'hidden' });
    assert.equal((await current()).contacts[0].addressStatus, status);
  }
  await page.getByRole('button', { name: 'Add channel', exact: true }).click();
  await dialog().getByLabel('Platform', { exact: true }).fill('YouTube');
  await dialog().getByLabel('Channel URL', { exact: true }).fill('https://example.invalid/mira/channel');
  await dialog().getByRole('button', { name: 'Save evidence', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  assert.equal((await current()).creatorChannels[0].contactId, contact.id);
  await page.locator('.outreach-channel summary').click();
  await page.getByRole('button', { name: 'Add content sample' }).click();
  await dialog().getByLabel('Content title').fill('Puzzle review');
  await dialog().getByLabel('Content URL').fill('https://example.invalid/mira/sample');
  await dialog().getByLabel('View count').fill('1234');
  await dialog().getByLabel('Published').fill('2026-12-10');
  await dialog().getByRole('button', { name: 'Save evidence' }).click();
  await dialog().waitFor({ state: 'hidden' });
  await page.getByRole('link', { name: 'Puzzle review' }).waitFor();
  await page.getByLabel('Filter language', { exact: true }).selectOption('ja');
  await page.getByLabel('Filter region', { exact: true }).selectOption('Japan');
  await page.getByLabel('Add tag filter', { exact: true }).selectOption('creator');
  await page.getByLabel('Select Mira Test', { exact: true }).check();
  await page.locator('.selection-bar').getByRole('button', { name: 'Add to campaign', exact: true }).click();
  await completeCampaignFlow({ page, dialog, navigate, api, command, current, refresh, until, contact });

  // Read-only inspection across pages must leave the workspace and the queue unchanged.
  const beforeInspection = await current();
  await navigate('Overview');
  await page.getByText('1 local capture excluded from submissions.', { exact: true }).waitFor();
  await page.screenshot({ path: path.join(output, 'overview.png') });
  await page.keyboard.press('Control+k');
  const find = dialog().getByRole('combobox');
  await find.fill('creator22@example.invalid');
  await find.press('Enter');
  await page.locator('.contact-inspector[aria-label="Creator 22"]').waitFor();
  await page.locator('.contact-inspector').getByRole('button', { name: 'Campaigns & decisions' }).click();
  await page.screenshot({ path: path.join(output, 'contact-inspector.png') });
  await navigate('Activity');
  await page.getByLabel('Activity type').selectOption('Mail');
  await page.getByLabel('Search activity').fill('local capture');
  await page.locator('.event-list summary').first().click();
  await page.locator('.event-details button').first().click();
  await page.getByRole('heading', { name: 'Inbox', level: 1 }).waitFor();
  assert.equal((await current()).revision, beforeInspection.revision, 'Inspection should be read only');
  await navigate('Products');
  await page.getByRole('button', { name: 'Add product', exact: true }).click();
  await dialog().getByLabel('Product name', { exact: true }).fill('Paper Harbor');
  await dialog().getByLabel('Store URL', { exact: true }).fill('https://example.invalid/game');
  await dialog().getByLabel('Product facts', { exact: true }).fill('Route boats through a harbor.');
  await dialog().getByLabel('Approve this revision for outreach').check();
  await dialog().getByRole('button', { name: 'Save product' }).click();
  await dialog().waitFor({ state: 'hidden' });
  const product = (await current()).products[0];
  assert.ok(product.approved);
  await page.screenshot({ path: path.join(output, 'products.png'), fullPage: true });
  await navigate('Campaigns');
  await page.getByText('Product and creator fit', { exact: true }).click();
  await page.getByLabel('Linked product').selectOption(product.id);
  await until(async () => (await current()).campaigns.some(c => c.productId === product.id), 'Product assignment did not persist.');
  await page.getByRole('button', { name: 'Analytics', exact: true }).click();
  await page.getByRole('heading', { name: 'Analytics', level: 1 }).waitFor();
  assert.equal(await page.getByLabel('Report campaign').inputValue(), (await current()).campaigns.find(c => c.productId === product.id).id);
  await navigate('Analytics');
  await page.getByText('Attributed wishlists', { exact: true }).waitFor();
  await page.getByLabel('Report campaign').selectOption((await current()).campaigns.find(c => c.productId === product.id).id);
  await page.getByRole('button', { name: 'Enter wishlist total' }).click();
  await dialog().getByLabel('Report date').fill('2026-12-17');
  await dialog().getByLabel('Wishlist count').fill('23');
  await dialog().getByRole('button', { name: 'Save total' }).click();
  await dialog().waitFor({ state: 'hidden' });
  await page.locator('.outreach-totals').getByText('23', { exact: true }).waitFor();
  await page.getByRole('button', { name: 'Record coverage' }).click();
  await dialog().getByLabel('Creator', { exact: true }).selectOption({ index: 1 });
  await dialog().getByLabel('Title').fill('Puzzle review');
  await dialog().getByLabel('Source URL').fill('https://example.invalid/creator/review');
  await dialog().getByLabel('Views').fill('879');
  await dialog().getByRole('button', { name: 'Verify coverage' }).click();
  await dialog().waitFor({ state: 'hidden' });
  await page.locator('.outreach-totals').getByText('879', { exact: true }).waitFor();
  await page.screenshot({ path: path.join(output, 'analytics.png'), fullPage: true });
  await page.getByRole('button', { name: 'Settings', exact: true }).click();
  await dialog().getByRole('button', { name: 'AI & mailbox' }).click();
  await dialog().getByRole('button', { name: 'Test connection' }).click();
  await dialog().getByText(/Configure both mail hosts/).waitFor();
  const field = name => dialog().getByLabel(name, { exact: true });
  await field('Sender email').fill('press@example.invalid');
  await field('Mailbox username').fill('studio');
  await field('SMTP host').fill('smtp.example.invalid');
  await field('IMAP host').fill('imap.example.invalid');
  await field('Mailbox password').fill('synthetic-mail-secret');
  await dialog().getByRole('button', { name: 'Save provider & mailbox' }).click();
  await until(async () => (await api('/api/settings')).passwordConfigured, 'Mailbox settings were not saved');
  await until(async () => await field('Mailbox password').inputValue() === '', 'Password should clear after save');
  const profile = await api('/api/settings');
  assert.equal(profile.mailbox.smtpHost, 'smtp.example.invalid');
  assert.ok(!profile.mailbox.liveSending && !profile.mailbox.receiveEnabled);
  assert.ok(!JSON.stringify(profile).includes('synthetic-mail-secret'));
  await field('SMTP host').scrollIntoViewIfNeeded();
  await page.screenshot({ path: path.join(output, 'mailbox-settings.png'), fullPage: true });
  await dialog().getByRole('button', { name: 'Agent connections', exact: true }).click();
  await dialog().getByRole('button', { name: 'New connection', exact: true }).click();
  await until(async () => (await page.getByRole('dialog').count()) === 2, 'Nested connection dialog did not open.');
  await page.keyboard.press('Escape');
  await until(async () => (await page.getByRole('dialog').count()) === 1, 'Escape must close only the top modal.');
  await until(async () => page.getByRole('button', { name: 'New connection', exact: true }).evaluate(element => element === document.activeElement), 'Closing the nested modal must restore focus to its opener.');
  await dialog().getByRole('button', { name: 'New connection' }).click();
  await dialog().getByLabel('Connection name').fill('Temporary read-only test');
  await dialog().getByLabel('Allow preparation').uncheck();
  await dialog().getByRole('button', { name: 'Create connection' }).click();
  await dialog().getByLabel('Local MCP client').waitFor();
  const config = dialog().locator('.agent-configuration');
  assert.ok((await config.innerText()).includes('[mcp_servers.dispatch.env]'));
  await dialog().getByLabel('Local MCP client').selectOption('json');
  assert.equal(JSON.parse(await config.innerText()).mcpServers.dispatch.env.DISPATCH_URL, origin);
  await dialog().getByRole('button', { name: 'Done', exact: true }).click();
  await dialog().getByRole('button', { name: 'Appearance', exact: true }).click();
  await dialog().getByRole('button', { name: /^Dark(?:\s|$)/ }).click();
  assert.equal(await page.locator('html').getAttribute('data-theme'), 'dark');
  await page.screenshot({ path: path.join(output, 'settings-dark.png'), fullPage: true });
  await dialog().getByRole('button', { name: /^System(?:\s|$)/ }).click();
  await page.emulateMedia({ colorScheme: 'light' });
  await until(async () => (await page.locator('html').getAttribute('data-theme')) === 'light', 'System light theme did not apply.');
  await page.emulateMedia({ colorScheme: 'dark' });
  await until(async () => (await page.locator('html').getAttribute('data-theme')) === 'dark', 'System theme did not follow an OS change.');
  await dialog().getByRole('button', { name: /^Light(?:\s|$)/ }).click();
  await dialog().getByRole('button', { name: 'Done', exact: true }).click();

  await navigate('Inbox');
  await page.screenshot({ path: path.join(output, 'inbox-desktop.png'), fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole('button', { name: 'Open navigation', exact: true }).click();
  await page.getByRole('button', { name: 'Close navigation', exact: true }).focus();
  await page.keyboard.press('Space');
  await navigate('Contacts');
  assert.ok(await page.locator('.workflow-contacts-table .contact-cell').filter({ hasText: 'Mira Test' }).isVisible(), 'Contact identity must remain visible on phones.');
  await page.screenshot({ path: path.join(output, 'contacts-mobile.png'), fullPage: true });
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1), 'Mobile viewport must not overflow horizontally.');
  assert.deepEqual(errors, [], 'Browser must not throw JavaScript exceptions.');
  console.log('PASS: Shell, contacts and evidence, products, campaign review and release, analytics, mail setup and replies, MCP configuration, mobile layout.');
} catch (error) {
  if (page) await page.screenshot({ path: path.join(output, 'failure.png'), fullPage: true }).catch(() => {});
  console.error(error);
  process.exitCode = 1;
} finally {
  if (context) await context.tracing.stop({ path: path.join(output, 'trace.zip') }).catch(() => {});
  if (browser) await browser.close();
  if (server.exitCode === null) {
    server.kill();
    await Promise.race([new Promise(resolve => server.once('exit', resolve)), delay(4000)]);
    if (server.exitCode === null) server.kill('SIGKILL');
  }
  await rm(data, { recursive: true, force: true, maxRetries: 4, retryDelay: 150 });
}

async function completeCampaignFlow({ page, dialog, navigate, command, current, refresh, until, contact }) {
  await dialog().getByLabel('Choose campaign', { exact: true }).selectOption('new');
  await dialog().getByLabel('New campaign name', { exact: true }).fill('Winter launch');
  await dialog().getByRole('button', { name: 'Add contacts', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await page.getByRole('heading', { name: 'Winter launch', exact: true }).waitFor();
  let state = await current();
  const campaignId = state.campaigns[0].id;
  assert.deepEqual(state.campaigns[0].contactIds, [contact.id]);
  assert.equal(state.savedFilters.length, 0, 'Campaigns must not require a saved filter.');
  assert.equal(state.drafts.length, 0);
  await page.getByRole('tab', { name: /^Review/ }).click();
  await page.getByRole('button', { name: 'Write campaign draft', exact: true }).click();
  await dialog().getByLabel('Subject', { exact: true }).fill('First topic');
  await dialog().getByLabel('Message', { exact: true }).fill('Initial outreach');
  await dialog().getByRole('button', { name: 'Save draft', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  assert.equal((await current()).drafts[0].campaignId, campaignId);
  await page.getByRole('tab', { name: /^Overview/ }).click();
  await page.getByRole('button', { name: 'Prepare missing drafts', exact: true }).click();
  await until(async () => (await current()).drafts.length === 1, 'Unreviewed member must receive a draft.');
  await page.getByRole('tab', { name: /^Review/ }).click();
  await page.getByLabel('Message subject', { exact: true }).fill('Mira, an invitation to our game');
  await page.getByLabel('Message body', { exact: true }).fill('Miraさん、ゲームを試してみませんか？ This personalized invitation is for your review.');
  await page.getByRole('button', { name: 'Save draft', exact: true }).click();
  await until(async () => (await current()).drafts[0].body.includes('Miraさん'), 'Draft was not saved before contact authorization.');
  state = await current();
  assert.equal(state.contacts[0].outreachAuthorization, 'Unreviewed');
  assert.equal(state.drafts[0].state, 'Draft');
  assert.equal(state.deliveries.length, 0);

  // Background agent edits must not erase a person's unsaved work or let them
  // approve an older version. Reloading is an explicit, visible choice.
  const unsavedBody = 'Unsaved browser edit that must survive a workspace refresh.';
  const agentBody = 'Miraさん、ゲームを試してみませんか？ Updated personalized invitation from the agent.';
  await page.getByLabel('Message body', { exact: true }).fill(unsavedBody);
  await command('save_draft', { id: state.drafts[0].id, version: state.drafts[0].version, body: agentBody });
  await refresh();
  await page.getByRole('button', { name: 'Reload latest draft', exact: true }).waitFor();
  assert.equal(await page.getByLabel('Message body', { exact: true }).inputValue(), unsavedBody);
  assert.equal(await page.getByRole('button', { name: 'Save draft', exact: true }).isDisabled(), true);
  assert.equal(await page.getByRole('button', { name: 'Approve & next', exact: true }).isDisabled(), true);
  await page.getByRole('button', { name: 'Reload latest draft', exact: true }).click();
  assert.equal(await page.getByLabel('Message body', { exact: true }).inputValue(), agentBody);
  assert.equal(await page.getByRole('button', { name: 'Save draft', exact: true }).isDisabled(), false);

  const unsavedReview = 'Unsaved owner evidence review retained while agent research updates.';
  await page.getByLabel('Review note', { exact: true }).fill(unsavedReview);
  state = await current();
  await command('upsert_contact', { id: contact.id, version: state.contacts[0].version,
    summary: 'Updated creator research. Public professional address; submission policy not stated.' });
  await refresh();
  await page.getByRole('button', { name: 'Reload latest contact review', exact: true }).waitFor();
  assert.equal(await page.getByLabel('Review note', { exact: true }).inputValue(), unsavedReview);
  assert.equal(await page.getByRole('button', { name: 'Save contact decision', exact: true }).isDisabled(), true);
  await page.getByRole('button', { name: 'Reload latest contact review', exact: true }).click();
  assert.equal(await page.getByLabel('Review note', { exact: true }).inputValue(), '');

  await page.getByLabel('Address verification', { exact: true }).selectOption('Verified');
  await page.getByLabel('Recipient submission preference', { exact: true }).selectOption('Unknown');
  await page.getByLabel('Source 1 evidence', { exact: true }).fill('Official professional address; game submission policy is unstated.');
  await page.getByLabel('Review note', { exact: true }).fill('Reviewed the official professional address and relevant coverage. Authorize this relevant invitation without claiming opt-in.');
  await page.getByLabel('Your outreach decision', { exact: true }).selectOption('Approved');
  await page.getByRole('button', { name: 'Save contact decision', exact: true }).click();
  await until(async () => (await current()).contacts[0].outreachAuthorization === 'Approved', 'Contact authorization did not persist.');
  assert.equal((await current()).drafts[0].state, 'Draft', 'Contact review must not approve the message.');
  assert.equal((await current()).contacts[0].contactBasis, 'Unknown', 'A professional address with no invitation must not become an opt-in.');
  await page.getByRole('button', { name: 'Approve & next', exact: true }).click();
  await until(async () => (await current()).drafts[0].state === 'Approved', 'Message approval failed.');
  state = await current();
  const hash = state.drafts[0].approvedHash;
  await command('upsert_contact', { id: contact.id, version: state.contacts[0].version,
    tags: ['creator', 'YouTube', 'puzzle', 'Tier A'],
    relationshipNotes: 'English review copy: Would you like to try our game? Additional organization note.' });
  state = await current();
  assert.equal(state.drafts[0].approvedHash, hash, 'Tags/relationship notes must preserve approval.');
  assert.equal(state.drafts[0].state, 'Approved');
  assert.equal(state.deliveries.length, 0, 'Approval alone must not send.');
  await refresh();

  await page.getByRole('button', { name: 'Actions for Winter launch', exact: true }).click();
  await page.getByRole('menuitem', { name: 'Move to folder', exact: true }).click();
  await dialog().getByLabel('Destination folder', { exact: true }).selectOption({ label: 'Winter' });
  await dialog().getByRole('button', { name: 'Move campaign', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  assert.equal((await current()).drafts[0].approvedHash, hash, 'Folder moves must preserve approval.');
  await page.getByRole('button', { name: 'Release approved messages', exact: true }).click();
  assert.ok((await dialog().innerText()).includes('Capture'), 'Delivery mode must be explicit before release.');
  await dialog().getByRole('button', { name: 'Release to capture', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).deliveries.some(d => d.state === 'Captured'), 'Released message was not captured.');
  await page.getByRole('tab', { name: /^Delivery/ }).click();
  await page.screenshot({ path: path.join(output, 'campaign-delivery.png'), fullPage: true });
  const outbound = (await current()).messages.find(m => m.direction === 'Outbound');
  await command('simulate_inbound', { from: contact.email, subject: 'Re: invitation', body: 'Thanks! What is the release date?',
    inReplyTo: outbound.messageId, messageId: 'browser-reply@example.invalid', externalId: 'browser-reply' });
  await until(async () => (await current()).drafts.some(d => d.origin === 'Demo template'), 'Incoming message did not prepare a reply.');
  await refresh(); await navigate('Inbox');
  await page.getByLabel('Message body', { exact: true }).fill('Thanks for your interest. I will share the confirmed date when it is ready.');
  await page.getByRole('button', { name: 'Save draft', exact: true }).click();
  await until(async () => (await current()).drafts.some(d => d.body.startsWith('Thanks for your interest.')), 'Inline reply edit did not persist.');
  await page.getByRole('button', { name: 'Approve message', exact: true }).click();
  await until(async () => (await current()).drafts.some(d => d.origin === 'Demo template' && d.state === 'Approved'), 'Inline reply approval failed.');
  assert.equal((await current()).deliveries.length, 1, 'Reply approval must not release a second message.');

  // Saved-filter input supports multiple comma-separated properties.
  await navigate('Contacts');
  await page.getByRole('button', { name: 'Save filter', exact: true }).click();
  await dialog().getByLabel('Filter name', { exact: true }).fill('Relevant creators');
  await dialog().getByLabel('All of these tags', { exact: true }).fill('creator, YouTube');
  await dialog().getByRole('button', { name: 'Save filter', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  assert.deepEqual((await current()).savedFilters.find(f => f.name === 'Relevant creators').tagsAll, ['creator', 'YouTube']);

  // Reproduce the reported detached-draft shape without using real recipients.
  // The contact/draft creation is an agent-style API fixture; attachment is UI.
  const contacts = await command('upsert_contacts', { items: Array.from({ length: 35 }, (_, i) => ({
    name: `Creator ${String(i + 1).padStart(2, '0')}`, email: `creator${i + 1}@example.invalid`,
    language: i < 26 ? 'ja' : 'en', tags: ['Creator', 'Fixture'],
    summary: `Researched fixture contact ${i + 1}`, sources: [`https://example.invalid/creator/${i + 1}`],
    relationshipNotes: i < 26 ? `English review copy ${i + 1}: Invitation for this creator.` : ''
  })) });
  const prepared = await command('create_drafts', { items: contacts.map((c, i) => ({ contactId: c.id,
    subject: `Personal invitation ${i + 1}`, body: `Unique personalized message ${i + 1} for ${c.name}.` })) });
  const bulk = await command('create_campaign', { name: 'International creator campaign', contactIds: contacts.slice(0, 6).map(c => c.id) });
  await refresh();
  await navigate('Campaigns');
  await page.getByRole('button', { name: 'Open campaign: International creator campaign', exact: true }).click();
  await page.getByText('Attach existing drafts', { exact: false }).first().click();
  // Select only this campaign's explicit fixture drafts; an approved direct reply
  // from the earlier workflow must never be silently reassigned.
  for (const d of prepared) await page.getByLabel(`Attach draft ${d.subject}`, { exact: true }).check();
  await page.getByRole('button', { name: 'Attach selected drafts', exact: true }).click();
  await until(async () => (await current()).drafts.filter(d => d.campaignId === bulk.id).length === 35, 'All existing drafts were not attached.');
  state = await current();
  const repaired = state.campaigns.find(c => c.id === bulk.id);
  const attached = state.drafts.filter(d => d.campaignId === bulk.id);
  assert.equal(repaired.contactIds.length, 35);
  assert.equal(attached.length, 35);
  assert.deepEqual(attached.map(d => [d.id, d.body, d.state, d.notBefore]), prepared.map(d => [d.id, d.body, 'Draft', null]));
  assert.equal(contacts.filter(c => c.relationshipNotes.startsWith('English review copy')).length, 26);
  assert.equal(state.deliveries.length, 1, 'Attachment must not approve, schedule or send anything.');
  const status = await command('get_campaign_status', { campaignId: bulk.id });
  assert.equal(status.recipients, 35); assert.equal(status.drafts.Draft, 35);
  assert.ok(status.blockers.some(b => b.code === 'owner_review_required' && b.count === 35));
  await page.getByText('35 candidates', { exact: true }).waitFor();
  await page.screenshot({ path: path.join(output, 'campaign-35-drafts.png'), fullPage: true });
  const findCreator = page.getByLabel('Search campaign creators', { exact: true });
  await findCreator.fill('Creator 22');
  await page.locator('.creator-row > summary').click();
  assert.ok((await page.locator('.creator-inspector').innerText()).includes('Unique personalized message 22'));
  await findCreator.fill('');
  await page.getByRole('button', { name: 'Review batch', exact: true }).click();
  await dialog().locator('.release-row summary').first().click();
  assert.equal(await dialog().locator('.release-row input:disabled').count(), 35);
  await page.screenshot({ path: path.join(output, 'review-batch.png'), fullPage: true });
  await page.keyboard.press('Escape');
  await dialog().waitFor({ state: 'hidden' });
  await page.getByRole('tab', { name: /^Review/ }).click();
  await page.screenshot({ path: path.join(output, 'campaign-unified-review.png'), fullPage: true });
  assert.ok((await page.locator('.review-evidence-pane').innerText()).includes('English review copy'), 'Legacy internal review notes must be visible with the message.');

  // A saved selection is a precise subset, even when contacts share tags.
  // Loading and resaving it must not silently broaden the intended audience.
  const subset = await command('save_filter', { name: 'Original selected recipients', contactIds: contacts.slice(0, 6).map(c => c.id) });
  await refresh(); await navigate('Contacts');
  await page.getByLabel('Saved contact filters', { exact: true }).selectOption(subset.id);
  await page.getByText('6 matching contacts', { exact: true }).waitFor();
  assert.equal(await page.getByLabel('Select Creator 01', { exact: true }).count(), 1);
  assert.equal(await page.getByLabel('Select Creator 07', { exact: true }).count(), 0);
  await page.getByRole('button', { name: 'Save filter', exact: true }).click();
  await dialog().getByRole('button', { name: 'Save filter', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  assert.deepEqual((await current()).savedFilters.find(f => f.id === subset.id).contactIds, contacts.slice(0, 6).map(c => c.id));
  await page.getByLabel('Saved contact filters', { exact: true }).selectOption('');
}
