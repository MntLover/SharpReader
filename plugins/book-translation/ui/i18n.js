/* Shared language resolution for plugin pages. The host passes the active
   application language as window.libzora.context.language; pages pick their
   own string table for that language and fall back to English when a table
   has no entry for it. */
(function () {
  'use strict';
  const SUPPORTED = ['zh-CN', 'zh-Hant', 'en-US', 'ja-JP', 'de-DE', 'fr-FR', 'ko-KR', 'es-ES', 'it-IT', 'pt-BR'];
  let language = 'en-US';

  function normalize(raw) {
    const value = String(raw || '').trim().replace('_', '-');
    if (!value) return 'en-US';
    const exact = SUPPORTED.find(code => code.toLowerCase() === value.toLowerCase());
    if (exact) return exact;
    const parts = value.toLowerCase().split('-');
    if (parts[0] === 'zh') {
      // Traditional-script regions get Traditional Chinese; other Chinese
      // variants fall back to Simplified.
      return parts.some(part => part === 'hant' || part === 'tw' || part === 'hk' || part === 'mo')
        ? 'zh-Hant'
        : 'zh-CN';
    }
    return SUPPORTED.find(code => code.toLowerCase().split('-')[0] === parts[0]) || 'en-US';
  }

  language = normalize(window.libzora && window.libzora.context && window.libzora.context.language);

  function pick(table) {
    return table[language] || table['en-US'] || table['zh-CN'] || {};
  }

  function setLanguage(raw) {
    const next = normalize(raw);
    if (next === language) return;
    language = next;
    document.documentElement.lang = next;
    document.dispatchEvent(new CustomEvent('lz-language-changed'));
  }

  document.documentElement.lang = language;
  Object.defineProperty(window, 'LzPluginI18n', {
    value: Object.freeze({
      get language() { return language; },
      pick: pick,
      setLanguage: setLanguage
    }),
    writable: false,
    configurable: false
  });
})();
