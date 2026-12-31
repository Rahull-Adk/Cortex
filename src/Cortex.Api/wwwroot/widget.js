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
      bottom: var(--bottom); text-align: left; color-scheme: light;
      font: 15px/1.5 "Segoe UI", "Helvetica Neue", Arial, sans-serif;
      --ink: #202522; --muted: #606961; --rule: #e3e6e1;
      --tint: color-mix(in srgb, var(--accent) 8%, #fafbf8);
      --deep: color-mix(in srgb, var(--accent) 50%, #101712);
      color: var(--ink);
    }
    * { box-sizing: border-box }
    [hidden] { display: none !important }
    button, textarea { font: inherit; color: inherit; border: 0; background: transparent; padding: 0 }
    button {
      display: grid; place-items: center; flex: none; cursor: pointer; border-radius: 10px;
      width: 38px; height: 38px; transition: background .16s, color .16s;
    }
    button:focus-visible, a:focus-visible, .log:focus-visible, summary:focus-visible { outline: 2px solid currentColor; outline-offset: -3px }
    svg { display: block; flex: none; width: 20px; height: 20px; stroke-width: 1.75 }
    .launcher {
      position: relative; pointer-events: auto; width: 56px; height: 56px; border-radius: 50% 50% 12px 50%;
      background: var(--accent); color: var(--on-accent); box-shadow: 0 4px 16px #0a22192b, inset 0 0 0 1px #0001;
    }
    .launcher[aria-expanded=true] { border-radius: 50% }
    .launcher svg { width: 27px; height: 27px }
    .unread::after {
      content: ""; position: absolute; width: 12px; height: 12px; top: 0; right: 0;
      background: #d53f32; border-radius: 50%; border: 2px solid white;
    }
    section {
      position: absolute; bottom: 70px; pointer-events: auto; display: flex; flex-direction: column;
      width: min(400px, calc(100vw - 2 * var(--edge)));
      height: min(616px, calc(100vh - 70px - var(--bottom) - var(--edge)));
      height: min(616px, calc(100dvh - 70px - var(--bottom) - var(--edge)));
      overflow: hidden; background: #fff; border-radius: 22px;
      box-shadow: 0 22px 65px -12px #0e201e36, 0 3px 12px #0e201e0f, 0 0 0 1px #182d2417;
      transition: transform .2s ease-out, opacity .16s;
    }
    section[inert] {
      transition: transform .18s ease-in, opacity .18s, visibility .18s; visibility: hidden;
      pointer-events: none; opacity: 0; transform: translateY(10px) scale(.98);
    }
    header {
      display: flex; flex: none; align-items: center; padding: 15px 12px 15px 20px;
      border-bottom: 1px solid var(--rule); gap: 2px;
    }
    .mark {
      display: grid; place-items: center; width: 34px; height: 34px; margin-right: 9px; flex: none;
      color: var(--on-accent); background: var(--accent); border-radius: 50% 50% 7px 50%; box-shadow: inset 0 0 0 1px #0001;
    }
    h2 { margin: 0; flex: 1; font: 650 17px/1.3 "Segoe UI", "Helvetica Neue", Arial, sans-serif;
      letter-spacing: -.4px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis }
    header button { color: #505b54 }
    .thread { position: relative; min-height: 0; flex: 1 }
    .log, .archive {
      height: 100%; padding: 22px 20px; overflow: auto; overscroll-behavior: contain;
      overflow-anchor: none; scrollbar-width: thin; scrollbar-color: #cdd4ce transparent;
    }
    .log { display: flex; flex-direction: column; gap: 20px }
    p { flex: none; align-self: flex-start; margin: 0; max-width: 96%; line-height: 1.55;
      overflow-wrap: anywhere; white-space: pre-wrap }
    .visitor { max-width: 88%; align-self: flex-end; padding: 10px 15px; background: var(--accent);
      color: var(--on-accent); border-radius: 17px 17px 4px 17px; box-shadow: inset 0 0 0 1px #0001 }
    .welcome { margin: auto 4px; flex: none; min-width: 0 }
    .flight { width: 152px; height: auto; margin: 0 0 22px -7px; color: var(--deep); stroke-width: 1.7 }
    .welcome p { font: 26px/1.24 Georgia, "Times New Roman", serif; letter-spacing: -.65px; text-wrap: pretty }
    .welcome p.long { font: inherit; letter-spacing: normal }
    .starters { margin: 28px 0 0; list-style: none; padding: 0; border-top: 1px solid var(--rule) }
    .starters button {
      display: flex; justify-content: space-between; align-items: center; width: 100%; height: auto;
      border-bottom: 1px solid var(--rule); border-radius: 0; padding: 12px 0; gap: 10px; color: var(--deep);
      font-weight: 550; font-size: 14px; text-align: left; overflow-wrap: anywhere;
    }
    .starters svg { width: 17px; height: 17px; transition: transform .16s }
    .typing { display: flex; gap: 5px; padding: 10px 0; align-items: center }
    .typing span { width: 6px; height: 6px; background: var(--deep); border-radius: 50%; animation: bounce 1.1s infinite }
    .typing span:nth-child(2) { animation-delay: .13s }
    .typing span:nth-child(3) { animation-delay: .26s }
    .picks { flex: none; min-width: 0 }
    h3 { font: 23px/1.25 Georgia, "Times New Roman", serif; letter-spacing: -.55px; margin: 0 0 12px }
    .picks ol { padding: 0; margin: 0; list-style: none; border-bottom: 1px solid var(--rule) }
    .picks li { border-top: 1px solid var(--rule); padding: 13px 0 }
    .product { display: flex; align-items: center; gap: 13px; color: inherit; text-decoration: none }
    .photo {
      position: relative; flex: none; width: 78px; height: 78px; border-radius: 10px; overflow: hidden;
      background: var(--tint); color: var(--deep); display: grid; place-items: center;
      font: italic 30px Georgia, serif; letter-spacing: -1.5px;
    }
    .photo img { position: absolute; inset: 0; width: 100%; height: 100%; object-fit: cover; background: #f5f5f3 }
    .info { min-width: 0; flex: 1; overflow-wrap: anywhere; line-height: 1.35 }
    .info strong { display: block; font-size: 15px; letter-spacing: -.2px; font-weight: 650 }
    .price { display: block; color: var(--deep); margin-top: 5px; font-variant-numeric: tabular-nums; font-size: 14px; font-weight: 600 }
    .product svg { width: 18px; height: 18px; color: var(--deep); transition: transform .16s }
    .picks small, .picks details { display: block; font-size: 13px; line-height: 1.45; color: var(--muted); overflow-wrap: anywhere; margin-top: 6px }
    .picks summary { color: var(--deep); cursor: pointer; width: fit-content; padding: 4px 0; font-weight: 600; list-style: none }
    .picks summary::-webkit-details-marker { display: none }
    .picks summary::before { content: "+"; display: inline-block; width: 16px; font-size: 15px }
    .picks details[open] summary::before { content: "\u2212" }
    .latest { background: var(--tint); color: var(--deep) }
    form {
      display: flex; flex: none; align-items: flex-end; gap: 6px; padding: 7px 7px 7px 15px; margin: 4px 16px 0;
      border-radius: 16px; background: #f7f8f6; border: 1px solid #dde2dc; transition: border-color .16s;
    }
    form:focus-within { border-color: var(--deep); background: white }
    textarea {
      flex: 1; min-width: 0; resize: none; outline: 0; height: 38px; max-height: 104px;
      padding: 8px 0; font-size: 16px; line-height: 22px; scrollbar-width: thin;
    }
    textarea::placeholder { color: #687169 }
    form button[type=submit] { background: var(--accent); color: var(--on-accent); border-radius: 11px }
    form button[type=submit]:disabled { cursor: default; background: #e7eae6; color: #79827b }
    footer { padding: 8px 0 11px; text-align: center; font-size: 11px; color: var(--muted) }
    footer strong { font-weight: 650; color: #454f46 }
    .archive { position: absolute; inset: 0; background: white }
    .archive h3 { margin-bottom: 4px }
    small { color: var(--muted); font-size: 12px; line-height: 1.45 }
    .entry { display: flex; align-items: center; border-top: 1px solid var(--rule) }
    .entry button:first-child, .action { display: block; height: auto; width: auto; flex: 1; padding: 13px 6px;
      font-weight: 600; text-align: left; overflow-wrap: anywhere; font-size: 14px }
    .entry small { display: block; margin-top: 3px; font-weight: 400 }
    .entry button:last-child { color: var(--muted) }
    .action { flex: none; background: var(--tint); color: var(--deep); margin: 4px auto; padding: 10px 15px; text-align: center }
    .archive .action:first-of-type { width: 100%; background: var(--accent); color: var(--on-accent); margin: 20px 0 }
    @media (hover:hover) {
      .launcher:hover, form button[type=submit]:enabled:hover { filter: brightness(.93) }
      header button:hover, .entry button:hover { background: var(--tint); color: var(--deep) }
      a.product:hover strong, .action:hover { text-decoration: underline; text-underline-offset: 3px }
      a.product:hover svg, .starters button:hover svg { transform: translate(2px, -2px) }
    }
    @media (max-width: 480px), (max-height: 470px) {
      :host { --edge: 10px }
      section { bottom: 0; height: min(660px, calc(100dvh - var(--bottom) - var(--edge))); border-radius: 18px }
      section:not([inert]) + .launcher { visibility: hidden; pointer-events: none }
    }
    .compact header { padding: 6px 12px }
    .compact form { margin: 6px }
    .compact footer { display: none }
    .compact textarea { max-height: 60px }
    .compact .flight { display: none }
    @keyframes bounce { 0%, 65%, 100% { transform: none; opacity: .5 } 30% { transform: translateY(-4px); opacity: 1 } }
    @media (prefers-reduced-motion: reduce) {
      *, section[inert], .typing span, .starters svg, .product svg { animation: none; transition: none }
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
  const mark = element("span", header);
  mark.className = "mark";
  const chat = "M4 17V7a3 3 0 0 1 3-3h10a3 3 0 0 1 3 3v8a3 3 0 0 1-3 3h-5l-5 3v-3a3 3 0 0 1-3-3M8 9h8m-8 4h5";
  icon(mark, null, chat);
  element("h2", header, config.name).title = config.name;
  const historyButton = element("button", header);
  const newButton = element("button", header);
  icon(newButton, "New chat", "M12 5H6a2 2 0 0 0-2 2v11a2 2 0 0 0 2 2h11a2 2 0 0 0 2-2v-6M17.5 3.5a2.12 2.12 0 0 1 3 3L12 15l-4 1 1-4Z");
  newButton.title = "New chat";
  const close = element("button", header);
  const chevron = "M6 9l6 6 6-6";
  icon(close, "Minimize chat", chevron);

  const thread = element("div", panel);
  thread.className = "thread";
  const log = element("div", thread);
  log.className = "log";
  log.tabIndex = 0;
  log.setAttribute("role", "log");
  log.setAttribute("aria-label", "Conversation");
  function welcome() {
    const intro = element("div", log);
    intro.className = "welcome";
    const art = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    art.setAttribute("class", "flight");
    art.setAttribute("aria-hidden", "true");
    art.setAttribute("viewBox", "0 0 156 72");
    art.setAttribute("stroke", "currentColor");
    art.setAttribute("stroke-linejoin", "round");
    art.setAttribute("stroke-linecap", "round");
    function line(d, fill = "none") {
      const path = document.createElementNS(art.namespaceURI, "path");
      path.setAttribute("d", d);
      path.setAttribute("fill", fill);
      art.append(path);
      return path;
    }
    line("M4 57C30 77 72 52 53 38C33 23 24 85 89 45").setAttribute("stroke-dasharray", "4 5");
    line("M80 29L148 5L126 60L104 41L95 54L96 36Z", "var(--tint)");
    line("M96 36L148 5L104 41L95 54Z", "var(--accent)");
    line("M104 41L126 60M63 11L70 19M82 6L81 14M130 63L141 57");
    intro.append(art);
    const greeting = element("p", intro, config.greeting);
    if (config.greeting.length > 150) greeting.className = "long";
    const starters = element("ul", intro);
    starters.className = "starters";
    starters.setAttribute("aria-label", "Start a question");
    for (const lead of ["I\u2019m looking for", "Can you help me compare"]) {
      const button = element("button", element("li", starters), lead + "\u2026");
      icon(element("span", button), null, "M5 19 19 5M5 5h14v14");
      button.onclick = () => {
        if (!input.value.trim()) input.value = lead + " ";
        input.focus({ preventScroll: true });
        updateComposer();
      };
    }
  }

  function webUrl(value) {
    if (typeof value !== "string") return null;
    try {
      const url = new URL(value);
      return /^(https?:)$/.test(url.protocol) && !url.username && !url.password ? url.href : null;
    } catch { return null; }
  }

  // Only upgrade the numbered, blank-line-separated format used by older Cortex replies.
  function legacyOffers(text) {
    if (!text.startsWith("1. ")) return null;
    const entries = text.split("\n\n");
    if (entries.length > 3) return null;
    const offers = [];
    for (const [i, entry] of entries.entries()) {
      const lines = entry.split("\n");
      const title = lines.shift();
      const link = lines.pop();
      if (!title.startsWith((i + 1) + ". ") || !webUrl(link) || /\s/.test(link)) return null;
      const stale = title.endsWith(" (price and availability may have changed)");
      const label = title.slice(3).replace(/ \(price and availability may have changed\)$/, "");
      const price = label.match(/ \u2014 (\d+(?:\.\d+)?)(?: ([A-Z]{3}))?$/);
      if (!label || (price && !price.index)) return null;
      offers.push({ name: price ? label.slice(0, price.index) : label, url: link, stale,
        price: price ? Number(price[1]) : null, currency: price?.[2], explanation: lines.join("\n") });
    }
    return offers;
  }

  function formatPrice(price, currency) {
    const money = /^[A-Z]{3}$/.test(currency) ? { style: "currency", currency } : {};
    const value = new Intl.NumberFormat(undefined, { ...money, minimumFractionDigits: 0,
      maximumFractionDigits: 4 }).format(price);
    return money.currency || !currency ? value : value + " " + currency;
  }

  function renderAnswer(parent, text, recommendations) {
    const offers = recommendations ?? legacyOffers(text);
    if (!offers?.length) return element("p", parent, text);
    const group = element("div", parent);
    group.className = "picks";
    element("h3", group, offers.length === 1 ? "A match for you" : "Recommended for you");
    const list = element("ol", group);
    for (const [i, item] of offers.entries()) {
      const row = element("li", list);
      const href = webUrl(item.url);
      const card = element(href ? "a" : "div", row);
      card.className = "product";
      if (href) {
        card.href = href;
        card.target = "_blank";
        card.rel = "noopener noreferrer";
      }
      const photo = element("span", card, String(i + 1).padStart(2, "0"));
      photo.className = "photo";
      photo.setAttribute("aria-hidden", "true");
      const source = webUrl(item.imageUrl);
      if (source) {
        const image = element("img", photo);
        image.alt = "";
        image.loading = "lazy";
        image.referrerPolicy = "no-referrer";
        image.onerror = () => image.remove();
        image.src = source;
      }
      const info = element("span", card);
      info.className = "info";
      element("strong", info, item.name);
      if (Number.isFinite(item.price))
        element("span", info, formatPrice(item.price, item.currency)).className = "price";
      if (href) icon(element("span", card), null, "M5 19 19 5M5 5h14v14");
      if (item.stale) element("small", row, "Price and availability may have changed.");
      if (item.explanation?.trim()) {
        const why = element("details", row);
        element("summary", why, "Why this match?");
        element("span", why, item.explanation);
        why.ontoggle = updatePosition;
      }
    }
    return group;
  }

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
  send.type = "submit";
  send.disabled = true;
  icon(send, "Send", "M12 20V4m-7 7 7-7 7 7");
  const footer = element("footer", panel, "AI assistant by ");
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
    welcome();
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
        if (line.role === "user") element("p", fragment, line.content).className = "visitor";
        else renderAnswer(fragment, line.content, line.recommendations);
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
  else welcome();
  function updateComposer() {
    input.style.height = "";
    input.style.height = input.scrollHeight + "px";
    send.disabled = pending || !input.value.trim();
    send.title = pending ? "Waiting for the previous reply" : "Send";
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
    if (log.querySelector(".welcome")) {
      log.replaceChildren();
      element("p", log, config.greeting);
    }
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
    let result;
    try {
      result = await request("messages", body);
      if (stamp !== view) {
        if (!archive.hidden) browse();
        else if (active === result.conversationId) restore(active);
        return;
      }
      select(result.conversationId);
    } catch (err) {
      if (stamp !== view) return;
      typing.remove();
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
    } finally {
      // The server serializes writes per visitor, including across chat switches.
      pending = false;
      updateComposer();
    }
    // Measure before replacing the dots so a reader browsing history stays put.
    updatePosition();
    typing.remove();
    const reply = renderAnswer(log, result.answer, result.recommendations);
    if (following) {
      // A tall answer should start at its first line. Short answers fit at the bottom.
      log.scrollTop = Math.min(log.scrollHeight - log.clientHeight, reply.offsetTop - 12);
    }
    updatePosition();
    if (panel.hasAttribute("inert")) launcher.classList.add("unread");
  }
})();
