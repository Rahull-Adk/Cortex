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
  const start = async () => {
    const response = await post("session");
    if (!response.ok) throw new Error("Widget unavailable");
    return response.json();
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
      display: flex; flex: none; align-items: center; gap: 12px; padding: 18px;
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
      input.focus({ preventScroll: true });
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

  let pending = false;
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
    if (!question || pending) return;
    pending = true;
    input.value = "";
    updateComposer();
    input.focus({ preventScroll: true });
    element("p", log, question).className = "visitor";
    const typing = element("p", log);
    typing.className = "typing";
    typing.setAttribute("role", "status");
    typing.setAttribute("aria-label", config.name + " is typing");
    for (let i = 0; i < 3; i++) element("span", typing);
    toBottom();

    const ask = () => post("messages", { question, session: visitor.session });
    let answer;
    try {
      let response = await ask();
      if (response.status === 401) { visitor = await start(); response = await ask(); }
      if (!response.ok) throw new Error("Answer unavailable");
      answer = (await response.json()).answer;
    } catch {
      answer = "The assistant could not answer right now. Please try again later.";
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
  };
})();
