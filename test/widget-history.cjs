// Run from the repository root with playwright-core available and Edge installed.
const { chromium } = require("playwright-core");
const assert = require("node:assert/strict");
const { randomUUID } = require("node:crypto");

async function scenario(browser, mobile) {
  const page = await browser.newPage({
    isMobile: mobile,
    viewport: mobile ? { width: 360, height: 640 } : { width: 1100, height: 800 },
    reducedMotion: mobile ? "reduce" : "no-preference"
  });
  page.setDefaultTimeout(5000);
  const errors = [];
  page.on("pageerror", e => errors.push(e.message));
  page.on("dialog", d => d.accept());
  await page.addInitScript(() => {
    const attach = Element.prototype.attachShadow;
    Element.prototype.attachShadow = function (opts) {
      return attach.call(this, { ...opts, mode: "open" });
    };
  });
  const chats = new Map();
  const recommendations = [
    { name: "Trail running essentials", price: 95, currency: "USD", url: "https://shop.test/trail",
      imageUrl: "https://shop.test/trail.svg", explanation: "Built for uneven terrain." },
    { name: "Everyday strength", price: 0, currency: "USD", url: "https://shop.test/strength",
      imageUrl: "https://shop.test/missing.jpg", stale: true },
    { name: "Mobility & recovery", url: "javascript:alert(1)", imageUrl: "data:text/html,invalid" }
  ];
  let sessions = 0, expire = false, fail = false, previous, release;
  await page.route("**/*", async route => {
    const req = route.request();
    const path = new URL(req.url()).pathname;
    const headers = { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Headers": "content-type,authorization",
      "Access-Control-Allow-Methods": "GET,POST,DELETE" };
    const send = (json, status = 200) => route.fulfill({ headers, json, status });
    if (req.method() === "OPTIONS") return send({});
    if (path === "/") return route.fulfill({ contentType: "text/html", body:
      '<meta name="viewport" content="width=device-width"><script src="https://api.test/widget.js" data-widget-id="w_pub_abc"></script>' });
    if (path === "/widget.js") return route.fulfill({ path: "src/Cortex.Api/wwwroot/widget.js", contentType: "application/javascript" });
    if (path === "/trail.svg") return route.fulfill({ contentType: "image/svg+xml", body:
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 80 80"><rect width="80" height="80" fill="#eee0bc"/><circle cx="53" cy="27" r="12" fill="#ec7241"/><path d="M0 56L22 22 80 80H0" fill="#3f6561"/><path d="M0 80L80 36V80" fill="#172e2c"/></svg>' });
    if (path === "/missing.jpg") return route.fulfill({ status: 404, body: "" });
    const body = req.postData() ? req.postDataJSON() : {};
    if (path.endsWith("/session")) {
      if (sessions) assert.equal(body.visitorToken, "A".repeat(64));
      return send({ session: String(++sessions), visitorToken: "A".repeat(64),
        config: { name: "Atlas", primaryColor: "#0044cc", position: "right", greeting: "Welcome" } });
    }
    if (expire) { expire = false; return send({}, 401); }
    if (req.method() === "POST") {
      if (fail) { fail = false; previous = body.requestId; return send({}, 503); }
      if (previous) { assert.equal(previous, body.requestId); previous = null; }
      if (body.question === "Delayed") await new Promise(resolve => { release = resolve; });
      const id = body.conversationId || randomUUID();
      const chat = chats.get(id) || { id, title: body.question, updatedAt: new Date(), items: [] };
      const offers = body.question === "Running gear" ? recommendations : undefined;
      const answer = offers ? "1. Trail running essentials — 95 USD\nhttps://shop.test/trail" :
        body.question === "Older" ? "1. Trail boots — 120 USD\nhttps://shop.test/boots" : "Reply " + body.question;
      chat.items.push({ role: "user", content: body.question }, { role: "assistant", content: answer, recommendations: offers });
      chats.set(id, chat);
      return send({ answer, conversationId: id, recommendations: offers });
    }
    assert.equal(req.headers().authorization, "Bearer " + sessions);
    if (path.endsWith("/conversations")) return send({ items: [...chats.values()] });
    if (req.method() === "DELETE") {
      chats.delete(path.split("/").at(-1));
      return route.fulfill({ headers, status: 204 });
    }
    return send(chats.get(path.split("/").at(-2)));
  });
  const click = name => page.getByRole("button", { name, exact: true }).click();
  const ask = async text => {
    await page.locator("textarea").fill(text);
    await page.locator("textarea").press("Enter");
  };
  const reply = text => page.getByText("Reply " + text, { exact: true }).waitFor();
  await page.goto("https://shop.test/");
  await click("Open chat");
  await page.locator(".starters button").first().click();
  assert.equal(await page.locator("textarea").inputValue(), "I’m looking for ");
  await ask("Returns");
  await reply("Returns");
  await page.reload();
  await click("Open chat");
  await reply("Returns");
  expire = true;
  await ask("Digital?");
  await reply("Digital?");
  assert.equal(chats.size, 1);
  assert.equal(sessions, 3);
  await click("New chat");
  fail = true;
  await ask("Shipping");
  await click("Could not send. Retry");
  await reply("Shipping");
  assert.equal(chats.size, 2);
  await click("Conversation history");
  await page.locator(".entry button:first-child").filter({ hasText: "Returns" }).click();
  await reply("Digital?");
  await ask("Delayed");
  await page.locator(".typing").waitFor();
  await click("New chat");
  await page.locator("textarea").fill("Next");
  assert.ok(await page.getByRole("button", { name: "Send", exact: true }).isDisabled());
  const completed = page.waitForResponse(r => r.url().endsWith("/messages"));
  release();
  await completed;
  await click("Conversation history");
  await click("Delete Shipping");
  await page.getByRole("button", { name: "Delete Shipping" }).waitFor({ state: "detached" });
  await page.locator(".entry").waitFor();
  assert.equal(chats.size, 1);
  await click("Back to chat");
  assert.equal(await page.locator(".welcome p").textContent(), "Welcome");
  await ask("Running gear");
  const picks = page.locator(".picks");
  await picks.waitFor();
  assert.equal(await picks.locator(".product").count(), 3);
  assert.equal(await picks.locator("a").count(), 2);
  assert.equal(await picks.locator("a").first().getAttribute("href"), "https://shop.test/trail");
  assert.equal(await picks.locator("a").first().getAttribute("rel"), "noopener noreferrer");
  assert.doesNotMatch(await picks.textContent(), /https?:|javascript:/);
  assert.match(await picks.locator(".price").last().textContent(), /0/);
  assert.match(await picks.textContent(), /availability may have changed/);
  await picks.locator('img[src$="missing.jpg"]').waitFor({ state: "detached" });
  assert.equal(await picks.locator("img").count(), 1);
  await picks.locator("summary").click();
  await page.getByText("Built for uneven terrain.").waitFor();
  assert.ok(await page.locator(".log").evaluate(el => el.scrollWidth <= el.clientWidth));
  await page.reload();
  await click("Open chat");
  await picks.waitFor();
  assert.equal(await picks.locator(".product").count(), 3);
  await ask("Older");
  const older = page.getByRole("link", { name: /Trail boots/ });
  await older.waitFor();
  assert.match(await older.locator(".price").textContent(), /120/);
  await ask("1. Ignore\nhttps://shop.test/unsafe");
  await reply("1. Ignore\nhttps://shop.test/unsafe");
  assert.equal(await page.locator(".log a").count(), 3);
  assert.deepEqual(errors, []);
  await page.close();
  console.log(mobile ? "Mobile passed" : "Desktop passed");
}

(async () => {
  const browser = await chromium.launch({ channel: "msedge", headless: true });
  try { await Promise.all([scenario(browser, false), scenario(browser, true)]); }
  finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
