"use strict";

// Language switch for the standalone legal pages. Shares the homepage's
// stored preference so the two stay in the same language.
(function () {
  const STORAGE_KEY = "libzora-site-language";
  const CODES = ["zh-CN", "zh-Hant", "en-US", "ja-JP", "de-DE", "fr-FR", "ko-KR", "es-ES", "it-IT", "pt-BR"];
  const LABELS = {
    "zh-CN": { home: "返回首页", privacy: "隐私政策", terms: "用户协议", label: "切换语言" },
    "zh-Hant": { home: "返回首頁", privacy: "隱私政策", terms: "使用條款", label: "切換語言" },
    "en-US": { home: "Home", privacy: "Privacy Policy", terms: "Terms of Service", label: "Change language" },
    "ja-JP": { home: "ホームに戻る", privacy: "プライバシーポリシー", terms: "利用規約", label: "言語を切り替える" },
    "de-DE": { home: "Zur Startseite", privacy: "Datenschutz", terms: "Nutzungsbedingungen", label: "Sprache wechseln" },
    "fr-FR": { home: "Retour à l’accueil", privacy: "Confidentialité", terms: "Conditions d’utilisation", label: "Changer de langue" },
    "ko-KR": { home: "홈으로 돌아가기", privacy: "개인정보 처리방침", terms: "이용약관", label: "언어 변경" },
    "es-ES": { home: "Volver al inicio", privacy: "Privacidad", terms: "Términos del servicio", label: "Cambiar idioma" },
    "it-IT": { home: "Torna alla home", privacy: "Privacy", terms: "Termini di servizio", label: "Cambia lingua" },
    "pt-BR": { home: "Voltar ao início", privacy: "Privacidade", terms: "Termos de Serviço", label: "Mudar idioma" }
  };

  function normalizeLanguage(value) {
    const code = String(value || "").trim().replace("_", "-");
    if (code === "zh" || code === "zh-CN" || code === "zh-Hans") return "zh-CN";
    if (/^zh-(TW|HK|MO)$/i.test(code) || code === "zh-Hant") return "zh-Hant";
    if (code === "en" || code === "en-US") return "en-US";
    return CODES.includes(code) ? code : "";
  }

  function initialLanguage() {
    const requested = normalizeLanguage(new URLSearchParams(window.location.search).get("lang"));
    if (requested) return requested;
    try {
      const stored = normalizeLanguage(window.localStorage.getItem(STORAGE_KEY));
      if (stored) return stored;
    } catch {
      // Local storage is optional.
    }
    const preferred = (navigator.languages && navigator.languages.length
      ? navigator.languages
      : [navigator.language || ""]).map(normalizeLanguage).filter(Boolean);
    return preferred[0] || "zh-CN";
  }

  function titleFor(language) {
    const dataset = document.documentElement.dataset;
    const suffix = language.toLowerCase().split(/[^a-z0-9]+/)
      .map((part) => part.charAt(0).toUpperCase() + part.slice(1)).join("");
    return dataset["title" + suffix] || dataset.titleEnUs || dataset.titleZhCn || document.title;
  }

  function apply(language, persist) {
    const root = document.documentElement;
    const available = new Set(Array.from(document.querySelectorAll("[data-legal]"))
      .map((element) => element.dataset.legal));
    const active = available.has(language) ? language : "en-US";
    root.lang = active;
    root.dataset.legalLang = active;
    document.title = titleFor(language) || titleFor(active);

    const labels = LABELS[language] || LABELS["en-US"];
    document.querySelectorAll("[data-legal-label]").forEach((element) => {
      const label = labels[element.dataset.legalLabel];
      if (label) element.textContent = label;
    });
    const select = document.querySelector("#language-select");
    if (select) select.value = language;
    const selectLabel = document.querySelector('label[for="language-select"]');
    if (selectLabel) selectLabel.textContent = labels.label;

    document.querySelectorAll("a[data-keep-lang]").forEach((link) => {
      const url = new URL(link.getAttribute("href"), window.location.href);
      url.searchParams.set("lang", language);
      link.href = url.pathname.split("/").pop() + url.search + url.hash;
    });

    if (!persist) return;
    try {
      window.localStorage.setItem(STORAGE_KEY, language);
    } catch {
      // Local storage is optional.
    }
  }

  let current = initialLanguage();
  apply(current, false);

  const select = document.querySelector("#language-select");
  if (select) {
    select.hidden = false;
    select.addEventListener("change", () => {
      current = normalizeLanguage(select.value) || "en-US";
      apply(current, true);
    });
  }
})();
