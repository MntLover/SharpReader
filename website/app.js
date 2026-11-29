const REPOSITORY = "kingstacker/Libzora";
const RELEASE_PAGE = `https://github.com/${REPOSITORY}/releases/latest`;
const RELEASE_API = `https://api.github.com/repos/${REPOSITORY}/releases/latest`;
const SITE_RELEASE_JSON = "_release.json";

const LANGUAGE_CODES = ["zh-CN", "zh-Hant", "en-US", "ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR"];
const DEFAULT_LANGUAGE = "zh-CN";
const LANGUAGE_STORAGE_KEY = "libzora-site-language";
const translationCache = new Map();
let currentCopy = {};


const assetMatchers = {
  "windows-installer": /-win-x64-setup\.exe$/i,
  "windows-portable": /-win-x64-portable\.zip$/i,
  "linux-deb-x64": /_amd64\.deb$/i,
  "linux-deb-arm64": /_arm64\.deb$/i,
  "linux-tar-x64": /-linux-x64\.tar\.gz$/i,
  "linux-tar-arm64": /-linux-arm64\.tar\.gz$/i,
  "mac-arm64": /-osx-arm64\.dmg$/i,
  "mac-x64": /-osx-x64\.dmg$/i,
  checksums: /^SHA256SUMS\.txt$/i,
  "update-manifest": /^update-manifest\.json$/i
};

let currentLanguage = DEFAULT_LANGUAGE;
let latestRelease = null;
let releaseFailed = false;

function normalizeLanguage(language) {
  const code = String(language || "").trim().replace("_", "-");
  if (code === "zh" || code === "zh-CN" || code === "zh-Hans") return "zh-CN";
  if (/^zh-(TW|HK|MO)$/i.test(code) || code === "zh-Hant") return "zh-Hant";
  if (code === "en" || code === "en-US") return "en-US";
  return LANGUAGE_CODES.includes(code) ? code : "";
}

function matchPreferredLanguage() {
  const requested = new URLSearchParams(window.location.search).get("lang");
  const fromUrl = normalizeLanguage(requested);
  if (fromUrl) return fromUrl;

  try {
    const stored = normalizeLanguage(window.localStorage.getItem(LANGUAGE_STORAGE_KEY));
    if (stored) return stored;
  } catch {
    // Local storage is optional.
  }

  const preferred = (navigator.languages && navigator.languages.length
    ? navigator.languages
    : [navigator.language || ""]).map(normalizeLanguage).filter(Boolean);
  return preferred[0] || DEFAULT_LANGUAGE;
}

function getStoredLanguage() {
  return matchPreferredLanguage();
}

async function loadTranslations(language) {
  if (translationCache.has(language)) return translationCache.get(language);
  try {
    const response = await fetch(`i18n/${language}.json`, { cache: "no-cache" });
    if (response.ok) {
      const copy = await response.json();
      translationCache.set(language, copy);
      return copy;
    }
  } catch {
    // Fall back to English below.
  }
  if (language !== "en-US") return loadTranslations("en-US");
  return {};
}

function applyChangelogLanguage() {
  const preferredLanguage = currentLanguage.startsWith("zh") ? "zh" : "en";
  document.querySelectorAll("[data-changelog-item]").forEach((item) => {
    const variants = Array.from(item.querySelectorAll("[data-changelog-lang]"));
    if (variants.length === 0) return;
    const preferred = variants.find((variant) => variant.dataset.changelogLang === preferredLanguage);
    const fallback = variants.find((variant) => variant.dataset.changelogLang === "zh") || variants[0];
    variants.forEach((variant) => {
      variant.hidden = variant !== (preferred || fallback);
    });
  });

  document.querySelectorAll("[data-changelog-link]").forEach((link) => {
    link.href = preferredLanguage === "en"
      ? "https://github.com/kingstacker/Libzora/blob/master/CHANGELOG.en.md"
      : "https://github.com/kingstacker/Libzora/blob/master/CHANGELOG.md";
  });
}

function applyLocalizedImages() {
  const languageSuffix = currentLanguage.startsWith("zh") ? "Zh" : "En";
  document.querySelectorAll("[data-src-zh], [data-src-en]").forEach((element) => {
    const localizedSource = element.dataset[`src${languageSuffix}`];
    if (localizedSource) element.src = localizedSource;
  });
  document.querySelectorAll("[data-srcset-zh], [data-srcset-en]").forEach((element) => {
    const localizedSourceSet = element.dataset[`srcset${languageSuffix}`];
    if (localizedSourceSet) element.srcset = localizedSourceSet;
  });
}

