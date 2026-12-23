import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import vm from "node:vm";
import { webcrypto } from "node:crypto";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const rootDir = path.resolve(__dirname, "..");

const indexHtml = fs.readFileSync(path.join(rootDir, "index.html"), "utf8");
const scriptMatch = indexHtml.match(/<script>([\s\S]*?)<\/script>/);
assert.ok(scriptMatch, "Inline <script> tag must exist in index.html");
const scriptSource = scriptMatch[1];

function testStaticHtmlAndI18n() {
  assert.ok(indexHtml.includes("Content-Security-Policy"), "CSP meta tag missing");
  assert.ok(indexHtml.includes("default-src 'none'"), "CSP default-src 'none' missing");
  assert.ok(!/innerHTML/i.test(indexHtml), "innerHTML is forbidden");
  assert.ok(!/\beval\s*\(/i.test(indexHtml), "eval() is forbidden");

  const dataI18nKeys = [...new Set([...indexHtml.matchAll(/data-i18n="([^"]+)"/g)].map((m) => m[1]))];
  assert.ok(dataI18nKeys.length >= 38, "Expected at least 38 data-i18n DOM hooks");

  const enBlock = indexHtml.match(/en:\s*\{([\s\S]*?)\n\s*\},\s*\n\s*ru:/)?.[1];
  const ruBlock = indexHtml.match(/ru:\s*\{([\s\S]*?)\n\s*\},\s*\n\s*uk:/)?.[1];
  const ukBlock = indexHtml.match(/uk:\s*\{([\s\S]*?)\n\s*\}\s*\n\s*\};/)?.[1];
  assert.ok(enBlock && ruBlock && ukBlock, "I18N en, ru, and uk blocks must exist");

  const extractKeys = (block) =>
    [...block.matchAll(/^\s*([a-zA-Z0-9_]+):/gm)].map((m) => m[1]).sort();
  const enKeys = extractKeys(enBlock);
  const ruKeys = extractKeys(ruBlock);
  const ukKeys = extractKeys(ukBlock);

  assert.deepEqual(enKeys, ruKeys, "I18N.en and I18N.ru must have identical keys");
  assert.deepEqual(ruKeys, ukKeys, "I18N.ru and I18N.uk must have identical keys");
  for (const key of dataI18nKeys) {
    assert.ok(enKeys.includes(key), `Missing I18N key for data-i18n="${key}"`);
  }
  assert.ok(!indexHtml.includes("copy-email-btn"), "copy-email-btn must be removed");
  assert.ok(!indexHtml.includes('data-external="email"'), "email external button must be removed");
  assert.ok(!/mailto:|copyPublic/i.test(indexHtml), "email/copyPublic must be removed from index.html");
  assert.ok(!/[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/i.test(indexHtml), "index.html must not contain embedded email addresses");
  assert.ok(ukBlock.includes('presetReadable: "12 · Читабельний"'), "uk.presetReadable must be updated");
  const aboutActionsBlocks = [...indexHtml.matchAll(/<div class="about-actions">([\s\S]*?)<\/div>/g)].map((m) => m[1]);
  assert.ok(aboutActionsBlocks[0] && aboutActionsBlocks[0].includes('data-external="kofi"'), "Ko-fi button must be in the first About actions row");
}

function createMockDomSandbox({ savedLang = null, savedSettings = null, navLang = "en-US", isDesktop = true } = {}) {
  class MockClassList {
    constructor() {
      this._set = new Set();
    }
    add(...tokens) {
      for (const t of tokens) this._set.add(t);
    }
    remove(...tokens) {
      for (const t of tokens) this._set.delete(t);
    }
    toggle(token, force) {
      if (force === undefined) {
        if (this._set.has(token)) {
          this._set.delete(token);
          return false;
        }
        this._set.add(token);
        return true;
      }
      if (force) {
        this._set.add(token);
        return true;
      }
      this._set.delete(token);
      return false;
    }
    contains(token) {
      return this._set.has(token);
    }
  }

  class MockElement {
    constructor(tagName, id = "", attrs = {}) {
      this.tagName = tagName.toUpperCase();
      this.id = id;
      this.attrs = { ...attrs };
      this.dataset = {};
      for (const [k, v] of Object.entries(attrs)) {
        if (k.startsWith("data-")) {
          const camel = k.slice(5).replace(/-([a-z])/g, (_, ch) => ch.toUpperCase());
          this.dataset[camel] = v;
        }
      }
      this.classList = new MockClassList();
      if (attrs.class) {
        for (const cls of attrs.class.split(/\s+/).filter(Boolean)) {
          this.classList.add(cls);
        }
      }
      this.style = {};
      this.children = [];
      this.listeners = new Map();
      this._textContent = "";
      this.value = attrs.value ?? "";
      this.checked = attrs.checked ?? false;
      this.type = attrs.type ?? "";
      this.title = attrs.title ?? "";
      this.isContentEditable = false;
    }
    get textContent() {
      return this._textContent + this.children.map((c) => c.textContent).join("");
    }
    set textContent(val) {
      this._textContent = String(val);
      this.children = [];
    }
    appendChild(child) {
      this.children.push(child);
      return child;
    }
    removeChild(child) {
      const idx = this.children.indexOf(child);
      if (idx >= 0) this.children.splice(idx, 1);
    }
    setAttribute(name, value) {
      this.attrs[name] = String(value);
      if (name === "type") this.type = String(value);
    }
    removeAttribute(name) {
      delete this.attrs[name];
    }
    getAttribute(name) {
      return Object.prototype.hasOwnProperty.call(this.attrs, name) ? this.attrs[name] : null;
    }
    addEventListener(type, fn) {
      if (!this.listeners.has(type)) this.listeners.set(type, []);
      this.listeners.get(type).push(fn);
    }
    dispatchEvent(event) {
      const list = this.listeners.get(event.type) || [];
      for (const fn of list) fn(event);
    }
    click() {
      this.dispatchEvent({ type: "click", preventDefault() {} });
    }
    select() {}
  }

  const byId = new Map();
  const allElements = [];
  const reg = (el) => {
    allElements.push(el);
    if (el.id) byId.set(el.id, el);
    return el;
  };

  reg(new MockElement("h1", "", { "data-i18n": "heading" }));
  const appVersionBadge = reg(new MockElement("span", "app-version", { class: "version-pill" }));
  reg(new MockElement("p", "subtitle-text", { "data-i18n": "subtitleWeb" }));
  const captureWrap = reg(new MockElement("label", "capture-wrap", { class: "check-label hidden" }));
  const optCaptureShield = reg(new MockElement("input", "opt-capture-shield", { type: "checkbox" }));
  reg(new MockElement("span", "", { "data-i18n": "captureShield" }));
  const langSwitch = reg(new MockElement("div", "", { class: "lang-switch" }));
  const langEnBtn = reg(new MockElement("button", "", { class: "lang-btn", "data-lang": "en" }));
  const langRuBtn = reg(new MockElement("button", "", { class: "lang-btn", "data-lang": "ru" }));
  const langUkBtn = reg(new MockElement("button", "", { class: "lang-btn", "data-lang": "uk" }));
  const themeBtn = reg(new MockElement("button", "theme-btn", { class: "btn btn-sm" }));
  const aboutBtn = reg(new MockElement("button", "about-btn", { class: "btn btn-sm icon-btn", "aria-pressed": "false" }));
  const aboutBackBtn = reg(new MockElement("button", "about-back-btn", { class: "btn btn-sm", "data-i18n": "aboutBack" }));
  const panelGenerator = reg(new MockElement("div", "panel-generator", { class: "tab-panel" }));
  const panelAbout = reg(new MockElement("div", "panel-about", { class: "tab-panel hidden" }));
  const aboutVersionPill = reg(new MockElement("span", "about-version-pill"));
  const extGithubBtn = reg(new MockElement("button", "", { "data-external": "github", "data-i18n": "aboutOpenGithub" }));
  const extReleasesBtn = reg(new MockElement("button", "", { "data-external": "releases", "data-i18n": "aboutCheckUpdates" }));
  const extIssuesBtn = reg(new MockElement("button", "", { "data-external": "issues", "data-i18n": "aboutReportIssue" }));
  const extKofiBtn = reg(new MockElement("button", "", { "data-external": "kofi" }));
  const presetBalance = reg(new MockElement("button", "", { class: "btn btn-sm preset-btn", "data-preset": "balance", "data-i18n": "presetBalance" }));
  const presetMax = reg(new MockElement("button", "", { class: "btn btn-sm preset-btn", "data-preset": "max", "data-i18n": "presetMax" }));
  const presetReadable = reg(new MockElement("button", "", { class: "btn btn-sm preset-btn", "data-preset": "readable", "data-i18n": "presetReadable" }));
  const presetPin = reg(new MockElement("button", "", { class: "btn btn-sm preset-btn", "data-preset": "pin", "data-i18n": "presetPin" }));
  const batchBtn = reg(new MockElement("button", "batch-btn", { class: "btn btn-sm batch-btn", "data-i18n": "batchBtn" }));
  const passwordDisplay = reg(new MockElement("div", "password-display", { class: "password-box" }));
  const maskBtn = reg(new MockElement("button", "mask-btn", { class: "btn btn-mask", "data-i18n": "maskHide" }));
  const regenBtn = reg(new MockElement("button", "regen-btn", { class: "btn", "data-i18n": "regen" }));
  const copyBtn = reg(new MockElement("button", "copy-btn", { class: "btn btn-primary btn-copy", "data-i18n": "copy" }));
  reg(new MockElement("div", "strength-bar", { class: "bar-fill" }));
  const strengthLabel = reg(new MockElement("span", "strength-label"));
  const entropyBits = reg(new MockElement("span", "entropy-bits"));
  const clipStrip = reg(new MockElement("div", "clip-strip", { class: "clip-strip hidden" }));
  const clipBadge = reg(new MockElement("span", "clip-badge", { class: "badge hidden", "data-i18n": "clipBadge" }));
  const clipStatus = reg(new MockElement("span", "clip-status"));
  const clearClipBtn = reg(new MockElement("button", "clear-clip-btn", { class: "btn btn-sm hidden", "data-i18n": "clearClip" }));
  const lengthRange = reg(new MockElement("input", "length-range", { type: "range", value: "16" }));
  const lengthVal = reg(new MockElement("span", "length-val"));
  const optUpper = reg(new MockElement("input", "opt-upper", { type: "checkbox", checked: true }));
  const optLower = reg(new MockElement("input", "opt-lower", { type: "checkbox", checked: true }));
  const optDigits = reg(new MockElement("input", "opt-digits", { type: "checkbox", checked: true }));
  const optSymbols = reg(new MockElement("input", "opt-symbols", { type: "checkbox", checked: true }));
  const optNoAmbiguous = reg(new MockElement("input", "opt-no-ambiguous", { type: "checkbox", checked: false }));
  reg(new MockElement("span", "", { "data-i18n": "lengthLabel" }));
  reg(new MockElement("span", "", { "data-i18n": "optUpper" }));
  reg(new MockElement("span", "", { "data-i18n": "optLower" }));
  reg(new MockElement("span", "", { "data-i18n": "optDigits" }));
  reg(new MockElement("span", "", { "data-i18n": "optSymbols" }));
  reg(new MockElement("span", "", { "data-i18n": "optNoAmbiguous" }));
  reg(new MockElement("div", "", { "data-i18n": "shortcutHint" }));
  reg(new MockElement("section", "batch-card", { class: "card hidden" }));
  reg(new MockElement("div", "batch-list", { class: "list" }));
  reg(new MockElement("button", "hide-batch-btn", { "data-i18n": "hideBatch" }));
  reg(new MockElement("section", "history-card", { class: "card hidden" }));
  reg(new MockElement("div", "history-list", { class: "list" }));
  reg(new MockElement("button", "clear-history-btn", { "data-i18n": "clearHistory" }));

  const docListeners = new Map();
  const documentElement = new MockElement("html", "", { lang: "ru" });
  const document = {
    documentElement,
    body: new MockElement("body"),
    title: "Генератор паролей",
    activeElement: null,
    getElementById: (id) => byId.get(id) || null,
    querySelector: (sel) => {
      if (sel === ".lang-switch") return langSwitch;
      return null;
    },
    querySelectorAll: (sel) => {
      if (sel === ".preset-btn") return [presetBalance, presetMax, presetReadable, presetPin];
      if (sel === ".lang-btn") return [langEnBtn, langRuBtn, langUkBtn];
      if (sel === "[data-external]") return [extGithubBtn, extReleasesBtn, extIssuesBtn, extKofiBtn];
      if (sel === "[data-i18n]") return allElements.filter((el) => el.getAttribute("data-i18n") !== null);
      return [];
    },
    createElement: (tag) => new MockElement(tag),
    addEventListener: (type, fn) => {
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push(fn);
    },
    dispatchKeydown: (opts) => {
      let prevented = false;
      const ev = {
        repeat: Boolean(opts.repeat),
        ctrlKey: false,
        metaKey: false,
        altKey: false,
        key: opts.key || "",
        code: opts.code || "",
        preventDefault() {
          prevented = true;
        }
      };
      for (const fn of docListeners.get("keydown") || []) fn(ev);
      return prevented;
    },
    execCommand: () => false
  };

  const postedMessages = [];
  const webviewListeners = [];
  const storage = new Map();
  if (savedLang) storage.set("arvpass_lang", savedLang);
  if (savedSettings) storage.set("arvpass_settings", JSON.stringify(savedSettings));

  const windowObj = {
    document,
    crypto: webcrypto,
    navigator: { language: navLang },
    localStorage: {
      getItem: (k) => (storage.has(k) ? storage.get(k) : null),
      setItem: (k, v) => storage.set(k, String(v))
    },
    matchMedia: () => ({ matches: false }),
    chrome: isDesktop
      ? {
          webview: {
            postMessage: (msg) => postedMessages.push(JSON.parse(JSON.stringify(msg))),
            addEventListener: (type, fn) => {
              if (type === "message") webviewListeners.push(fn);
            }
          }
        }
      : undefined
  };
  windowObj.window = windowObj;

  const timers = [];
  const sandbox = {
    window: windowObj,
    document,
    navigator: windowObj.navigator,
    crypto: webcrypto,
    Uint32Array,
    Uint8Array,
    Array,
    Map,
    Math,
    String,
    parseInt,
    setTimeout: (fn) => {
      timers.push(fn);
      return timers.length;
    },
    clearTimeout: () => {},
    setInterval: () => 1,
    clearInterval: () => {},
    Error
  };

  vm.runInNewContext(scriptSource, sandbox, { filename: "index.html" });

  return {
    document,
    windowObj,
    storage,
    postedMessages,
    emitHostMessage: (data) => {
      for (const fn of webviewListeners) fn({ data });
    },
    elements: {
      appVersionBadge,
      aboutVersionPill,
      langEnBtn,
      langRuBtn,
      langUkBtn,
      aboutBtn,
      aboutBackBtn,
      panelGenerator,
      panelAbout,
      extGithubBtn,
      extReleasesBtn,
      extIssuesBtn,
      extKofiBtn,
      themeBtn,
      captureWrap,
      optCaptureShield,
      presetBalance,
      presetReadable,
      presetPin,
      batchBtn,
      passwordDisplay,
      maskBtn,
      regenBtn,
      copyBtn,
      strengthLabel,
      entropyBits,
      clipStrip,
      clipBadge,
      clipStatus,
      clearClipBtn,
      lengthRange,
      lengthVal,
      optUpper,
      optLower,
      optDigits,
      optSymbols,
      optNoAmbiguous
    },
    MockElement
  };
}

function testRuntimeUiBehavior() {
  // 1. Default English startup & language switching (EN / RU / UA)
  const env = createMockDomSandbox({ savedLang: null, navLang: "ru-RU" });
  assert.equal(env.postedMessages.length, 1, "Only {type:'ready'} must be posted on startup without explicit savedLang");
  assert.deepEqual(env.postedMessages[0], { type: "ready" });
  assert.equal(env.document.documentElement.lang, "en", "Default startup language must be English");
  assert.equal(env.document.title, "ArvPass — Secure Password Generator");

  env.emitHostMessage({ type: "hostInfo", desktop: true, captureProtectionSupported: true, systemLang: "en", appVersion: "1.2.1" });
  assert.equal(env.elements.appVersionBadge.textContent, "v1.2.1", "UI must display appVersion from hostInfo");
  assert.equal(env.elements.aboutVersionPill.textContent, "Current version (v1.2.1)");

  env.elements.langUkBtn.click();
  assert.equal(env.document.documentElement.lang, "uk");
  assert.equal(env.document.title, "ArvPass — Безпечний генератор паролів");
  assert.equal(env.elements.presetReadable.textContent, "12 · Читабельний");
  assert.equal(env.elements.aboutVersionPill.textContent, "Поточна версія (v1.2.1)");

  // 2. Explicit switch to Russian sends setLanguage
  env.elements.langRuBtn.click();
  assert.equal(env.document.documentElement.lang, "ru");
  assert.equal(env.document.title, "ArvPass — Безопасный генератор паролей");
  assert.ok(
    env.postedMessages.some((m) => m.type === "setLanguage" && m.lang === "ru"),
    "Switching language must notify desktopHost"
  );

  // Switch back to English and verify English controls
  env.elements.langEnBtn.click();
  assert.equal(env.document.documentElement.lang, "en");
  assert.equal(env.elements.aboutBtn.title, "About");

  // 3. Theme toggle notifies desktopHost
  env.elements.themeBtn.click();
  assert.ok(
    env.postedMessages.some((m) => m.type === "setTheme" && m.theme === "dark"),
    "Theme switch must post setTheme to desktopHost"
  );

  // Switch to RU for legacy status assertions below
  env.elements.langRuBtn.click();

  // 4. Honest copyResult & failure handling
  const initialCopyText = env.elements.copyBtn.textContent;
  env.elements.copyBtn.click();
  assert.equal(env.elements.copyBtn.textContent, initialCopyText, "Copy button must wait for host copyResult");
  const copyMsg = env.postedMessages.find((m) => m.type === "copy");
  assert.ok(copyMsg && typeof copyMsg.requestId === "number", "Copy message must include numeric requestId");

  env.emitHostMessage({ type: "copyResult", requestId: copyMsg.requestId, ok: false });
  env.emitHostMessage({ type: "clipboardState", secondsLeft: 20, cleared: false, skippedMismatch: false, failed: true, op: "copy" });
  assert.equal(env.elements.copyBtn.textContent, initialCopyText, "Failed copy must not show Copied");
  assert.equal(env.elements.clipStatus.textContent, "Не удалось скопировать в буфер обмена");
  assert.equal(env.elements.clearClipBtn.classList.contains("hidden"), false, "Clear button must stay visible when previous clipboard timer is active");

  env.elements.copyBtn.click();
  const copyMsg2 = env.postedMessages.filter((m) => m.type === "copy")[1];
  env.emitHostMessage({ type: "copyResult", requestId: copyMsg2.requestId, ok: true });
  assert.equal(env.elements.copyBtn.textContent, "Скопировано ✓", "Confirmed copyResult ok=true must show Copied");

  env.emitHostMessage({ type: "clipboardState", secondsLeft: 0, cleared: false, skippedMismatch: false, failed: true, op: "clear" });
  assert.equal(env.elements.clipStatus.textContent, "Не удалось очистить буфер обмена");

  // 5. Fixed-length masking hides password length
  env.elements.presetPin.click();
  const pinRaw = env.elements.passwordDisplay.textContent;
  assert.equal(pinRaw.length, 6, "PIN preset must generate 6 digits");
  env.elements.maskBtn.click();
  assert.equal(env.elements.passwordDisplay.textContent, "••••••••••••", "Masked PIN must use fixed 12-dot mask");
  env.elements.presetBalance.click();
  assert.equal(env.elements.passwordDisplay.textContent, "••••••••••••", "Masked 16-char password must use same fixed 12-dot mask");
  env.elements.maskBtn.click();

  // 6. Hotkeys work on range slider, blocked on text input
  env.document.activeElement = env.elements.lengthRange;
  const beforeR = env.elements.passwordDisplay.textContent;
  const handledOnRange = env.document.dispatchKeydown({ key: "r", code: "KeyR" });
  assert.equal(handledOnRange, true, "KeyR must be handled when focus is on range slider");
  assert.notEqual(env.elements.passwordDisplay.textContent, beforeR, "Password must regenerate on KeyR");

  const handledRepeat = env.document.dispatchKeydown({ key: "r", code: "KeyR", repeat: true });
  assert.equal(handledRepeat, false, "Repeated KeyR must be ignored to protect session history");

  env.document.activeElement = new env.MockElement("input", "tmp", { type: "text" });
  const handledOnText = env.document.dispatchKeydown({ key: "r", code: "KeyR" });
  assert.equal(handledOnText, false, "KeyR must be ignored inside text inputs");
  env.document.activeElement = null;

  // 7. Entropy calculations & character class guarantees
  env.elements.presetPin.click();
  assert.equal(env.elements.entropyBits.textContent, "20 бит", "6-digit PIN entropy must round to 20 bits");

  env.elements.presetBalance.click();
  assert.equal(env.elements.entropyBits.textContent, "103 бит", "16-char 4-class (88 chars) entropy must round to 103 bits");

  env.elements.presetReadable.click();
  for (let i = 0; i < 100; i++) {
    env.elements.regenBtn.click();
    const pw = env.elements.passwordDisplay.textContent;
    assert.equal(pw.length, 12);
    assert.ok(/[A-Z]/.test(pw), "Must contain uppercase");
    assert.ok(/[a-z]/.test(pw), "Must contain lowercase");
    assert.ok(/[0-9]/.test(pw), "Must contain digit");
    assert.ok(!/[0Oo1lI|]/.test(pw), `Readable preset must exclude ambiguous chars: ${pw}`);
  }

  // 8. About toggle via 'i' button, hotkey suppression, external links (no email), and back/Escape
  env.elements.aboutBtn.click();
  assert.equal(env.elements.panelGenerator.classList.contains("hidden"), true);
  assert.equal(env.elements.panelAbout.classList.contains("hidden"), false);
  assert.equal(env.elements.aboutBtn.classList.contains("active"), true);

  const pwBeforeAboutKey = env.elements.passwordDisplay.textContent;
  assert.equal(env.document.dispatchKeydown({ key: "r", code: "KeyR" }), false, "Generator hotkeys must be suppressed on About view");
  assert.equal(env.elements.passwordDisplay.textContent, pwBeforeAboutKey);

  env.elements.extGithubBtn.click();
  env.elements.extReleasesBtn.click();
  env.elements.extKofiBtn.click();
  assert.ok(env.postedMessages.some((m) => m.type === "openExternal" && m.target === "github"));
  assert.ok(env.postedMessages.some((m) => m.type === "openExternal" && m.target === "releases"));
  assert.ok(env.postedMessages.some((m) => m.type === "openExternal" && m.target === "kofi"));

  env.elements.aboutBackBtn.click();
  assert.equal(env.elements.panelGenerator.classList.contains("hidden"), false);
  assert.equal(env.elements.panelAbout.classList.contains("hidden"), true);
  assert.equal(env.elements.aboutBtn.classList.contains("active"), false);

  env.elements.aboutBtn.click();
  assert.equal(env.document.dispatchKeydown({ key: "Escape", code: "Escape" }), true, "Escape must return from About view");
  assert.equal(env.elements.panelGenerator.classList.contains("hidden"), false);
  assert.equal(env.elements.panelAbout.classList.contains("hidden"), true);

  // 9. Desktop settings hydration via hostInfo.settings & saveSettings persistence
  const deskEnv = createMockDomSandbox({ isDesktop: true });
  deskEnv.emitHostMessage({
    type: "hostInfo",
    desktop: true,
    captureProtectionSupported: true,
    systemLang: "ru",
    appVersion: "1.2.1",
    settings: {
      lang: "uk",
      theme: "dark",
      captureProtection: true,
      length: 20,
      upper: true,
      lower: true,
      digits: true,
      symbols: false,
      noAmbiguous: true,
      masked: true
    }
  });
  assert.equal(deskEnv.document.documentElement.lang, "uk", "Desktop must restore saved language");
  assert.equal(deskEnv.document.documentElement.getAttribute("data-theme"), "dark", "Desktop must restore saved theme");
  assert.equal(deskEnv.elements.optCaptureShield.checked, true, "Desktop must restore captureProtection");
  assert.equal(deskEnv.elements.lengthRange.value, "20", "Desktop must restore saved length");
  assert.equal(deskEnv.elements.optSymbols.checked, false, "Desktop must restore symbols checkbox");
  assert.equal(deskEnv.elements.optNoAmbiguous.checked, true, "Desktop must restore noAmbiguous checkbox");
  assert.equal(deskEnv.elements.passwordDisplay.textContent, "••••••••••••", "Desktop must restore masked state");
  assert.equal(deskEnv.postedMessages.filter((m) => m.type === "saveSettings").length, 0, "Hydrating hostInfo must not echo saveSettings");

  deskEnv.elements.lengthRange.value = "28";
  deskEnv.elements.lengthRange.dispatchEvent({ type: "input" });
  const dragMsg = deskEnv.postedMessages.find((m) => m.type === "saveSettings");
  assert.ok(dragMsg && dragMsg.persist === false && dragMsg.settings.length === 28, "Slider input must defer persist");
  deskEnv.elements.lengthRange.dispatchEvent({ type: "change" });
  const commitMsg = deskEnv.postedMessages.filter((m) => m.type === "saveSettings")[1];
  assert.ok(commitMsg && commitMsg.persist === true && commitMsg.settings.length === 28, "Slider change must persist immediately");

  // 10. Web standalone localStorage settings persistence
  const webEnv = createMockDomSandbox({
    isDesktop: false,
    savedSettings: {
      lang: "ru",
      theme: "dark",
      length: 24,
      upper: true,
      lower: false,
      digits: true,
      symbols: false,
      noAmbiguous: true,
      masked: false
    }
  });
  assert.equal(webEnv.document.documentElement.lang, "ru");
  assert.equal(webEnv.document.documentElement.getAttribute("data-theme"), "dark");
  assert.equal(webEnv.elements.lengthRange.value, "24");
  assert.equal(webEnv.elements.optLower.checked, false);
  assert.equal(webEnv.elements.optSymbols.checked, false);
  assert.equal(webEnv.elements.optNoAmbiguous.checked, true);
  assert.equal(webEnv.elements.passwordDisplay.textContent.length, 24);
  webEnv.elements.optNoAmbiguous.checked = false;
  webEnv.elements.optNoAmbiguous.dispatchEvent({ type: "change" });
  const stored = JSON.parse(webEnv.storage.get("arvpass_settings"));
  assert.equal(stored.noAmbiguous, false);
  assert.equal(stored.lang, "ru");
  assert.equal(stored.theme, "dark");
}

function testAntiCheatAndAvSafety() {
  const csFiles = fs.readdirSync(path.join(rootDir, "desktop"))
    .filter((f) => f.endsWith(".cs"))
    .map((f) => ({ name: f, content: fs.readFileSync(path.join(rootDir, "desktop", f), "utf8") }));

  const forbiddenApis = [
    "OpenProcess",
    "ReadProcessMemory",
    "WriteProcessMemory",
    "VirtualAllocEx",
    "CreateRemoteThread",
    "SetWindowsHookEx",
    "GetAsyncKeyState",
    "Process.GetProcesses",
    "Process.GetProcessById",
    "Process.Start",
    "HttpClient",
    "WebClient",
    "TcpClient"
  ];

  for (const file of csFiles) {
    for (const api of forbiddenApis) {
      assert.ok(!file.content.includes(api), `Forbidden API '${api}' found in desktop/${file.name}`);
    }
    assert.ok(!/mailto:|copyPublic/i.test(file.content), `Removed email/copyPublic reference found in desktop/${file.name}`);
    assert.ok(!/[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/i.test(file.content), `Embedded email address found in desktop/${file.name}`);
  }

  const manifest = fs.readFileSync(path.join(rootDir, "desktop", "app.manifest"), "utf8");
  assert.ok(manifest.includes('level="asInvoker"'), "Manifest must specify asInvoker");
  assert.ok(manifest.includes('uiAccess="false"'), "Manifest must specify uiAccess=false");

  const csproj = fs.readFileSync(path.join(rootDir, "desktop", "ArvPass.csproj"), "utf8");
  for (const tag of [
    "<AssemblyName>ArvPass</AssemblyName>",
    "<RootNamespace>ArvPass</RootNamespace>",
    "<Product>ArvPass</Product>",
    "<Version>",
    "<Description>",
    "<ApplicationManifest>app.manifest</ApplicationManifest>",
    "<IncludeSourceRevisionInInformationalVersion>false</IncludeSourceRevisionInInformationalVersion>",
    "<Deterministic>true</Deterministic>",
    "<DebugType>none</DebugType>",
    "<DebugSymbols>false</DebugSymbols>"
  ]) {
    assert.ok(csproj.includes(tag), `csproj missing ${tag}`);
  }
  assert.ok(indexHtml.includes('id="app-version"'), "index.html must include app-version badge");

  const buildScript = fs.readFileSync(path.join(rootDir, "build.ps1"), "utf8");
  assert.ok(!buildScript.includes("IncludeNativeLibrariesForSelfExtract=true"), "build.ps1 must not self-extract native DLLs into TEMP");
  assert.ok(buildScript.includes('"ArvPass.exe"'), "build.ps1 must output ArvPass.exe");

  const icoPath = path.join(rootDir, "desktop", "app.ico");
  assert.ok(fs.existsSync(icoPath), "desktop/app.ico must exist");
  const ico = fs.readFileSync(icoPath);
  assert.ok(ico.length > 22, "desktop/app.ico is too small");
  assert.equal(ico.readUInt16LE(0), 0, "ICO reserved header must be 0");
  assert.equal(ico.readUInt16LE(2), 1, "ICO type must be 1");
  const frameCount = ico.readUInt16LE(4);
  assert.ok(frameCount >= 7, `Expected >= 7 ICO frames, got ${frameCount}`);
  let has256Frame = false;
  for (let i = 0; i < frameCount; i++) {
    const entryOffset = 6 + i * 16;
    if (ico[entryOffset] === 0 && ico[entryOffset + 1] === 0) {
      has256Frame = true;
    }
  }
  assert.ok(has256Frame, "desktop/app.ico must include a 256x256 frame");
  assert.ok(csproj.includes("<ApplicationIcon>app.ico</ApplicationIcon>"), "csproj must set ApplicationIcon");
  assert.ok(indexHtml.includes('<link rel="icon" type="image/svg+xml" href="data:image/svg+xml,'), "index.html must include inline SVG favicon");

  const mainFormCs = fs.readFileSync(path.join(rootDir, "desktop", "MainForm.cs"), "utf8");
  assert.ok(mainFormCs.includes("CoreWebView2EnvironmentOptions"), "MainForm.cs must configure CoreWebView2EnvironmentOptions");
  assert.ok(mainFormCs.includes("allowSingleSignOnUsingOSPrimaryAccount: false"), "MainForm.cs must disable OS primary account SSO");
  assert.ok(mainFormCs.includes('--host-resolver-rules=\\"MAP * ~NOTFOUND\\"'), "MainForm.cs must block DNS resolution in WebView2");
  assert.ok(mainFormCs.includes("ExternalLinkAllowlist"), "MainForm.cs must enforce ExternalLinkAllowlist");
  assert.ok(mainFormCs.includes("ShellExecuteW"), "MainForm.cs must use ShellExecuteW for allowlisted browser links");
  assert.ok(mainFormCs.includes("DefaultDllImportSearchPaths(DllImportSearchPath.System32)"), "MainForm.cs must restrict Win32 DLL search paths to System32");
  assert.ok(mainFormCs.includes("SystemEvents.SessionSwitch"), "MainForm.cs must clear clipboard on session lock/logoff");
  assert.ok(mainFormCs.includes("SystemEvents.PowerModeChanged"), "MainForm.cs must clear clipboard on system suspend");
  assert.ok(mainFormCs.includes("MaxClipboardTextLength"), "MainForm.cs must bound IPC copy payload length");
  assert.ok(mainFormCs.includes("IsReparsePoint"), "MainForm.cs must guard temp directory cleanup against reparse points");

  const appSettingsCs = fs.readFileSync(path.join(rootDir, "desktop", "AppSettings.cs"), "utf8");
  assert.ok(appSettingsCs.includes("IsReparsePoint"), "AppSettings.cs must guard settings I/O against reparse points");

  const clipboardCs = fs.readFileSync(path.join(rootDir, "desktop", "SecureClipboard.cs"), "utf8");
  assert.ok(clipboardCs.includes("DefaultDllImportSearchPaths(DllImportSearchPath.System32)"), "SecureClipboard.cs must restrict Win32 DLL search paths to System32");
  assert.ok(clipboardCs.includes("Clipboard Viewer Ignore"), "SecureClipboard.cs must register Clipboard Viewer Ignore format");
  const clearNowBlock = clipboardCs.match(/public static bool ClearNow[\s\S]*?\n    \}/)?.[0] || "";
  assert.ok(clearNowBlock.indexOf("EmptyClipboard()") < clearNowBlock.indexOf("ClearTrackedHash()"), "ClearNow must clear tracked hash only after EmptyClipboard succeeds");

  const releaseWorkflow = fs.readFileSync(path.join(rootDir, ".github", "workflows", "release.yml"), "utf8");
  assert.ok(releaseWorkflow.includes("actions/attest-build-provenance@"), "release.yml must emit SLSA build provenance attestations");
}

testStaticHtmlAndI18n();
testRuntimeUiBehavior();
testAntiCheatAndAvSafety();
console.log("ALL_UI_AND_SAFETY_TESTS_OK");
