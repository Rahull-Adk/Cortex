(async () => {
  const script = document.currentScript;
  const id = script?.dataset.widgetId;
  if (!id || !/^w_pub_[a-z0-9]+$/i.test(id)) return;
  const endpoint = new URL("./api/public/widgets/" + id + "/", script.src);
  const post = (path, body) => fetch(new URL(path, endpoint), {
    method: "POST",
    credentials: "omit",
    cache: "no-store",
    ...(body && { headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) })
  });
  const key = "cortex:" + endpoint.href;
  function read(name) {
    try { return localStorage.getItem(key + name); } catch { return null; }
  }
  function save(name, value) {
    try {
      if (value) localStorage.setItem(key + name, value);
      else localStorage.removeItem(key + name);
    } catch { /* Private browsing may block persistence. */ }
  }
  let token = read("visitor");
  if (!/^[A-F0-9]{64}$/.test(token)) token = null;
  const start = async () => {
    const response = await post("session", token ? { visitorToken: token } : null);
    if (!response.ok) throw new Error("Widget unavailable");
    const data = await response.json();
    if (data.visitorToken) {
      token = data.visitorToken;
      save("visitor", token);
    }
    return data;
  };
  let visitor;
  try { visitor = await start(); } catch { return; }
  if (!document.body) await new Promise(resolve => document.addEventListener("DOMContentLoaded", resolve, { once: true }));
  if (document.querySelector('[data-cortex-installed="' + id + '"]')) return;
  const host = document.createElement("div");
  host.dataset.cortexInstalled = id;
  document.body.append(host);
  const root = host.attachShadow({ mode: "closed" });
  const { config } = visitor;
  const left = config.position === "left";
  const style = document.createElement("style");
  style.textContent = `
    :host {
      all: initial; position: fixed; z-index: 2147483000; pointer-events: none;
      --edge: 18px; --bottom: max(var(--edge), env(safe-area-inset-bottom, 0px));
      bottom: var(--bottom); font: 15px/1.5 system-ui, sans-serif;
      color: #192338; color-scheme: light; text-align: left;
    }
    * { box-sizing: border-box }
    [hidden] { display: none !important }
    button, textarea { font: inherit; color: inherit; border: 0; background: transparent; padding: 0 }
    button {
      display: grid; place-items: center; flex: none; cursor: pointer; border-radius: 50%;
      width: 38px; height: 38px; transition: background .16s, transform .16s, box-shadow .16s;
    }
    button:focus-visible, .log:focus-visible { outline: 2px solid currentColor; outline-offset: -4px }
    button:enabled:active { transform: scale(.93) }
    svg { display: block; flex: none; width: 20px; height: 20px }
    .launcher {
      position: relative; pointer-events: auto; width: 56px; height: 56px;
      margin-left: auto; color: var(--on-accent); background: var(--accent);
      box-shadow: 0 4px 14px #111e3933, 0 1px 3px #111e3926, inset 0 0 0 1px #0001;
      animation: rise .28s ease-out;
    }
    .launcher svg { width: 27px; height: 27px; animation: turn .22s ease-out }
    .unread::after {
      content: ""; position: absolute; width: 12px; height: 12px; top: 0; right: 0;
      background: #ed4757; border: 2px solid white; border-radius: 50%;
    }
    section {
      position: absolute; bottom: 70px; pointer-events: auto; display: flex; flex-direction: column;
      width: min(380px, calc(100vw - 2 * var(--edge)));
      height: min(560px, calc(100vh - 70px - var(--bottom) - var(--edge)));
      height: min(560px, calc(100dvh - 70px - var(--bottom) - var(--edge)));
      overflow: hidden; background: #fff; border-radius: 22px;
      box-shadow: 0 18px 60px #12254a29, 0 3px 12px #12254a12, 0 0 0 1px #12254a12;
      transition: transform .23s cubic-bezier(.2,.8,.25,1), opacity .18s;
    }
    section[inert] {
      transition: transform .18s ease-in, opacity .16s, visibility .18s; visibility: hidden; opacity: 0; transform: translateY(12px) scale(.965); pointer-events: none;
    }
    header {
      display: flex; flex: none; align-items: center; gap: 5px; padding: 18px 12px;
      color: var(--on-accent); background-color: var(--accent);
      background-image: repeating-radial-gradient(circle at 102% -90%, transparent 0 13px, #fff2 13.5px 14px, transparent 14.5px 17px),
        linear-gradient(110deg, transparent 35%, #ffffff14);
    }
    .avatar {
      width: 42px; height: 42px; flex: none; display: grid; place-items: center; font-weight: 700;
      border-radius: 14px; background: #ffffff26; border: 1px solid #ffffff45; font-size: 19px;
    }
    .title { min-width: 0; flex: 1 }
    h2 { margin: 0; font: 650 16px/1.35 system-ui,sans-serif; white-space: nowrap; overflow: hidden; text-overflow: ellipsis }
    small { display: flex; align-items: center; gap: 5px; font-size: 12px; margin-top: 2px }
    small svg { width: 14px; height: 14px }
    header button { background: #ffffff1f }
    .thread { position: relative; min-height: 0; flex: 1; background: #f6f8fc }
    .log {
      height: 100%; display: flex; flex-direction: column; gap: 15px; padding: 20px 16px;
      overflow: auto; overscroll-behavior: contain; overflow-anchor: none; scrollbar-width: thin;
      scrollbar-color: #c5cbd7 transparent;
    }
    p {
      flex: none; align-self: flex-start; max-width: 90%; margin: 0; padding: 11px 15px;
      border-radius: 5px 18px 18px; background: white; box-shadow: 0 1px 3px #1629490d, 0 0 0 1px #1629490a;
      font-size: 14px; line-height: 1.55; overflow-wrap: anywhere; white-space: pre-wrap;
      animation: rise .22s ease-out;
    }
    .visitor { align-self: flex-end; background: var(--accent); color: var(--on-accent); border-radius: 18px 5px 18px 18px }
    .typing { display: flex; gap: 4px; padding: 17px; align-items: center }
    .typing span { width: 6px; height: 6px; background: #65728a; border-radius: 50%; animation: bounce 1.1s infinite }
    .typing span:nth-child(2) { animation-delay: .13s }
    .typing span:nth-child(3) { animation-delay: .26s }
    .latest {
      border: 1px solid #d8deea; background: #f6f8fc; color: #354157;
      animation: rise .16s ease-out;
    }
    form {
      display: flex; align-items: flex-end; gap: 8px; padding: 6px 6px 6px 14px; margin: 14px 14px 0;
      border-radius: 20px; border: 1px solid #d8deea; transition: box-shadow .16s;
    }
    form:focus-within { border-color: #96a4b9; box-shadow: 0 0 0 3px #2739590d }
    textarea {
      flex: 1; min-width: 0; resize: none; outline: 0; height: 38px; max-height: 104px;
      padding: 8px 0; font-size: 16px; line-height: 22px; scrollbar-width: thin;
    }
    textarea::placeholder { color: #647189 }
    form button { background: var(--accent); color: var(--on-accent) }
    form button:disabled { cursor: default; background: #edf0f6; color: #737e93 }
    footer { padding: 8px 0 11px; text-align: center; font-size: 11px; color: #626e83 }
    footer strong { font-weight: 650; color: #354157 }
    @media (hover:hover) {
      .launcher:hover, .latest:hover, form button:enabled:hover { transform: translateY(-2px); box-shadow: 0 5px 18px #14265133 }
      header button:hover { background: #ffffff36 }
    }
    @media (max-width: 480px), (max-height: 470px) {
      :host { --edge: 10px }
      section { bottom: 0; height: min(620px, calc(100dvh - var(--bottom) - var(--edge))); border-radius: 18px }
      section:not([inert]) + .launcher { visibility: hidden; pointer-events: none }
    }
    .compact header { padding: 6px 12px }
    .compact form { margin: 6px }
    .compact footer { display: none }
    .compact textarea { max-height: 60px }

    .avatar { margin-right: 5px }
    .archive { position: absolute; inset: 0; overflow: auto; overscroll-behavior: contain;
      background: #f6f8fc; padding: 14px; animation: rise .2s ease-out }
    .archive h3 { margin: 4px 0 12px; font-size: 16px }
    .entry { display: flex; align-items: center; margin: 8px 0; background: white; border: 1px solid #dee4ef; border-radius: 14px; padding-right: 5px }
    .entry button:first-child, .action { display: block; height: auto; width: auto; flex: 1; padding: 12px;
      font-weight: 600; text-align: left; overflow-wrap: anywhere; border-radius: 12px; font-size: 14px }
    .entry small { color: #617089; font-weight: 400 }
    .entry button:hover, .action:hover { background: #e2e8f5 }
    .action { flex: none; background: #edf1fa; margin: 6px auto; text-align: center }
    .archive .action:first-of-type { width: 100%; background: var(--accent); color: var(--on-accent) }
    @media (max-width: 355px) { .avatar { display: none } }
    @keyframes rise { from { opacity: 0; transform: translateY(6px) } }
    @keyframes turn { from { opacity: 0; transform: rotate(-25deg) scale(.8) } }
    @keyframes bounce { 0%, 65%, 100% { transform: none; opacity: .5 } 30% { transform: translateY(-4px); opacity: 1 } }
    @media (prefers-reduced-motion: reduce) {
      *, section[inert], .typing span, .launcher svg, .launcher, .latest { animation: none; transition: none }
    }
  `;
  root.append(style);
  host.style.setProperty(left ? "left" : "right", "var(--edge)");
  host.style.setProperty("--accent", config.primaryColor);
  const channels = config.primaryColor.slice(1).match(/../g).map(hex => {
    const x = parseInt(hex, 16) / 255;
    return x <= 0.04045 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4;
  });
  const luminance = channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
  host.style.setProperty("--on-accent", 1.05 / (luminance + .05) >= (luminance + .05) / .059 ? "#fff" : "#12172a");
  function icon(container, label, path) {
    if (label) container.setAttribute("aria-label", label);
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("aria-hidden", "true");
    svg.setAttribute("stroke-linecap", "round");
    svg.setAttribute("stroke-linejoin", "round");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("width", "20");
    svg.setAttribute("height", "20");
    svg.setAttribute("fill", "none");
    svg.setAttribute("stroke", "currentColor");
    svg.setAttribute("stroke-width", "2");
    const shape = document.createElementNS(svg.namespaceURI, "path");
    shape.setAttribute("d", path);
    svg.append(shape);
    container.replaceChildren(svg);
  }
  function element(tag, parent, text) {
    const node = document.createElement(tag);
    if (text) node.textContent = text;
    parent.append(node);
    return node;
  }

  const panel = element("section", root);
  panel.style[left ? "left" : "right"] = "0";
  panel.style.transformOrigin = left ? "bottom left" : "bottom right";
  panel.setAttribute("inert", "");
  panel.setAttribute("role", "dialog");
  panel.setAttribute("aria-label", config.name);
  const header = element("header", panel);
  const avatar = element("span", header, Array.from(config.name)[0]?.toUpperCase());
  avatar.className = "avatar";
  avatar.setAttribute("aria-hidden", "true");
  const title = element("div", header);
  title.className = "title";
  element("h2", title, config.name);
  const subtitle = element("small", title);
  icon(subtitle, null, "M10 3Q11 12 19 13Q11 14 10 22Q9 14 1 13Q9 12 10 3ZM19 2v6m-3-3h6");
  subtitle.append("AI assistant");
  const historyButton = element("button", header);
  const newButton = element("button", header);
  icon(newButton, "New chat", "M12 5v14M5 12h14");
  newButton.title = "New chat";
  const close = element("button", header);
  const chevron = "M6 9l6 6 6-6";
  const chat = "M21 11.5a9 9 0 0 1-13.3 8L3 21l1.5-4.7A9 9 0 1 1 21 11.5zM8 12q4 4 8 0";
  icon(close, "Minimize chat", chevron);

  const thread = element("div", panel);
  thread.className = "thread";
  const log = element("div", thread);
  log.className = "log";
  log.tabIndex = 0;
  log.setAttribute("role", "log");
  log.setAttribute("aria-label", "Conversation");
  element("p", log, config.greeting);
  const form = element("form", panel);
  const input = element("textarea", form);
  input.rows = 1;
  input.placeholder = "Ask a question\u2026";
  input.setAttribute("aria-label", "Your question");
  input.enterKeyHint = "send";
  input.maxLength = 1000;
  const latest = element("button", form);
  latest.type = "button";
  latest.title = "Jump to latest message";
  latest.className = "latest";
  latest.hidden = true;
  icon(latest, "Jump to latest message", "M12 4v16m-7-7 7 7 7-7");
  const send = element("button", form);
  send.disabled = true;
  icon(send, "Send", "M12 20V4m-7 7 7-7 7 7");
  const footer = element("footer", panel, "Powered by ");
  element("strong", footer, "Cortex");
  const launcher = element("button", root);
  icon(launcher, "Open chat", chat);
  launcher.className = "launcher";
  launcher.setAttribute("aria-expanded", "false");

  // Keep all scrolling inside the conversation, never the embedding page.
  let following = false; // Start a multi-screen greeting at its first line.
  function updatePosition() {
    following = log.scrollHeight - log.clientHeight - log.scrollTop <= 12;
    latest.hidden = following;
  }
  function toBottom() {
    log.scrollTop = log.scrollHeight;
    updatePosition();
  }
  log.onscroll = updatePosition;
  latest.onclick = () => {
    log.focus({ preventScroll: true });
    const reduced = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    log.scrollTo({ top: log.scrollHeight, behavior: reduced ? "instant" : "smooth" });
  };
  new ResizeObserver(() => {
    if (following) toBottom();
    else updatePosition();
  }).observe(log);

  // Mobile keyboards can shrink the visual viewport without resizing the page.
  function fitKeyboard() {
    const view = window.visualViewport;
    const inset = Math.max(0, window.innerHeight - view.height - view.offsetTop);
    panel.classList.toggle("compact", view.height < 470);
    if (view.scale === 1 && inset > 0) {
      host.style.bottom = (inset + 8) + "px";
      panel.style.maxHeight = Math.max(0, view.height - parseFloat(getComputedStyle(panel).bottom) - 16) + "px";
    } else {
      host.style.bottom = "";
      panel.style.maxHeight = "";
    }
  }
  function setOpen(open) {
    panel.toggleAttribute("inert", !open);
    launcher.setAttribute("aria-expanded", String(open));
    icon(launcher, open ? "Close chat" : "Open chat", open ? chevron : chat);
    if (open) {
      launcher.classList.remove("unread");
      if (window.visualViewport) {
        fitKeyboard();
        window.visualViewport.addEventListener("resize", fitKeyboard);
        window.visualViewport.addEventListener("scroll", fitKeyboard);
      }
      if (!archive.hidden) archive.querySelector("button")?.focus({ preventScroll: true });
      else if (input.disabled) log.focus({ preventScroll: true });
      else input.focus({ preventScroll: true });
    } else {
      window.visualViewport?.removeEventListener("resize", fitKeyboard);
      window.visualViewport?.removeEventListener("scroll", fitKeyboard);
      host.style.bottom = "";
      panel.style.maxHeight = "";
      launcher.focus({ preventScroll: true });
    }
  }
  launcher.onclick = () => setOpen(panel.hasAttribute("inert"));
  close.onclick = () => setOpen(false);
  panel.onkeydown = event => {
    if (event.key === "Escape" && !event.isComposing) {
      event.stopPropagation();
      setOpen(false);
    }
  };

  const archive = element("div", thread);
  archive.className = "archive";
  archive.hidden = true;
  let active = read("active");
  if (!/^[a-f0-9-]{36}$/i.test(active)) active = null;
  let view = 0;
  let pending = false;
  let refreshing;
  async function request(path, body, method = "GET") {
    const run = () => body ? post(path, { ...body, session: visitor.session }) :
      fetch(new URL(path, endpoint), { method, cache: "no-store", credentials: "omit",
        headers: { Authorization: "Bearer " + visitor.session } });
    let response = await run();
    if (response.status === 401) {
      refreshing ??= start().finally(() => { refreshing = null; });
      visitor = await refreshing;
      response = await run();
    }
    if (!response.ok) throw Object.assign(new Error("Chat request failed"), { status: response.status });
    return response.status === 204 ? null : response.json();
  }
  function action(parent, text, fn) {
    const button = element("button", parent, text);
    button.className = "action";
    button.onclick = fn;
    return button;
  }
  function changeView(browsing) {
    view++;
    archive.hidden = !browsing;
    log.hidden = browsing;
    form.hidden = browsing;
    historyButton.title = browsing ? "Back to chat" : "Conversation history";
    icon(historyButton, historyButton.title, browsing ? "M20 12H4m7-7-7 7 7 7" :
      "M3 11a9 9 0 1 1 2 7M3 5v6h6m3-4v5l3 2");
    pending = false;
    input.disabled = false;
    input.value = "";
    updateComposer();
    return view;
  }
  function select(id) {
    active = id;
    save("active", id);
  }
  function newChat() {
    changeView(false);
    select(null);
    log.replaceChildren();
    element("p", log, config.greeting);
    log.scrollTop = 0;
    updatePosition();
    input.focus({ preventScroll: true });
  }
  function relative(date) {
    const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(date)) / 60000));
    if (!minutes) return "Just now";
    const unit = minutes < 60 ? "minute" : minutes < 1440 ? "hour" : "day";
    return new Intl.RelativeTimeFormat("en", { numeric: "auto" }).format(
      -Math.floor(minutes / (unit === "day" ? 1440 : unit === "hour" ? 60 : 1)), unit);
  }
  async function browse(cursor = null) {
    const stamp = cursor ? view : changeView(true);
    if (!cursor) {
      archive.replaceChildren();
      element("h3", archive, "Conversations");
      element("small", archive, "Saved on this browser for 30 days after the last message.");
      action(archive, "+ New chat", newChat).focus({ preventScroll: true });
    }
    const loading = element("p", archive, "Loading...");
    try {
      const page = await request("conversations" + (cursor ? "?before=" + encodeURIComponent(cursor) : ""));
      if (stamp !== view) return;
      loading.remove();
      if (!archive.querySelector(".entry") && !page.items.length) element("p", archive, "No conversations yet.");
      for (const item of page.items) {
        const row = element("div", archive);
        row.className = "entry";
        const open = element("button", row, item.title);
        element("small", open, relative(item.updatedAt));
        open.onclick = () => restore(item.id);
        const remove = element("button", row);
        icon(remove, "Delete " + item.title, "M4 6h16M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7m4-7v7");
        remove.onclick = async () => {
          if (!window.confirm("Permanently delete this conversation?")) return;
          remove.disabled = true;
          try {
            await request("conversations/" + item.id, null, "DELETE");
            if (active === item.id) newChat();
            else if (view === stamp) browse();
          } catch {
            remove.disabled = false;
            if (view === stamp) element("p", archive, "Could not delete this chat. Please try again.");
          }
        };
      }
      if (page.nextCursor) action(archive, "Show more", e => { e.currentTarget.remove(); browse(page.nextCursor); });
    } catch {
      if (stamp !== view) return;
      loading.remove();
      action(archive, "Retry loading history", () => browse());
    }
  }
  async function restore(id, before = null) {
    const stamp = before ? view : changeView(false);
    if (!before) {
      select(id);
      log.replaceChildren();
      input.disabled = true;
      if (!panel.hasAttribute("inert")) log.focus({ preventScroll: true });
    }
    const loading = element("p", log, "Loading...");
    log.prepend(loading);
    try {
      const page = await request("conversations/" + id + "/messages" + (before ? "?before=" + before : ""));
      if (stamp !== view) return;
      loading.remove();
      const oldHeight = log.scrollHeight;
      const fragment = document.createDocumentFragment();
      if (page.nextCursor) action(fragment, "Load older messages", e => {
        e.currentTarget.remove();
        restore(id, page.nextCursor);
      });
      else element("p", fragment, config.greeting);
      for (const line of page.items) {
        const bubble = element("p", fragment, line.content);
        if (line.role === "user") bubble.className = "visitor";
      }
      log.prepend(fragment);
      if (before) log.scrollTop += log.scrollHeight - oldHeight;
      else {
        input.disabled = false;
        toBottom();
        if (root.activeElement === log) input.focus({ preventScroll: true });
      }
    } catch (err) {
      if (stamp !== view) return;
      loading.remove();
      if (err.status === 404) return newChat();
      const retry = action(log, "Retry loading messages", () => restore(id));
      log.prepend(retry);
      log.scrollTop = 0;
    }
  }
  historyButton.onclick = () => archive.hidden ? browse() : active ? restore(active) : newChat();
  newButton.onclick = newChat;
  changeView(false);
  if (active) restore(active);
  function updateComposer() {
    input.style.height = "";
    input.style.height = input.scrollHeight + "px";
    send.disabled = pending || !input.value.trim();
  }
  input.oninput = updateComposer;
  input.onkeydown = event => {
    if (event.key === "Enter" && !event.shiftKey && !event.isComposing) {
      event.preventDefault();
      form.requestSubmit();
    }
  };
  form.onsubmit = async event => {
    event.preventDefault();
    const question = input.value.trim();
    if (!question || pending || input.disabled) return;
    input.value = "";
    const bubble = element("p", log, question);
    bubble.className = "visitor";
    await transmit({ question, conversationId: active, requestId: crypto.randomUUID() }, bubble);
  };
  async function transmit(body, bubble) {
    pending = true;
    updateComposer();
    input.focus({ preventScroll: true });
    const typing = element("p", log);
    typing.className = "typing";
    typing.setAttribute("role", "status");
    typing.setAttribute("aria-label", config.name + " is typing");
    for (let i = 0; i < 3; i++) element("span", typing);
    toBottom();

    const stamp = view;
    const { question } = body;
    let answer;
    try {
      const result = await request("messages", body);
      if (stamp !== view) {
        if (!archive.hidden) browse();
        else if (active === result.conversationId) restore(active);
        return;
      }
      select(result.conversationId);
      answer = result.answer;
    } catch (err) {
      if (stamp !== view) return;
      typing.remove();
      pending = false;
      updateComposer();
      if (err.status === 404) {
        newChat();
        input.value = question;
        updateComposer();
        return;
      }
      const retry = action(log, "Could not send. Retry", () => {
        if (pending) return;
        retry.remove();
        if (active !== body.conversationId) {
          restore(active);
          return;
        }
        log.append(bubble);
        transmit(body, bubble);
      });
      if (following) toBottom();
      return;
    }
    pending = false;
    send.disabled = !input.value.trim();
    // Measure before replacing the dots so a reader browsing history stays put.
    updatePosition();
    typing.remove();
    const reply = element("p", log, answer);
    if (following) {
      // A tall answer should start at its first line. Short answers fit at the bottom.
      log.scrollTop = Math.min(log.scrollHeight - log.clientHeight, reply.offsetTop - 12);
    }
    updatePosition();
    if (panel.hasAttribute("inert")) launcher.classList.add("unread");
  }
})();