async function applyLanguage(language, { persist = true } = {}) {
  currentLanguage = normalizeLanguage(language) || DEFAULT_LANGUAGE;
  currentCopy = await loadTranslations(currentLanguage);
  const copy = currentCopy;

  document.documentElement.lang = currentLanguage;
  document.querySelectorAll("[data-i18n]").forEach((element) => {
    const key = element.dataset.i18n;
    if (copy[key]) element.textContent = copy[key];
  });
  document.querySelectorAll("[data-changelog-date]").forEach((element) => {
    const date = formatReleaseDate(element.dataset.changelogDate);
    if (date) element.textContent = date;
  });
  document.querySelectorAll("[data-i18n-alt]").forEach((element) => {
    const key = element.dataset.i18nAlt;
    if (copy[key]) element.alt = copy[key];
  });
  document.querySelectorAll("[data-i18n-label]").forEach((element) => {
    const key = element.dataset.i18nLabel;
    if (copy[key]) element.setAttribute("aria-label", copy[key]);
  });
  applyLocalizedImages();
  applyChangelogLanguage();

  const languageSelect = document.querySelector("#language-select");
  if (languageSelect) languageSelect.value = currentLanguage;

  if (copy.pageTitle) document.title = copy.pageTitle;
  if (copy.metaDescription) {
    document.querySelector('meta[name="description"]')?.setAttribute("content", copy.metaDescription);
  }

  if (!persist) return;
  try {
    window.localStorage.setItem(LANGUAGE_STORAGE_KEY, currentLanguage);
  } catch {
    // Local storage is optional.
  }
}

function setStatus(key) {
  const status = document.querySelector("#release-status");
  if (!status) return;
  status.dataset.i18n = key;
  status.textContent = currentCopy[key] || key;
}

