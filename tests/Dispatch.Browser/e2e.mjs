import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtemp, readFile, mkdir, rm } from "node:fs/promises";
import { existsSync } from "node:fs";
import net from "node:net";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright";

const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, "../..");
const output = path.join(here, "test-results");
await mkdir(output, { recursive: true });
const data = await mkdtemp(path.join(os.tmpdir(), "dispatch-browser-"));
const port = await new Promise((resolve, reject) => {
  const socket = net.createServer();
  socket.on("error", reject);
  socket.listen(0, "127.0.0.1", () => {
    const port = socket.address().port;
    socket.close(() => resolve(port));
  });
});
const origin = `http://127.0.0.1:${port}`;
// Use a new workspace and explicitly disable every external side effect.
const environment = Object.fromEntries(
  Object.entries(process.env).filter(
    ([key]) =>
      !/^(Mail[:_]|OpenAI[:_]|OPENAI_API_KEY$|Dispatch[:_]|ASPNETCORE_ENVIRONMENT$|DOTNET_ENVIRONMENT$)/i.test(
        key,
      ),
  ),
);
Object.assign(environment, {
  ASPNETCORE_ENVIRONMENT: "Production",
  DOTNET_ENVIRONMENT: "Production",
  Dispatch__DataDirectory: data,
  Dispatch__Port: String(port),
  Dispatch__UiOrigin: origin,
  Mail__LiveSendingEnabled: "false",
  Mail__ReceiveEnabled: "false",
  OPENAI_API_KEY: "",
  OpenAI__ApiKey: "",
});
const dll = path.resolve(
  root,
  process.env.DISPATCH_TEST_DLL ||
    "src/Dispatch.Api/bin/Release/net10.0/Dispatch.Api.dll",
);
assert.ok(
  process.env.DISPATCH_EXECUTABLE || existsSync(dll),
  "Build the API with -p:DispatchEmbedUi=true before browser tests.",
);
const packaged = process.env.DISPATCH_EXECUTABLE;
const server = spawn(
  packaged
    ? path.resolve(root, packaged)
    : process.env.DOTNET_HOST_PATH || "dotnet",
  packaged ? ["--no-browser"] : [dll, "--no-browser"],
  { cwd: root, env: environment, stdio: ["ignore", "pipe", "pipe"] },
);
let log = "";
let launchError;
server.on("error", (error) => {
  launchError = error;
});
server.stdout.on("data", (data) => {
  log = (log + data).slice(-12000);
});
server.stderr.on("data", (data) => {
  log = (log + data).slice(-12000);
});
const delay = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
async function until(check, message, timeout = 30000) {
  const end = Date.now() + timeout;
  while (Date.now() < end) {
    if (await check()) return;
    await delay(150);
  }
  throw new Error(message);
}
let browser, context, page;
try {
  await until(async () => {
    if (launchError) throw launchError;
    if (server.exitCode !== null) throw new Error(`API exited: ${log}`);
    try {
      return (await fetch(`${origin}/health`)).ok;
    } catch {
      return false;
    }
  }, "API did not become ready.");
  const launch = (
    await readFile(
      path.join(data, "DispatchMailboxV1", "owner-launch.txt"),
      "utf8",
    )
  ).trim();
  browser = await chromium.launch({
    headless: true,
    ...(process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE
      ? { executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE }
      : {}),
  });
  context = await browser.newContext({
    viewport: { width: 1440, height: 1000 },
  });
  page = await context.newPage();
  const errors = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await page.goto(launch);
  await page.getByRole("heading", { name: "Inbox", exact: true }).waitFor();
  assert.equal(
    new URL(page.url()).hash,
    "",
    "Pairing token must be removed from the URL.",
  );
  const dialog = () => page.getByRole("dialog").last();
  const navigate = async (name) => {
    await page
      .getByRole("navigation", { name: "Mailbox", exact: true })
      .getByRole("button", { name, exact: true })
      .click();
    await page.getByRole("heading", { name, exact: true, level: 1 }).waitFor();
  };
  const api = async (
    route,
    body,
    method = body === undefined ? "GET" : "POST",
  ) => {
    const response = await context.request.fetch(`${origin}${route}`, {
      method,
      headers: { "X-Dispatch-UI": "1", Origin: origin },
      ...(body === undefined ? {} : { data: body }),
    });
    assert.ok(
      response.ok(),
      `${route}: ${response.status()} ${await response.text()}`,
    );
    return response.json();
  };
  page.setDefaultTimeout(10000);
  const click = (name, parent = page) =>
    parent.getByRole("button", { name, exact: true }).click();
  const fill = (name, text) =>
    dialog().getByLabel(name, { exact: true }).fill(text);
  const shot = (name) =>
    page.screenshot({ path: path.join(output, name + ".png") });
  const { mailboxId, live, enabled } = await api("/api/action", {
    operation: "get_status",
  });
  const call = (operation, input = {}) =>
    api("/api/action", { mailboxId, operation, input });
  assert.ok(!live && !enabled);
  await page.getByText("Bring your inbox to Dispatch").waitFor();
  await shot("first-run");
  for (const [from, subject, body] of [
    [
      "tom@example.org",
      "Workshop location",
      "Will the event be in the upstairs studio again?",
    ],
    [
      "lee@example.org",
      "Saturday class",
      "Is there still room in the Saturday class?",
    ],
    [
      "maya@example.org",
      "Shipping question",
      "Can I collect my order from the studio on Friday?",
    ],
  ])
    await call("capture_inbound", { from, subject, body });
  await click("Refresh mailbox");
  await page.getByRole("heading", { name: "Shipping question" }).waitFor();
  await click("Save contact");
  await fill("Name", "Maya Park");
  await fill("Tags", "studio, pickup");
  await click("Save contact", dialog());
  await click("Reply");
  await fill("Message", "Yes, your order will be ready on Friday morning.");
  await click("Save draft", dialog());
  const overview = await context.newPage();
  await overview.setViewportSize({width:400,height:560});
  await overview.goto(origin + "/overview");
  await overview.getByRole("button",{name:/Shipping question/}).click();
  await overview.getByRole("heading",{name:"Shipping question"}).waitFor();
  await overview.getByRole("button",{name:/Overview/}).click();
  await overview.getByRole("button",{name:"Open Dispatch"}).click();
  await overview.getByRole("navigation").waitFor();
  await overview.close();
  const focus = await context.newPage();
  await focus.goto(origin + "/focus/review");
  await focus.getByRole("heading", { name: "Shipping question" }).waitFor();
  assert.equal(await focus.locator("nav").count(), 0);
  await focus.setViewportSize({ width: 550, height: 710 });
  await focus.screenshot({ path: path.join(output, "focus.png") });
  await focus.getByRole("button", { name: "Expand" }).click();
  await focus.getByRole("navigation").waitFor();
  await focus.getByRole("heading", { name: "Shipping question" }).waitFor();
  await focus.close();
  await click("Capture locally");
  await page
    .locator("article")
    .getByText("Captured", { exact: true })
    .waitFor();
  assert.equal((await call("get_activity", { query: "Captured" })).length, 1);
  await navigate("Contacts");
  await page.getByText("Maya Park").waitFor();
  await click("Related threads");
  await page.getByRole("heading", { name: "Shipping question" }).waitFor();
  await page.keyboard.press("Control+k");
  await fill("Search mail and contacts", "Workshop");
  await dialog().getByRole("button", { name: "Workshop location" }).click();
  await page.getByRole("heading", { name: "Workshop location" }).waitFor();
  await shot("inbox");
  for (const name of ["Agent", "Settings", "Activity"]) {
    await navigate(name);
    if (name === "Activity") await page.locator("article").first().waitFor();
    if (name === "Agent")
      await page.getByRole("button", { name: "Save instructions" }).waitFor();
    if (await page.getByRole("button", { name: "Dismiss" }).isVisible())
      await click("Dismiss");
    await shot(name.toLowerCase());
    if (name === "Agent") {
      // A WebView cannot transfer its HTTP-only OAuth cookie to the system browser.
      let started = false;
      const observe = request => {
        if (request.postData()?.includes("chatgpt_start")) started = true;
      };
      page.on("request", observe);
      await page.evaluate(() => { window.frameDesktop = { ready: true, call: async () => "ok" }; });
      await click("Continue with ChatGPT");
      await dialog().getByText("Connect ChatGPT in your browser").waitFor();
      await click("Got it", dialog());
      await page.evaluate(() => { delete window.frameDesktop; });
      page.off("request", observe);
      assert.equal(started, false, "OAuth must start inside the paired browser");
      await click("Connect scripted AI");
      await click("Preview thread");
      await dialog()
        .getByRole("button", { name: /Workshop location/ })
        .click();
      await click("Run preview", dialog());
      await dialog()
        .getByText(/Thanks for reaching out/)
        .waitFor();
      await click("Close dialog", dialog());
      await page.getByLabel("Run on incoming mail").check();
      await page.getByLabel("Automatic replies").check();
      await page.getByLabel("Enable automation").check();
      await click("Save automation");
      await page.getByText("Agent is running").waitFor();
      await call("capture_inbound", {
        from: "james@example.org",
        subject: "Friday hours",
        body: "When are you open?",
      });
      await until(
        async () => (await call("list_tasks"))[0]?.status === "Captured",
        "Worker did not capture a reply",
      );
      await click("Refresh mailbox");
      await page
        .locator("article")
        .getByText("Captured", { exact: true })
        .waitFor();
      await page.locator("article").first().scrollIntoViewIfNeeded();
      await page.getByRole("status").waitFor({ state: "hidden" });
      await shot("runner");
    }
    if (name === "Settings") {
      await click("Connect MCP client");
      await dialog().getByLabel("Client name").fill("Local test client");
      await dialog().getByLabel("Prepare drafts").check();
      await dialog().getByLabel("Allow mailbox access").check();
      await click("Create grant", dialog());
      await click("Done", dialog());
      assert.deepEqual((await call("list_grants"))[0].scopes.sort(), [
        "draft",
        "read",
      ]);
      page.once("dialog", (d) => d.accept());
      await click("Revoke");
      await page.getByText("Revoked", { exact: true }).waitFor();
    }
  }
  await page.getByLabel("Filter activity").fill("Captured");
  await page
    .locator("article")
    .getByText("Captured", { exact: true })
    .first()
    .waitFor();
  await page.getByRole("button", { name: "Open thread" }).last().click();
  await page.getByRole("heading", { name: "Shipping question" }).waitFor();
  await page.setViewportSize({ width: 390, height: 844 });
  await shot("mobile");
  await click("Back to Inbox");
  for (const name of ["Inbox", "Contacts", "Agent", "Activity", "Settings"]) {
    await navigate(name);
    assert.ok(
      await page.evaluate(
        () => document.documentElement.scrollWidth <= innerWidth,
      ),
      name + " overflow",
    );
  }
  await page.setViewportSize({ width: 1280, height: 800 });
  await click("Add mailbox");
  await dialog().getByLabel("Mailbox address").fill("setup@example.org");
  await click("Continue to providers");
  for (const provider of ["Gmail", "Yahoo"]) {
    await click(provider);
    await dialog().locator('input[name="appPassword"][type="password"]').waitFor();
    await dialog().getByText("Test and connect").waitFor();
    await click("Back");
  }
  await click("Custom IMAP / SMTP");
  await dialog().getByLabel("Read mail").selectOption("imap");
  await dialog().getByLabel("Send mail").selectOption("smtp");
  assert.equal(await dialog().locator('input[type="password"]').count(), 2);
  assert.deepEqual(errors, []);
  console.log(
    "PASS owner pairing, Inbox, reply, capture, contacts, global search, activity links and mobile navigation",
  );
} catch (error) {
  if (page) {
    await page
      .screenshot({ path: path.join(output, "failure.png") })
      .catch(() => {});
    console.error((await page.locator("body").innerText()).slice(0, 1000));
  }
  throw error;
} finally {
  await browser?.close();
  server.kill();
  await until(
    () => server.exitCode !== null || server.signalCode !== null,
    "Server failed to exit.",
  );
  await rm(data, { recursive: true, force: true });
}
