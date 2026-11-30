(function () {
  'use strict';
  const lz = window.libzora;
  const zh = {
    title: '书籍翻译与注音',
    windowTitle: '设置',
    lead: '这里只保存翻译和注音窗口的默认选项。AI 服务的地址、模型、密钥和网络开关请在应用设置里配置。',
    notice: '重要：翻译书籍和注音书籍仅供本人学习使用。请勿传播、出版、售卖或用于其他公开用途；因传播或使用生成内容产生的责任由用户自行承担。',
    provider: '默认翻译服务',
    providerHint: '使用应用设置中配置的模型服务，也支持本机模型；不提供网页免费接口。',
    providerAi: 'AI 翻译',
    target: '默认目标语言',
    output: '默认生成结果',
    translated: '单译版',
    bilingual: '双语对照版',
    rpm: 'AI 翻译每分钟请求上限',
    rpmHint: '只对 AI 翻译生效，0 表示不限制。',
    engine: '默认注音引擎',
    engineHint: '选择 g2pW 时，请在「生成注音书」窗口里下载模型。',
    engineLocal: '内置拼音引擎',
    engineG2pw: 'g2pW v2（高精度）',
    style: '默认注音样式',
    styleMarked: '带声调符号（zhōng）',
    styleNumber: '数字声调（zhong1）',
    styleNone: '不加声调（zhong）',
    aiReview: '默认使用 AI 复核多音字',
    aiHint: '只发送本机标记的多音字候选，数量很少。',
    save: '保存',
    close: '关闭',
    saved: '已保存。默认选项会应用到下次打开的翻译和注音窗口。',
    saveFailed: '保存失败：{0}',
    noOutput: '请至少保留一种翻译结果。',
    badRpm: '每分钟请求上限需要是 0–65536 之间的整数。'
  };
  const en = {
    title: 'Book translation & pinyin',
    windowTitle: 'Settings',
    lead: 'Defaults for the translation and pinyin windows. Configure the AI endpoint, model, key and network access in the app settings.',
    notice: 'Important: translated books and pinyin-annotated books are for personal study only. Do not distribute, publish, sell, or otherwise make them public. You are responsible for any consequences of distributing or using the generated content.',
    provider: 'Default translation service',
    providerHint: 'Uses the configured model API, including local models. Free web endpoints are not provided.',
    providerAi: 'AI translation',
    target: 'Default target language',
    output: 'Default output',
    translated: 'Translated only',
    bilingual: 'Bilingual',
    rpm: 'AI requests per minute',
    rpmHint: 'Applies to AI translation only; 0 means unlimited.',
    engine: 'Default pinyin engine',
    engineHint: 'When using g2pW, download its model from the pinyin window.',
    engineLocal: 'Built-in engine',
    engineG2pw: 'g2pW v2 (accurate)',
    style: 'Default annotation style',
    styleMarked: 'Tone marks (zhōng)',
    styleNumber: 'Tone numbers (zhong1)',
    styleNone: 'No tones (zhong)',
    aiReview: 'Review polyphones with AI by default',
    aiHint: 'Only locally flagged polyphone candidates are sent; there are very few.',
    save: 'Save',
    close: 'Close',
    saved: 'Saved. Defaults apply the next time a translation or pinyin window opens.',
    saveFailed: 'Could not save: {0}',
    noOutput: 'Keep at least one translation output.',
    badRpm: 'Requests per minute must be a whole number between 0 and 65536.'
  };
  const zhHant = {
    title: '書籍翻譯與注音',
    windowTitle: '設定',
    lead: '這裡只儲存翻譯和注音視窗的預設選項。AI 服務的位址、模型、金鑰和網路開關請在應用程式設定裡設定。',
    notice: '重要：翻譯書籍和注音書籍僅供本人學習使用。請勿傳播、出版、販售或用於其他公開用途；因傳播或使用生成內容產生的責任由使用者自行承擔。',
    provider: '預設翻譯服務',
    providerHint: '使用應用程式設定中設定的模型服務，也支援本機模型；不提供網頁免費介面。',
    providerAi: 'AI 翻譯',
    target: '預設目標語言',
    output: '預設產生結果',
    translated: '單譯版',
    bilingual: '雙語對照版',
    rpm: 'AI 翻譯每分鐘請求上限',
    rpmHint: '只對 AI 翻譯生效，0 表示不限制。',
    engine: '預設注音引擎',
    engineHint: '選擇 g2pW 時，請在「產生注音書」視窗裡下載模型。',
    engineLocal: '內建拼音引擎',
    engineG2pw: 'g2pW v2（高精度）',
    style: '預設注音樣式',
    styleMarked: '帶聲調符號（zhōng）',
    styleNumber: '數字聲調（zhong1）',
    styleNone: '不加聲調（zhong）',
    aiReview: '預設使用 AI 複核多音字',
    aiHint: '只傳送本機標記的多音字候選，數量很少。',
    save: '儲存',
    close: '關閉',
    saved: '已儲存。預設選項會套用到下次開啟的翻譯和注音視窗。',
    saveFailed: '儲存失敗：{0}',
    noOutput: '請至少保留一種翻譯結果。',
    badRpm: '每分鐘請求上限需要是 0–65536 之間的整數。'
  };

  const STRINGS = { 'zh-CN': zh, 'zh-Hant': zhHant, 'en-US': en };
  let text = LzPluginI18n.pick(STRINGS);

  const LANGUAGES = [
    ['zh-CN', '中文（简体） / Chinese (Simplified)'], ['zh-TW', '中文（繁体） / Chinese (Traditional)'],
    ['en', 'English'], ['ja', '日本語'], ['ko', '한국어'], ['fr', 'Français'], ['de', 'Deutsch'],
    ['es', 'Español'], ['it', 'Italiano'], ['pt', 'Português'], ['ru', 'Русский'],
    ['ar', 'العربية'], ['th', 'ไทย'], ['vi', 'Tiếng Việt'], ['id', 'Bahasa Indonesia'],
    ['tr', 'Türkçe'], ['pl', 'Polski'], ['nl', 'Nederlands']
  ];

  const dom = {
    title: document.getElementById('title'),
    lead: document.getElementById('lead'),
    notice: document.getElementById('notice'),
    providerTitle: document.getElementById('providerTitle'),
    provider: document.getElementById('provider'),
    providerAi: document.getElementById('providerAi'),
    providerHint: document.getElementById('providerHint'),
    targetTitle: document.getElementById('targetTitle'),
    target: document.getElementById('target'),
    outputTitle: document.getElementById('outputTitle'),
    translated: document.getElementById('translated'),
    translatedLabel: document.getElementById('translatedLabel'),
    bilingual: document.getElementById('bilingual'),
    bilingualLabel: document.getElementById('bilingualLabel'),
    rpmTitle: document.getElementById('rpmTitle'),
    rpm: document.getElementById('rpm'),
    rpmHint: document.getElementById('rpmHint'),
    engineTitle: document.getElementById('engineTitle'),
    engine: document.getElementById('engine'),
    engineLocal: document.getElementById('engineLocal'),
    engineG2pw: document.getElementById('engineG2pw'),
    engineHint: document.getElementById('engineHint'),
    styleTitle: document.getElementById('styleTitle'),
    style: document.getElementById('style'),
    styleMarked: document.getElementById('styleMarked'),
    styleNumber: document.getElementById('styleNumber'),
    styleNone: document.getElementById('styleNone'),
    aiReviewTitle: document.getElementById('aiReviewTitle'),
    aiReviewHint: document.getElementById('aiReviewHint'),
    aiReview: document.getElementById('aiReview'),
    save: document.getElementById('save'),
    close: document.getElementById('close'),
    status: document.getElementById('status')
  };

  function selectValue(select, value, fallback) {
    const values = Array.from(select.options).map(option => option.value);
    select.value = values.includes(value) ? value : fallback;
  }

  function parseRpm(value) {
    const raw = String(value == null ? '' : value).trim();
    if (raw === '') return 0;
    const number = Number(raw);
    return Number.isInteger(number) && number >= 0 && number <= 65536 ? number : null;
  }

  function showStatus(message, isError) {
    dom.status.textContent = message || '';
    dom.status.classList.toggle('error', Boolean(isError));
  }

  function applyText() {
    dom.title.textContent = text.title;
    document.title = text.title;
    dom.lead.textContent = text.lead;
    dom.notice.textContent = text.notice;
    dom.providerTitle.textContent = text.provider;
    dom.providerAi.textContent = text.providerAi;
    dom.providerHint.textContent = text.providerHint;
    dom.targetTitle.textContent = text.target;
    dom.outputTitle.textContent = text.output;
    dom.translatedLabel.textContent = text.translated;
    dom.bilingualLabel.textContent = text.bilingual;
    dom.rpmTitle.textContent = text.rpm;
    dom.rpmHint.textContent = text.rpmHint;
    dom.engineTitle.textContent = text.engine;
    dom.engineLocal.textContent = text.engineLocal;
    dom.engineG2pw.textContent = text.engineG2pw;
    dom.engineHint.textContent = text.engineHint;
    dom.styleTitle.textContent = text.style;
    dom.styleMarked.textContent = text.styleMarked;
    dom.styleNumber.textContent = text.styleNumber;
    dom.styleNone.textContent = text.styleNone;
    dom.aiReviewTitle.textContent = text.aiReview;
    dom.aiReviewHint.textContent = text.aiHint;
    dom.save.textContent = text.save;
    dom.close.textContent = text.close;
    // The host already prefixes the plugin name.
    lz.ui.setTitle(text.windowTitle).catch(() => {});
    // A language change reapplies the labels without losing the chosen
    // default target language.
    const previousTarget = dom.target.value;
    dom.target.innerHTML = '';
    LANGUAGES.forEach(([value, label]) => {
      const option = document.createElement('option');
      option.value = value;
      option.textContent = label;
      dom.target.appendChild(option);
    });
    selectValue(dom.target, previousTarget, 'zh-CN');
  }

  async function load() {
    applyText();
    let stored = {};
    try { stored = (await lz.storage.get('settings')) || {}; } catch (error) { /* defaults */ }
    const translate = Object.assign({
      provider: 'ai', target: 'zh-CN', translated: true, bilingual: false, aiRpm: 0
    }, stored.translate || {});
    const pinyin = Object.assign({
      engine: 'dotnet-g2p', style: 'tone-marked', aiReview: true
    }, stored.pinyin || {});
    selectValue(dom.provider, translate.provider, 'ai');
    selectValue(dom.target, translate.target, 'zh-CN');
    dom.translated.checked = translate.translated !== false;
    dom.bilingual.checked = translate.bilingual === true;
    if (!dom.translated.checked && !dom.bilingual.checked) dom.translated.checked = true;
    const rpm = parseRpm(translate.aiRpm);
    dom.rpm.value = String(rpm == null ? 0 : rpm);
    selectValue(dom.engine, pinyin.engine, 'dotnet-g2p');
    selectValue(dom.style, pinyin.style, 'tone-marked');
    dom.aiReview.checked = pinyin.aiReview !== false;
  }

  async function save() {
    if (!dom.translated.checked && !dom.bilingual.checked) {
      showStatus(text.noOutput, true);
      return;
    }
    const rpm = parseRpm(dom.rpm.value);
    if (rpm == null || dom.rpm.validity.badInput) {
      showStatus(text.badRpm, true);
      dom.rpm.focus();
      return;
    }
    dom.save.disabled = true;
    try {
      let stored = {};
      try { stored = (await lz.storage.get('settings')) || {}; } catch (error) { /* defaults */ }
      if (typeof stored !== 'object' || Array.isArray(stored)) stored = {};
      const settings = Object.assign({}, stored, {
        translate: Object.assign({}, stored.translate || {}, {
          provider: dom.provider.value,
          target: dom.target.value,
          translated: dom.translated.checked,
          bilingual: dom.bilingual.checked,
          aiRpm: rpm
        }),
        pinyin: Object.assign({}, stored.pinyin || {}, {
          engine: dom.engine.value,
          style: dom.style.value,
          aiReview: dom.aiReview.checked
        })
      });
      await lz.storage.set('settings', settings);
      dom.rpm.value = String(rpm);
      showStatus(text.saved);
    } catch (error) {
      showStatus(text.saveFailed.replace('{0}', (error && error.message) || String(error)), true);
    } finally {
      dom.save.disabled = false;
    }
  }

  document.addEventListener('lz-language-changed', () => {
    text = LzPluginI18n.pick(STRINGS);
    applyText();
  });
  dom.save.addEventListener('click', () => void save());
  dom.close.addEventListener('click', () => { lz.ui.close().catch(() => {}); });
  load().catch(error => showStatus((error && error.message) || String(error), true));
})();
