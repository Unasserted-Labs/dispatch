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
  await page.getByRole('heading', { name: 'Inbox', exact: true }).waitFor();
  assert.equal(new URL(page.url()).hash, '', 'Pairing token must be removed from the URL.');
  const dialog = () => page.getByRole('dialog');
  const navigate = async name => {
    await page.getByRole('button', { name: new RegExp(`^${name}(?:\\s*\\d+)?$`) }).click();
    await page.getByRole('heading', { name, exact: true }).waitFor();
  };
  const api = async (route, body) => {
    const response = await context.request.fetch(`${origin}${route}`, { method: body === undefined ? 'GET' : 'POST',
      headers: { 'X-Dispatch-UI': '1', Origin: origin }, ...(body === undefined ? {} : { data: body }) });
    assert.ok(response.ok(), `${route}: ${response.status()} ${await response.text()}`);
    return response.json();
  };
  const current = async () => {
    const id = await page.getByLabel('Workspace', { exact: true }).inputValue();
    return api('/api/action', { workspaceId: id, operation: 'snapshot', input: {} });
  };

  await page.getByRole('button', { name: 'New workspace', exact: true }).click();
  await dialog().getByLabel('Workspace name', { exact: true }).fill('Browser verification');
  await dialog().getByRole('button', { name: 'Create workspace', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).name === 'Browser verification', 'New workspace was not selected.');
  await navigate('Contacts');
  await page.getByRole('button', { name: 'Add contact', exact: true }).click();
  await dialog().getByLabel('Name', { exact: true }).fill('Mira Test');
  await dialog().getByLabel('Email', { exact: true }).fill('mira@example.invalid');
  await dialog().getByLabel('Region', { exact: true }).fill('Japan');
  await dialog().getByLabel('Tags', { exact: true }).fill('creator');
  await dialog().getByLabel('Genres / interests', { exact: true }).fill('roguelite');
  await dialog().getByLabel('Contact basis', { exact: true }).selectOption('Invited');
  await dialog().getByLabel('Basis note', { exact: true }).fill('Test fixture: a published invitation to submit relevant games.');
  await dialog().getByRole('button', { name: 'Create contact', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).contacts.length === 1, 'Contact did not persist.');
  await navigate('Groups');
  await page.getByRole('button', { name: 'New group', exact: true }).click();
  await dialog().getByLabel('Group name', { exact: true }).fill('Creators');
  await dialog().getByLabel('Required tags', { exact: true }).fill('creator');
  await dialog().getByRole('button', { name: 'Save group', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await navigate('Campaigns');
  await page.getByRole('button', { name: 'New campaign', exact: true }).click();
  await dialog().getByLabel('Campaign name', { exact: true }).fill('Winter launch');
  await dialog().getByLabel('Subject template', { exact: true }).fill('An invitation for {{name}}');
  await dialog().getByLabel('Message template', { exact: true }).fill('Hi {{name}},\n\nWould you like to try our new game?');
  await dialog().getByRole('button', { name: 'Create campaign', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });

  // Additional workflow assertions below intentionally exercise the same real
  // application commands as the UI, never mocked fetch responses.
  await completeCampaignFlow({ page, dialog, navigate, api, current, until });

  await navigate('Inbox');
  await page.screenshot({ path: path.join(output, 'inbox-desktop.png'), fullPage: true });
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole('button', { name: 'Open navigation', exact: true }).click();
  await navigate('Contacts');
  await page.screenshot({ path: path.join(output, 'contacts-mobile.png'), fullPage: true });
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1), 'Mobile viewport must not overflow horizontally.');
  assert.deepEqual(errors, [], 'Browser must not throw JavaScript exceptions.');
  console.log('PASS: real browser pairing, workspaces, contacts, groups, campaign review/release, inbox replies, and responsive layout.');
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

async function completeCampaignFlow({ page, dialog, navigate, current, until }) {
  // The UI labels are finalized alongside the campaign and inbox views.
  await page.getByRole('button', { name: 'Prepare drafts', exact: true }).click();
  await until(async () => (await current()).drafts.length === 1, 'Campaign did not prepare a draft.');
  await navigate('Approvals');
  await page.getByRole('button', { name: 'Approve draft', exact: true }).click();
  await until(async () => (await current()).drafts[0].state === 'Approved', 'Draft was not approved.');
  assert.equal((await current()).deliveries.length, 0, 'Approval must not send.');
  await page.getByRole('button', { name: 'Approved & held', exact: true }).click();
  await page.getByRole('button', { name: 'Edit draft', exact: true }).click();
  await dialog().getByLabel('Message', { exact: true }).fill('Hi Mira Test,\n\nWould you like to try our new game? I can share a preview.');
  await dialog().getByRole('button', { name: 'Save draft', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  const edited = (await current()).drafts[0];
  assert.equal(edited.state, 'Draft', 'Editing must revoke approval.');
  assert.equal(edited.approvedHash, null);
  await page.getByRole('button', { name: 'Needs review', exact: true }).click();
  await page.getByRole('button', { name: 'Approve draft', exact: true }).click();
  await until(async () => (await current()).drafts[0].state === 'Approved', 'Edited draft was not approved.');
  await navigate('Campaigns');
  await page.getByRole('button', { name: 'Fire campaign', exact: true }).click();
  await dialog().getByRole('button', { name: 'Release to capture', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).drafts[0].state === 'Captured', 'Released message was not captured.');
  const state = await current();
  assert.equal(state.messages.filter(m => m.direction === 'Outbound').length, 1);
  await navigate('Inbox');
  await page.getByRole('button', { name: 'Test incoming', exact: true }).click();
  await dialog().getByLabel('From', { exact: true }).fill('mira@example.invalid');
  await dialog().getByLabel('Subject', { exact: true }).fill('Re: An invitation for Mira Test');
  await dialog().getByLabel('Message', { exact: true }).fill('Thank you! When is the launch?');
  await dialog().getByRole('button', { name: 'Simulate incoming', exact: true }).click();
  await dialog().waitFor({ state: 'hidden' });
  await until(async () => (await current()).drafts.some(d => d.origin === 'Demo template'), 'Inbox worker did not prepare a reply.');
  const after = await current();
  assert.equal(after.messages.filter(m => m.direction === 'Outbound').length, 1, 'Automatic reply drafting must not send.');
  assert.equal(after.drafts.find(d => d.origin === 'Demo template').state, 'Draft');
}