function resyncHashTarget() {
  const id = decodeURIComponent(window.location.hash.replace(/^#/, ""));
  if (!id) return;

  const target = document.getElementById(id);
  if (!target) return;

  window.requestAnimationFrame(() => {
    const headerHeight = document.querySelector(".site-header")?.getBoundingClientRect().height || 0;
    const targetTop = target.getBoundingClientRect().top + window.scrollY;
    window.scrollTo({ top: Math.max(0, targetTop - headerHeight - 16), behavior: "auto" });
  });
}

function formatBytes(bytes) {
  if (!Number.isFinite(bytes) || bytes <= 0) return "";
  const units = ["B", "KB", "MB", "GB"];
  let value = bytes;
  let index = 0;
  while (value >= 1024 && index < units.length - 1) {
    value /= 1024;
    index += 1;
  }
  return `${value.toFixed(index === 0 ? 0 : 1)} ${units[index]}`;
}

function formatReleaseDate(value) {
  if (!value) return "";
  const date = /^\d{4}-\d{2}-\d{2}$/.test(value)
    ? new Date(`${value}T12:00:00`)
    : new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return date.toLocaleDateString(currentLanguage, {
    year: "numeric",
    month: "short",
    day: "numeric"
  });
}

function setFallbackLinks() {
  releaseFailed = true;
  const versionElement = document.querySelector("#latest-version");
  if (versionElement) {
    versionElement.removeAttribute("data-i18n");
    versionElement.textContent = currentCopy.releaseUnavailable;
  }
  document.querySelectorAll("[data-download-key]").forEach((link) => {
    link.href = RELEASE_PAGE;
    link.classList.remove("disabled");
    link.removeAttribute("aria-disabled");
  });
  document.querySelectorAll("[data-file-meta]").forEach((element) => {
    element.removeAttribute("data-i18n");
    element.textContent = currentCopy.openReleasePage || "";
  });
  document.querySelectorAll("[data-release-link]").forEach((link) => {
    link.href = RELEASE_PAGE;
  });
  setStatus("releaseFallback");
  resyncHashTarget();
}

function detectPlatform() {
  const platform = (navigator.userAgentData?.platform || navigator.platform || navigator.userAgent || "").toLowerCase();
  if (platform.includes("android")) return "android";
  if (platform.includes("iphone") || platform.includes("ipad") || platform.includes("ios")) return "ios";
  if (platform.includes("win")) return "windows";
  if (platform.includes("mac")) return "macos";
  if (platform.includes("linux")) return "linux";
  return null;
}

function markRecommendedPlatform() {
  const detected = detectPlatform();
  document.querySelectorAll("[data-platform]").forEach((card) => {
    const unavailable = card.getAttribute("aria-disabled") === "true";
    const recommended = !unavailable && detected && card.dataset.platform === detected;
    card.classList.toggle("is-recommended", Boolean(recommended));
    if (unavailable) return;
    const badge = card.querySelector(".platform-badge");
    if (badge) badge.hidden = !recommended;
  });
}

function findReleaseAsset(key, assets) {
  const matcher = assetMatchers[key];
  return matcher ? assets.find((item) => matcher.test(item.name || "")) : undefined;
}

function findReleaseDownload(key, release) {
  const extension = { "source-zip": "zip", "source-tar": "tar.gz" }[key];
  if (extension) {
    const tag = release.tag_name;
    if (typeof tag !== "string" || !/^v?\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$/.test(tag)) return undefined;
    return { browser_download_url: `https://github.com/${REPOSITORY}/archive/refs/tags/${encodeURIComponent(tag)}.${extension}` };
  }
  return findReleaseAsset(key, Array.isArray(release.assets) ? release.assets : []);
}

function renderRelease(release) {
  releaseFailed = false;
  latestRelease = release;
  const versionElement = document.querySelector("#latest-version");
  const publishedElement = document.querySelector("#release-published");
  const version = release.tag_name || release.name || "";

  if (versionElement) versionElement.textContent = version;
  if (publishedElement) {
    publishedElement.textContent = formatReleaseDate(release.published_at);
    if (release.published_at) publishedElement.setAttribute("datetime", release.published_at);
    else publishedElement.removeAttribute("datetime");
  }
  document.querySelectorAll("[data-release-link]").forEach((link) => {
    link.href = release.html_url || RELEASE_PAGE;
  });

  document.querySelectorAll("[data-download-key]").forEach((link) => {
    const key = link.dataset.downloadKey;
    const asset = findReleaseDownload(key, release);
    const meta = document.querySelector(`[data-file-meta="${key}"]`);
    if (asset?.browser_download_url) {
      link.href = asset.browser_download_url;
      link.classList.remove("disabled");
      link.removeAttribute("aria-disabled");
      if (meta) {
        meta.removeAttribute("data-i18n");
        meta.textContent = [formatBytes(asset.size), asset.name].filter(Boolean).join(" · ");
      }
    } else {
      link.removeAttribute("href");
      link.classList.add("disabled");
      link.setAttribute("aria-disabled", "true");
      if (meta) {
        meta.removeAttribute("data-i18n");
        meta.textContent = currentCopy.unavailable;
      }
    }
  });
  applyChangelogLanguage();

  setStatus("releaseLoaded");
  resyncHashTarget();
}

async function fetchRelease(url, options = {}) {
  const response = await fetch(url, { cache: "no-cache", ...options });
  if (!response.ok) throw new Error(`HTTP ${response.status}`);
  const release = await response.json();
  if (!release || typeof release !== "object" || !Array.isArray(release.assets)) {
    throw new Error("Invalid release payload");
  }
  return release;
}

async function loadLatestRelease() {
  let hasRelease = Boolean(latestRelease);
  try {
    renderRelease(await fetchRelease(SITE_RELEASE_JSON));
    hasRelease = true;
  } catch {
    // A missing snapshot must not prevent fetching the latest GitHub release.
  }

  try {
    const release = await fetchRelease(RELEASE_API, {
      headers: { Accept: "application/vnd.github+json" }
    });
    const cachedDate = Date.parse(latestRelease?.published_at);
    const fetchedDate = Date.parse(release.published_at);
    if (!hasRelease || !Number.isFinite(cachedDate) || !Number.isFinite(fetchedDate) || fetchedDate >= cachedDate) {
      renderRelease(release);
    } else {
      setStatus("releaseCached");
    }
  } catch {
    if (hasRelease) setStatus("releaseCached");
    else setFallbackLinks();
  }
}

function setupNavigation() {
  const toggle = document.querySelector("#menu-toggle");
  const nav = document.querySelector("#main-nav");
  if (!toggle || !nav) return;

  toggle.addEventListener("click", () => {
    const isOpen = nav.classList.toggle("is-open");
    toggle.setAttribute("aria-expanded", String(isOpen));
  });

  nav.querySelectorAll("a").forEach((link) => {
    link.addEventListener("click", () => {
      nav.classList.remove("is-open");
      toggle.setAttribute("aria-expanded", "false");
    });
  });
}

function setupQQGroupCopy() {
  const button = document.querySelector("#qq-group-copy");
  const status = document.querySelector("#qq-group-copy-status");
  if (!button || !status) return;

  let statusTimer;
  const showStatus = (message, isError = false) => {
    status.textContent = message;
    status.classList.toggle("is-error", isError);
    status.classList.add("is-visible");
    window.clearTimeout(statusTimer);
    statusTimer = window.setTimeout(() => {
      status.classList.remove("is-visible");
    }, 2400);
  };

  button.addEventListener("click", async () => {
    const copy = currentCopy;
    try {
      await navigator.clipboard.writeText("1109898894");
      showStatus(copy.qqGroupCopied);
    } catch {
      showStatus(copy.qqGroupCopyFailed, true);
    }
  });
}

function setupPlatformDownloads() {
  const menus = [...document.querySelectorAll(".platform-download")];
  const positionMenu = menu => {
    const panel = menu.querySelector(".download-menu");
    panel.style.transform = "";
    const bounds = panel.getBoundingClientRect();
    const shift = Math.max(20 - bounds.left, Math.min(0, window.innerWidth - 20 - bounds.right));
    panel.style.transform = `translateX(${shift}px)`;
  };
  menus.forEach(menu => menu.addEventListener("toggle", () => {
    if (!menu.open) return;
    menus.forEach(other => { if (other !== menu) other.open = false; });
    positionMenu(menu);
  }));
  window.addEventListener("resize", () => menus.filter(menu => menu.open).forEach(positionMenu));
  document.addEventListener("click", event => {
    menus.forEach(menu => { if (!menu.contains(event.target)) menu.open = false; });
  });
  document.addEventListener("keydown", event => {
    if (event.key !== "Escape") return;
    const menu = menus.find(item => item.open);
    if (menu) { menu.open = false; menu.querySelector("summary").focus(); }
  });
}

function setupMembershipRegions() {
  const tabs = Array.from(document.querySelectorAll("[data-region-tab]"));
  if (tabs.length === 0) return;

  // Tab pattern: one tab in the Tab order; arrows, Home and End move between tabs.
  const select = (tab, moveFocus) => {
    tabs.forEach((item) => {
      const selected = item === tab;
      item.setAttribute("aria-selected", String(selected));
      item.tabIndex = selected ? 0 : -1;
      const panel = document.getElementById(item.getAttribute("aria-controls"));
      if (panel) panel.hidden = !selected;
    });
    if (moveFocus) tab.focus();
  };

  tabs.forEach((tab, index) => {
    tab.addEventListener("click", () => select(tab, false));
    tab.addEventListener("keydown", (event) => {
      let next;
      if (event.key === "ArrowRight") next = tabs[(index + 1) % tabs.length];
      else if (event.key === "ArrowLeft") next = tabs[(index - 1 + tabs.length) % tabs.length];
      else if (event.key === "Home") next = tabs[0];
      else if (event.key === "End") next = tabs[tabs.length - 1];
      if (!next) return;
      event.preventDefault();
      select(next, true);
    });
  });
}

document.addEventListener("DOMContentLoaded", async () => {
  await applyLanguage(getStoredLanguage(), { persist: false });
  markRecommendedPlatform();
  setupNavigation();
  setupQQGroupCopy();
  setupMembershipRegions();
  setupPlatformDownloads();

  document.querySelector("#language-select")?.addEventListener("change", async (event) => {
    await applyLanguage(event.target.value);
    markRecommendedPlatform();
    if (latestRelease) renderRelease(latestRelease);
    else if (releaseFailed) setFallbackLinks();
    else resyncHashTarget();
  });

  window.addEventListener("hashchange", resyncHashTarget);
  loadLatestRelease();
});
