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
  const style = document.createElement("style");
  style.textContent = `
    :host { all:initial; position:fixed; bottom:16px; z-index:2147483000; font:15px/1.45 system-ui,sans-serif; color:#18202b }
    * { box-sizing:border-box } [hidden] { display:none!important }
    section { display:flex; flex-direction:column; overflow:hidden; background:white; border:1px solid #12172a1a; border-radius:10px; box-shadow:0 12px 36px #12172a29; width:min(320px,calc(100vw - 32px)); height:min(440px,calc(100dvh - 96px)); margin-bottom:10px }
    header { display:flex; align-items:center; gap:10px; padding:12px 14px; background:var(--accent); color:var(--on-accent) }
    header span { display:grid; place-items:center; width:32px; height:32px; border-radius:50%; background:#ffffff40; font-weight:600 }
    header div { flex:1; min-width:0 } h2 { font:600 14px/1.25 system-ui; margin:0; overflow:hidden; text-overflow:ellipsis; white-space:nowrap }
    header small { font-size:12px } header small::before { content:""; display:inline-block; background:#079455; width:7px; height:7px; border-radius:50%; margin-right:6px }
    .log { display:flex; flex:1; min-height:0; flex-direction:column; gap:10px; overflow:auto; padding:14px }
    .log p { align-self:flex-start; max-width:85%; margin:0; padding:8px 12px; border:1px solid #12172a1a; border-radius:6px; background:#f4f6f8; font:14px/1.5 system-ui; white-space:pre-wrap; overflow-wrap:anywhere }
    .log .visitor { align-self:flex-end; background:var(--accent); color:var(--on-accent) }
    form { display:flex; gap:8px; padding:10px 12px 0; border-top:1px solid #12172a1a }
    input,button { font:inherit; border-radius:4px } input { height:36px; min-width:0; flex:1; border:1px solid #12172a26; padding:0 10px }
    button { display:grid; place-items:center; border:0; cursor:pointer; background:var(--accent); color:var(--on-accent); width:36px;height:36px } button:disabled { opacity:.5 }
    header button { background:transparent } footer { text-align:center; padding:6px 10px; font:12px system-ui; color:#606878 }
    .launcher { border-radius:50%; width:48px; height:48px; box-shadow:0 4px 12px #12172a33 }
  `;
  root.append(style);
  host.style.setProperty(config.position === "left" ? "left" : "right", "16px");
  host.style.setProperty("--accent", config.primaryColor);
  const channels = config.primaryColor.slice(1).match(/../g).map(hex => {
    const x = parseInt(hex, 16) / 255;
    return x <= 0.04045 ? x / 12.92 : ((x + 0.055) / 1.055) ** 2.4;
  });
  const luminance = channels[0] * .2126 + channels[1] * .7152 + channels[2] * .0722;
  host.style.setProperty("--on-accent", 1.05 / (luminance + .05) >= (luminance + .05) / .059 ? "#fff" : "#12172a");
  function icon(button, label, path) {
    button.setAttribute("aria-label", label);
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", "0 0 24 24");
    svg.setAttribute("width", "20");
    svg.setAttribute("height", "20");
    svg.setAttribute("fill", "none");
    svg.setAttribute("stroke", "currentColor");
    svg.setAttribute("stroke-width", "2");
    const shape = document.createElementNS(svg.namespaceURI, "path");
    shape.setAttribute("d", path);
    svg.append(shape);
    button.replaceChildren(svg);
  }
  function element(tag, parent, text) {
    const node = document.createElement(tag);
    if (text) node.textContent = text;
    parent.append(node);
    return node;
  }
  const panel = element("section", root);
  panel.hidden = true;
  panel.setAttribute("role", "dialog");
  panel.setAttribute("aria-label", config.name);
  const header = element("header", panel);
  element("span", header, config.name.charAt(0).toUpperCase());
  const title = element("div", header);
  element("h2", title, config.name);
  element("small", title, "Online");
  const close = element("button", header);
  const chevron = "M6 9l6 6 6-6";
  const chat = "M21 11.5a9 9 0 0 1-13.3 8L3 21l1.5-4.7A9 9 0 1 1 21 11.5z";
  icon(close, "Minimize chat", chevron);
  const log = element("div", panel);
  log.className = "log";
  log.setAttribute("role", "log");
  element("p", log, config.greeting);
  const form = element("form", panel);
  const input = element("input", form);
  input.placeholder = "Ask a question";
  input.setAttribute("aria-label", "Your question");
  input.maxLength = 1000;
  const send = element("button", form, "Send");
  icon(send, "Send", "M3 3l19 9-19 9 4-9-4-9zm4 9h15");
  element("footer", panel, "Powered by Cortex");
  const launcher = element("button", root, config.name);
  icon(launcher, "Open chat", chat);
  close.onclick = () => launcher.click();
  launcher.className = "launcher";
  if (config.position === "right") launcher.style.marginLeft = "auto";
  launcher.setAttribute("aria-expanded", "false");
  launcher.onclick = () => {
    panel.hidden = !panel.hidden;
    launcher.setAttribute("aria-expanded", String(!panel.hidden));
    icon(launcher, panel.hidden ? "Open chat" : "Close chat", panel.hidden ? chat : chevron);
    if (!panel.hidden) input.focus(); else launcher.focus();
  };
  form.onsubmit = async event => {
    event.preventDefault();
    const question = input.value.trim();
    if (!question || send.disabled) return;
    send.disabled = true;
    input.value = "";
    element("p", log, question).className = "visitor";
    const reply = element("p", log, "Answering…");
    const ask = () => post("messages", { question, session: visitor.session });
    try {
      let response = await ask();
      if (response.status === 401) { visitor = await start(); response = await ask(); }
      if (!response.ok) throw new Error("Answer unavailable");
      reply.textContent = (await response.json()).answer;
    } catch {
      reply.textContent = "The assistant could not answer right now. Please try again later.";
    } finally {
      send.disabled = false;
      log.scrollTop = log.scrollHeight;
    }
  };
})();
